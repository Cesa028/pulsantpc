using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using PulsantPC.Core;

namespace PulsantPC.Tests;

/// <summary>Telefono simulato: segue lo stesso protocollo dell'app.</summary>
public sealed class Phone : IDisposable
{
    public ClientWebSocket Socket { get; } = new();
    public ECDsa Key { get; }
    public byte[] PublicKey => Key.ExportSubjectPublicKeyInfo();
    public byte[] Fingerprint { get; private set; } = [];
    public string HostId { get; private set; } = "";
    public byte[] Nonce { get; private set; } = [];

    public Phone(ECDsa? key = null) => Key = key ?? ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public async Task<Phone> ConnectAsync(int port)
    {
        Socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
        {
            Fingerprint = SHA256.HashData(certificate!.GetRawCertData());
            return true;
        };
        await Socket.ConnectAsync(new Uri($"wss://127.0.0.1:{port}/ws"), Limit());
        var hello = await ExpectAsync("hello");
        HostId = hello.GetProperty("hostId").GetString()!;
        Nonce = hello.GetProperty("nonce").GetBytesFromBase64();
        return this;
    }

    public byte[] Sign(byte[] payload) =>
        Key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    public Task PairWithTokenAsync(byte[] token, string name = "Pixel") => SendAsync(new
    {
        t = "pair.qr", name, publicKey = PublicKey, token, sig = Sign(Proofs.PairPayload(Fingerprint, Nonce, token))
    });

    public Task AuthenticateAsync(string deviceId) => SendAsync(new
    {
        t = "auth", deviceId, sig = Sign(Proofs.AuthPayload(HostId, Fingerprint, Nonce))
    });

    public Task SendAsync(object message) =>
        Socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, Limit());

    /// <summary>Null quando il PC chiude la connessione.</summary>
    public async Task<JsonElement?> ReceiveAsync()
    {
        var buffer = new byte[256 * 1024];
        var length = 0;
        while (true)
        {
            var part = await Socket.ReceiveAsync(buffer.AsMemory(length), Limit());
            if (part.MessageType == WebSocketMessageType.Close) return null;
            length += part.Count;
            if (part.EndOfMessage) return JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, length));
        }
    }

    public async Task<JsonElement> ExpectAsync(string type)
    {
        while (await ReceiveAsync() is { } message)
            if (message.GetProperty("t").GetString() == type) return message;
        throw new InvalidOperationException($"Connessione chiusa senza '{type}'");
    }

    public async Task<string> ExpectFailureAsync() =>
        (await ExpectAsync("auth.failed")).GetProperty("reason").GetString()!;

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(8)).Token;

    public void Dispose() => Socket.Dispose();
}

public sealed class FakeMedia : IMediaController
{
    public List<string> Calls { get; } = [];
    public MediaState State { get; private set; } = new([new Player("m1", "Spotify", "Canzone", "Artista", true, true, true, true, "art1")]);
    public event Action<MediaState>? StateChanged;

    public void Run(string id, MediaAction action)
    {
        lock (Calls) Calls.Add($"{id} {action}");
        Publish(new MediaState([State.Players[0] with { Playing = action == MediaAction.Play }]));
    }

    public byte[]? GetArt(string art) => [4, 5, 6];

    public void Publish(MediaState state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }
}

public sealed class FakeVolume : IVolumeController
{
    public List<string> Calls { get; } = [];
    public VolumeState State { get; private set; } =
        new(new VolumeItem("master", "Volume generale", 0.5f, false), [new VolumeItem("a1", "Spotify", 1f, false)]);
    public event Action<VolumeState>? StateChanged;

    public void SetVolume(string id, float volume)
    {
        lock (Calls) Calls.Add($"{id}={volume:0.00}");
        if (id == "master") Publish(State with { Master = State.Master! with { Volume = volume } });
    }

    public void SetMuted(string id, bool muted)
    {
        lock (Calls) Calls.Add($"{id} muto={muted}");
        if (id == "master") Publish(State with { Master = State.Master! with { Muted = muted } });
    }

    public byte[]? GetIcon(string id) => [1, 2, 3];

    public void Publish(VolumeState state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }
}

public sealed class FakeSounds : ISoundController
{
    public List<string> Calls { get; } = [];
    public SoundBoard Board { get; } = new([new SoundPage("p1", "Suoni", [new Sound("s1", "Applauso", 0.3f)])], new SoundAudio(Microphone: true));
    public SoundNow Now { get; private set; } = new(0.8f, [], false);
    public event Action? BoardChanged { add { } remove { } }
    public event Action? NowChanged;

    public void Play(string id) => Set($"play {id}", Now with { Playing = [id] });
    public void Stop(string id) => Set($"stop {id}", Now with { Playing = [] });
    public void StopAll() => Set("stopAll", Now with { Playing = [] });
    public void SetVolume(float volume) => Set($"volume {volume:0.00}", Now with { Volume = volume });

    private void Set(string call, SoundNow now)
    {
        lock (Calls) Calls.Add(call);
        Now = now;
        NowChanged?.Invoke();
    }
}
