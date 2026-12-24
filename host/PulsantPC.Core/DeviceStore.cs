using System.Text.Json;

namespace PulsantPC.Core;

public sealed record PairedDevice(string Id, string Name, string PublicKey, DateTimeOffset PairedAt, DateTimeOffset? LastSeen);

/// <summary>Elenco dei telefoni autorizzati, salvato su file.</summary>
public sealed class DeviceStore
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private readonly List<PairedDevice> _devices;

    public event Action? Changed;

    public DeviceStore(string path)
    {
        _path = path;
        _devices = Load(path);
    }

    public IReadOnlyList<PairedDevice> All
    {
        get { lock (_gate) return [.. _devices]; }
    }

    public PairedDevice? Find(string id)
    {
        lock (_gate) return _devices.Find(d => d.Id == id);
    }

    /// <summary>Se lo stesso telefono viene abbinato di nuovo, sostituisce la voce precedente.</summary>
    public PairedDevice Add(string name, byte[] publicKey)
    {
        var key = Convert.ToBase64String(publicKey);
        var device = new PairedDevice(Guid.NewGuid().ToString("N"), name, key, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        lock (_gate)
        {
            _devices.RemoveAll(d => d.PublicKey == key);
            _devices.Add(device);
            Save();
        }
        Changed?.Invoke();
        return device;
    }

    public void Touch(string id)
    {
        lock (_gate)
        {
            var index = _devices.FindIndex(d => d.Id == id);
            if (index < 0) return;
            _devices[index] = _devices[index] with { LastSeen = DateTimeOffset.UtcNow };
            Save();
        }
        Changed?.Invoke();
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            if (_devices.RemoveAll(d => d.Id == id) == 0) return;
            Save();
        }
        Changed?.Invoke();
    }

    private void Save() => AtomicFile.WriteAllBytes(_path, JsonSerializer.SerializeToUtf8Bytes(_devices, Json.Options));

    private static List<PairedDevice> Load(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<PairedDevice>>(File.ReadAllBytes(path), Json.Options) ?? [];
        }
        catch (JsonException)
        {
            // File rovinato: si conserva una copia e si riparte senza telefoni autorizzati.
            File.Move(path, path + ".rovinato", overwrite: true);
            return [];
        }
    }
}

public static class AtomicFile
{
    public static void WriteAllBytes(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }
}
