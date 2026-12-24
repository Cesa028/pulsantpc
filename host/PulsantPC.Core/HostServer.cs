using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace PulsantPC.Core;

/// <summary>Server WebSocket cifrato. Esegue soltanto le azioni previste in <see cref="Execute"/>.</summary>
public sealed class HostServer(
    HostIdentity identity,
    DeviceStore devices,
    PairingManager pairing,
    IVolumeController volume,
    IMediaController media,
    ISoundController sounds,
    Func<string> hostName,
    Action<string>? log = null) : IAsyncDisposable
{
    public const int ProtocolVersion = 1;
    public const int DefaultPort = 47810;
    private const int PortAttempts = 10;
    private const int MaxMessageSize = 8 * 1024;
    private const int MaxConnections = 32;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<Guid, Client> _clients = new();
    private WebApplication? _app;
    private int _connections;

    public int Port { get; private set; }
    public event Action? ConnectionsChanged;

    public IReadOnlySet<string> ConnectedDevices => _clients.Values.Select(c => c.DeviceId).ToHashSet();

    public async Task StartAsync(int firstPort = DefaultPort, bool loopbackOnly = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            var port = firstPort == 0 ? 0 : firstPort + attempt;
            var app = Build(loopbackOnly ? IPAddress.Loopback : IPAddress.Any, port);
            try
            {
                await app.StartAsync();
                _app = app;
                Port = new Uri(app.Urls.First().Replace("0.0.0.0", "127.0.0.1")).Port;
                break;
            }
            catch (IOException) when (attempt + 1 < PortAttempts && firstPort != 0)
            {
                await app.DisposeAsync();
            }
        }
        volume.StateChanged += BroadcastVolume;
        media.StateChanged += BroadcastMedia;
        sounds.BoardChanged += BroadcastBoard;
        sounds.NowChanged += BroadcastNow;
        devices.Changed += DropRemovedDevices;
        log?.Invoke($"In ascolto sulla porta {Port}");
    }

    public async ValueTask DisposeAsync()
    {
        volume.StateChanged -= BroadcastVolume;
        media.StateChanged -= BroadcastMedia;
        sounds.BoardChanged -= BroadcastBoard;
        sounds.NowChanged -= BroadcastNow;
        devices.Changed -= DropRemovedDevices;
        foreach (var client in _clients.Values) client.Abort();
        if (_app is null) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await _app.StopAsync(limit.Token);
        await _app.DisposeAsync();
        _app = null;
    }

    private WebApplication Build(IPAddress address, int port)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxConcurrentConnections = MaxConnections;
            options.Limits.MaxConcurrentUpgradedConnections = MaxConnections;
            options.Limits.MaxRequestBodySize = MaxMessageSize;
            options.Limits.RequestHeadersTimeout = HandshakeTimeout;
            options.Listen(address, port, listen =>
            {
                listen.Protocols = HttpProtocols.Http1;
                // Il filtro agisce prima della cifratura: un estraneo non arriva nemmeno al TLS.
                listen.Use(next => connection =>
                {
                    if (connection.RemoteEndPoint is IPEndPoint remote &&
                        LanGuard.IsAllowed(remote.Address, LanGuard.LocalAddresses())) return next(connection);
                    log?.Invoke($"Rifiutato indirizzo esterno {connection.RemoteEndPoint}");
                    connection.Abort();
                    return Task.CompletedTask;
                });
                listen.UseHttps(new HttpsConnectionAdapterOptions
                {
                    ServerCertificate = identity.Certificate,
                    SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    HandshakeTimeout = HandshakeTimeout
                });
            });
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(10),
            KeepAliveTimeout = TimeSpan.FromSeconds(10)
        });
        app.Run(HandleAsync);
        return app;
    }

    private async Task HandleAsync(HttpContext context)
    {
        // L'header Origin è inviato solo dai browser: nessuna pagina web deve potersi collegare.
        if (context.Request.Path != "/ws" || !context.WebSockets.IsWebSocketRequest || context.Request.Headers.ContainsKey("Origin"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (Interlocked.Increment(ref _connections) > MaxConnections)
        {
            Interlocked.Decrement(ref _connections);
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }
        try
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            await using var client = new Client(socket);
            try
            {
                await ServeAsync(client, context.RequestAborted);
            }
            catch (ProtocolException error)
            {
                log?.Invoke($"Messaggio rifiutato: {error.Message}");
                client.Send(new { t = "error", reason = "bad_request" });
            }
            catch (Exception error) when (error is OperationCanceledException or WebSocketException or IOException)
            {
                // Connessione caduta o attesa scaduta: il telefono riproverà.
            }
            await client.CloseAsync();
            await client.DrainAsync();
        }
        finally
        {
            Interlocked.Decrement(ref _connections);
        }
    }

    private async Task ServeAsync(Client client, CancellationToken aborted)
    {
        var device = await HandshakeAsync(client, aborted);
        if (device is null) return;

        client.DeviceId = device.Id;
        _clients[client.Id] = client;
        try
        {
            // Il telefono potrebbe essere stato rimosso durante l'accesso.
            if (devices.Find(device.Id) is null) return;
            devices.Touch(device.Id);
            ConnectionsChanged?.Invoke();
            log?.Invoke($"Collegato: {device.Name}");
            client.Send(new { t = "session.ready", name = hostName(), features = new[] { "volume", "media", "sounds" } });
            SendVolume(client, volume.State);
            SendMedia(client, media.State);
            SendBoard(client);
            SendNow(client);

            var limiter = new RateLimiter(perSecond: 120, burst: 240);
            while (await client.ReceiveAsync(MaxMessageSize, aborted) is { } data)
            {
                if (client.Closing) return;
                if (!limiter.TryTake()) throw new ProtocolException("Troppe richieste");
                Execute(client, Message.Parse(data));
            }
        }
        finally
        {
            _clients.TryRemove(client.Id, out _);
            ConnectionsChanged?.Invoke();
            log?.Invoke($"Scollegato: {device.Name}");
        }
    }

    /// <summary>Unico punto in cui un telefono può agire sul PC: elenco chiuso di azioni.</summary>
    private void Execute(Client client, Message message)
    {
        switch (message.Type)
        {
            case "volume.set":
                volume.SetVolume(KnownVolume(message), message.Fraction("value"));
                break;
            case "mute.set":
                volume.SetMuted(KnownVolume(message), message.Flag("muted"));
                break;
            case "media.play": Media(MediaAction.Play); break;
            case "media.pause": Media(MediaAction.Pause); break;
            case "media.next": Media(MediaAction.Next); break;
            case "media.previous": Media(MediaAction.Previous); break;
            case "sound.play": Sound(sounds.Play); break;
            case "sound.stop": Sound(sounds.Stop); break;
            case "sound.stopAll": sounds.StopAll(); break;
            case "sound.volume": sounds.SetVolume(message.Fraction("value")); break;
            default:
                throw new ProtocolException("Azione non prevista");
        }

        void Media(MediaAction action)
        {
            var id = message.Text("id", 64);
            if (media.State.Has(id)) media.Run(id, action);
            else SendMedia(client, media.State); // il lettore si è appena chiuso
        }

        void Sound(Action<string> action)
        {
            var id = message.Text("id", 64);
            if (sounds.Board.Find(id) is not null) action(id);
            else SendBoard(client); // il suono è appena stato eliminato
        }

        string KnownVolume(Message m)
        {
            var id = m.Text("id", 64);
            // Un programma può chiudersi mentre il telefono lo regola: si rimanda lo stato aggiornato.
            if (!volume.State.Has(id)) SendVolume(client, volume.State);
            return id;
        }
    }

    private async Task<PairedDevice?> HandshakeAsync(Client client, CancellationToken aborted)
    {
        var nonce = RandomNumberGenerator.GetBytes(Proofs.NonceSize);
        client.Send(new { t = "hello", v = ProtocolVersion, hostId = identity.HostId, name = hostName(), nonce });

        var message = await ReceiveSoonAsync(client, aborted);
        switch (message?.Type)
        {
            case "auth": return Authenticate(client, message.Value, nonce);
            case "pair.qr": return PairWithToken(client, message.Value, nonce);
            case "pair.begin": return await PairWithCodeAsync(client, message.Value, nonce, aborted);
            case null: return null;
            default: throw new ProtocolException("Accesso richiesto");
        }
    }

    private PairedDevice? Authenticate(Client client, Message message, byte[] nonce)
    {
        var device = devices.Find(message.Text("deviceId", 64));
        if (device is null) return Fail(client, "not_paired");
        var payload = Proofs.AuthPayload(identity.HostId, identity.Fingerprint, nonce);
        return Proofs.Verify(Convert.FromBase64String(device.PublicKey), payload, message.Bytes("sig", 128))
            ? device
            : Fail(client, "bad_signature");
    }

    private PairedDevice? PairWithToken(Client client, Message message, byte[] nonce)
    {
        var token = message.Bytes("token", 16);
        var publicKey = message.Bytes("publicKey", 256);
        if (!pairing.IsOpen) return Fail(client, "pairing_closed");
        if (!Proofs.Verify(publicKey, Proofs.PairPayload(identity.Fingerprint, nonce, token), message.Bytes("sig", 128)))
            return Fail(client, "bad_signature");
        return pairing.TryUseToken(token)
            ? Register(client, message, publicKey)
            : Fail(client, "token_expired");
    }

    private async Task<PairedDevice?> PairWithCodeAsync(Client client, Message message, byte[] nonce, CancellationToken aborted)
    {
        var publicKey = message.Bytes("publicKey", 256);
        if (!pairing.IsOpen) return Fail(client, "pairing_closed");
        if (!Proofs.Verify(publicKey, Proofs.PairPayload(identity.Fingerprint, nonce, []), message.Bytes("sig", 128)))
            return Fail(client, "bad_signature");

        // Il PC si impegna sul proprio numero prima di vedere quello del telefono:
        // chi si mettesse in mezzo non può cercare un codice uguale su entrambi i lati.
        var hostNonce = RandomNumberGenerator.GetBytes(Proofs.NonceSize);
        client.Send(new { t = "pair.commit", commit = Proofs.Commitment(hostNonce) });
        if (await ReceiveSoonAsync(client, aborted) is not { Type: "pair.nonce" } reply) return null;
        var clientNonce = reply.Bytes("nonce", Proofs.NonceSize);
        if (clientNonce.Length != Proofs.NonceSize) throw new ProtocolException("Campo 'nonce' non valido");
        client.Send(new { t = "pair.reveal", nonce = hostNonce });

        var code = Proofs.ShortCode(identity.Fingerprint, publicKey, clientNonce, hostNonce);
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        // Finché si attende la conferma il telefono può solo confermare a sua volta o andarsene.
        var phone = ReceiveConfirmationAsync(client, ended);
        var accepted = await pairing.ConfirmAsync(CleanName(message), code, ended.Token);
        if (!accepted)
        {
            Fail(client, "rejected");
            await client.CloseAsync();
            await Task.WhenAny(phone, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None));
            return null;
        }
        client.Send(new { t = "pair.accepted" });
        if (!await phone.WaitAsync(PairingManager.TokenLifetime, aborted).ContinueWith(t => t.IsCompletedSuccessfully && t.Result, TaskScheduler.Default))
            return Fail(client, "rejected");
        return Register(client, message, publicKey);
    }

    private static async Task<bool> ReceiveConfirmationAsync(Client client, CancellationTokenSource ended)
    {
        try
        {
            if (await client.ReceiveAsync(MaxMessageSize, ended.Token) is { } data && Message.Parse(data).Type == "pair.confirm") return true;
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException or ProtocolException) { }
        await ended.CancelAsync();
        return false;
    }

    private PairedDevice Register(Client client, Message message, byte[] publicKey)
    {
        var device = devices.Add(CleanName(message), publicKey);
        client.Send(new { t = "pair.ok", deviceId = device.Id });
        log?.Invoke($"Abbinato: {device.Name}");
        pairing.NotifyPaired(device);
        return device;
    }

    private static string CleanName(Message message)
    {
        var name = new string([.. message.Text("name", 80).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)]).Trim();
        return name.Length == 0 ? "Telefono" : name[..Math.Min(name.Length, 40)];
    }

    private static PairedDevice? Fail(Client client, string reason)
    {
        client.Send(new { t = "auth.failed", reason });
        return null;
    }

    private static async Task<Message?> ReceiveSoonAsync(Client client, CancellationToken aborted)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        limit.CancelAfter(HandshakeTimeout);
        return await client.ReceiveAsync(MaxMessageSize, limit.Token) is { } data ? Message.Parse(data) : null;
    }

    private void BroadcastVolume(VolumeState state)
    {
        foreach (var client in _clients.Values) SendVolume(client, state);
    }

    private void SendVolume(Client client, VolumeState state)
    {
        client.Send(new { t = "volume.state", master = state.Master, apps = state.Apps });
        foreach (var app in state.Apps)
            if (client.NeedsIcon(app.Id) && volume.GetIcon(app.Id) is { } png)
                client.Send(new { t = "icon", id = app.Id, png });
    }

    private void BroadcastMedia(MediaState state)
    {
        foreach (var client in _clients.Values) SendMedia(client, state);
    }

    private void SendMedia(Client client, MediaState state)
    {
        client.Send(new { t = "media.state", players = state.Players });
        // Il telefono tiene solo le copertine visibili: si inviano quando compaiono.
        foreach (var art in client.NewArts(state))
            if (media.GetArt(art) is { } jpeg) client.Send(new { t = "art", id = art, jpeg });
    }

    private void BroadcastBoard()
    {
        foreach (var client in _clients.Values) SendBoard(client);
    }

    /// <summary>Solo nomi e identificativi: percorsi, volumi e microfono restano sul PC.</summary>
    private void SendBoard(Client client)
    {
        var pages = sounds.Board.Pages.Select(p => new { p.Id, p.Name, sounds = p.Sounds.Select(s => new { s.Id, s.Name }) });
        client.SendIfNew("sound.board", new { t = "sound.board", pages });
    }

    private void BroadcastNow()
    {
        foreach (var client in _clients.Values) SendNow(client);
    }

    private void SendNow(Client client)
    {
        var now = sounds.Now;
        client.Send(new { t = "sound.now", now.Volume, now.Playing, now.NoOutput });
    }

    private void DropRemovedDevices()
    {
        foreach (var client in _clients.Values)
        {
            if (devices.Find(client.DeviceId) is not null) continue;
            client.Send(new { t = "auth.failed", reason = "not_paired" });
            _ = client.CloseAsync();
        }
    }

    private sealed class Client : IAsyncDisposable
    {
        private readonly WebSocket _socket;
        private readonly Channel<byte[]> _outgoing = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(512) { SingleReader = true });
        private readonly ConcurrentDictionary<string, byte> _icons = new();
        private readonly Task _writer;
        private volatile bool _closing;

        public Client(WebSocket socket)
        {
            _socket = socket;
            _writer = Task.Run(WriteAsync);
        }

        public Guid Id { get; } = Guid.NewGuid();
        public bool Closing => _closing;
        public string DeviceId { get; set; } = "";

        private HashSet<string> _arts = [];

        public List<string> NewArts(MediaState state)
        {
            var shown = state.Players.Where(p => p.Art is not null).Select(p => p.Art!).ToHashSet();
            lock (_icons)
            {
                var fresh = shown.Except(_arts).ToList();
                _arts = shown;
                return fresh;
            }
        }

        public bool NeedsIcon(string id) => _icons.TryAdd(id, 0);

        public void Send(object message) => Write(JsonSerializer.SerializeToUtf8Bytes(message, Json.Options));

        private readonly Dictionary<string, byte[]> _last = [];

        /// <summary>Salta l'invio se dall'ultima volta non è cambiato nulla.</summary>
        public void SendIfNew(string kind, object message)
        {
            var data = JsonSerializer.SerializeToUtf8Bytes(message, Json.Options);
            lock (_last)
            {
                if (_last.TryGetValue(kind, out var before) && before.AsSpan().SequenceEqual(data)) return;
                _last[kind] = data;
                Write(data);
            }
        }

        private void Write(byte[] data)
        {
            // Coda piena: il telefono non legge più, meglio chiudere e lasciarlo ricollegare.
            if (!_outgoing.Writer.TryWrite(data) && !_closing) Abort();
        }

        public async Task<byte[]?> ReceiveAsync(int maxSize, CancellationToken cancellation)
        {
            var buffer = new byte[maxSize];
            var length = 0;
            while (true)
            {
                var part = await _socket.ReceiveAsync(buffer.AsMemory(length), cancellation);
                if (part.MessageType == WebSocketMessageType.Close) return null;
                if (part.MessageType != WebSocketMessageType.Text) throw new ProtocolException("Testo atteso");
                length += part.Count;
                if (part.EndOfMessage) return buffer[..length];
                if (length == maxSize) throw new ProtocolException("Messaggio troppo lungo");
            }
        }

        public async Task CloseAsync()
        {
            _closing = true;
            _outgoing.Writer.TryComplete();
            try
            {
                await _writer.WaitAsync(TimeSpan.FromSeconds(3));
                if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, limit.Token);
                }
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or TimeoutException or IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        /// <summary>Attende la chiusura del telefono, così l'ultimo messaggio arriva a destinazione.</summary>
        public async Task DrainAsync()
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var buffer = new byte[1024];
                while (_socket.State == WebSocketState.CloseSent)
                    await _socket.ReceiveAsync(buffer, limit.Token);
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException or InvalidOperationException) { }
        }

        public void Abort() => _socket.Abort();

        private async Task WriteAsync()
        {
            try
            {
                await foreach (var data in _outgoing.Reader.ReadAllAsync())
                    await _socket.SendAsync(data, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
            {
                _socket.Abort();
            }
        }

        public async ValueTask DisposeAsync()
        {
            _closing = true;
            _outgoing.Writer.TryComplete();
            _socket.Abort();
            await _writer;
        }
    }
}

internal sealed class RateLimiter(double perSecond, double burst)
{
    private readonly double _burst = burst;
    private double _tokens = burst;
    private long _last = Environment.TickCount64;

    public bool TryTake()
    {
        var now = Environment.TickCount64;
        _tokens = Math.Min(_burst, _tokens + (now - _last) / 1000.0 * perSecond);
        _last = now;
        if (_tokens < 1) return false;
        _tokens--;
        return true;
    }
}
