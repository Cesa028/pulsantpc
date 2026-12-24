using System.Security.Cryptography;

namespace PulsantPC.Core;

/// <summary>Richiesta con codice a 6 cifre in attesa della conferma sul PC.</summary>
public sealed class PairingRequest(string deviceName, string code)
{
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string DeviceName => deviceName;
    public string Code => code;
    public Task<bool> Answer => _answer.Task;
    public void Accept() => _answer.TrySetResult(true);
    public void Reject() => _answer.TrySetResult(false);
}

/// <summary>
/// Gli abbinamenti sono possibili solo mentre sul PC è aperta la schermata "Collega un telefono".
/// Il codice nel QR vale una volta sola e scade dopo due minuti.
/// </summary>
public sealed class PairingManager(TimeProvider? time = null)
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(2);
    private const int MaxFailures = 5;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private byte[]? _token;
    private DateTimeOffset _expires;
    private int _failures;
    private PairingRequest? _pending;

    public event Action? TokenChanged;
    public event Action<PairingRequest>? Requested;
    public event Action<PairingRequest>? RequestEnded;
    public event Action<PairedDevice>? Paired;

    public bool IsOpen
    {
        get { lock (_gate) return _token is not null; }
    }

    public (byte[] Token, DateTimeOffset Expires)? Current
    {
        get { lock (_gate) return _token is null ? null : (_token, _expires); }
    }

    /// <summary>Apre l'abbinamento oppure rinnova il codice.</summary>
    public void Open()
    {
        lock (_gate) Renew();
        TokenChanged?.Invoke();
    }

    public void Close()
    {
        PairingRequest? pending;
        lock (_gate)
        {
            _token = null;
            pending = _pending;
        }
        pending?.Reject();
        TokenChanged?.Invoke();
    }

    public bool TryUseToken(byte[] candidate)
    {
        bool valid, renewed = false;
        lock (_gate)
        {
            if (_token is null) return false;
            valid = _time.GetUtcNow() < _expires && CryptographicOperations.FixedTimeEquals(candidate, _token);
            if (valid || ++_failures >= MaxFailures)
            {
                Renew();
                renewed = true;
            }
        }
        if (renewed) TokenChanged?.Invoke();
        return valid;
    }

    /// <summary>Mostra il codice sul PC e attende la conferma. Una sola richiesta per volta.</summary>
    public async Task<bool> ConfirmAsync(string deviceName, string code, CancellationToken cancellation)
    {
        var request = new PairingRequest(deviceName, code);
        lock (_gate)
        {
            if (_token is null || _pending is not null) return false;
            _pending = request;
        }
        try
        {
            Requested?.Invoke(request);
            return await request.Answer.WaitAsync(TokenLifetime, _time, cancellation);
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            lock (_gate) _pending = null;
            RequestEnded?.Invoke(request);
        }
    }

    internal void NotifyPaired(PairedDevice device) => Paired?.Invoke(device);

    private void Renew()
    {
        _token = RandomNumberGenerator.GetBytes(16);
        _expires = _time.GetUtcNow() + TokenLifetime;
        _failures = 0;
    }

    public static string BuildUri(HostIdentity identity, string name, IEnumerable<string> endpoints, byte[] token) =>
        "pulsantpc://pair?v=1" +
        $"&id={identity.HostId}" +
        $"&n={Uri.EscapeDataString(name)}" +
        $"&h={string.Join(',', endpoints)}" +
        $"&f={Base64Url.Encode(identity.Fingerprint)}" +
        $"&t={Base64Url.Encode(token)}";
}
