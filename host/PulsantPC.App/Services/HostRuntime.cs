using System.IO;
using System.Net.NetworkInformation;
using PulsantPC.Core;
using PulsantPC.Windows;

namespace PulsantPC.App.Services;

/// <summary>Mette insieme server, volume e annuncio in rete, e ne gestisce la durata.</summary>
public sealed class HostRuntime : IAsyncDisposable
{
    private readonly Options _options;
    private MdnsAdvertiser? _mdns;

    public HostRuntime(Options options)
    {
        _options = options;
        Log = new Log(Path.Combine(options.DataFolder, "registro.txt"));
        Settings = Settings.Load(Path.Combine(options.DataFolder, "impostazioni.json"));
        Identity = IdentityStore.LoadOrCreate(Path.Combine(options.DataFolder, "identita.json"));
        Devices = new DeviceStore(Path.Combine(options.DataFolder, "telefoni.json"));
        Pairing = new PairingManager();
        Volume = new VolumeController(() => WindowVisible || Server?.ConnectedDevices.Count > 0, Path.Combine(options.DataFolder, "volumi.json"), Log.Write);
        Media = new MediaController(() => Server?.ConnectedDevices.Count > 0, Log.Write);
        Library = new SoundLibrary(options.DataFolder);
        Library.SaveFailed += error =>
        {
            Log.Write($"Suoni non salvati: {error}");
            SaveFailed?.Invoke(error);
        };
        Sounds = new SoundPlayer(Library, () => WindowVisible || Server?.ConnectedDevices.Count > 0, Log.Write);
        Server = new HostServer(Identity, Devices, Pairing, Volume, Media, Sounds, () => Settings.PcName, Log.Write);
        Server.ConnectionsChanged += Volume.Refresh;
        Server.ConnectionsChanged += Media.Refresh;
    }

    public Log Log { get; }
    public Settings Settings { get; }
    public HostIdentity Identity { get; }
    public DeviceStore Devices { get; }
    public PairingManager Pairing { get; }
    public VolumeController Volume { get; }
    public MediaController Media { get; }
    public SoundLibrary Library { get; }
    public SoundPlayer Sounds { get; }
    public HostServer Server { get; }
    public bool WindowVisible { get; set; }

    /// <summary>Impostazioni non salvate: disco pieno, file bloccato o di sola lettura.</summary>
    public event Action<Exception>? SaveFailed;

    /// <summary>La scelta resta valida fino alla chiusura anche se non si riesce a salvarla.</summary>
    public bool SaveSettings()
    {
        try
        {
            Settings.Save();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Impostazioni non salvate: {error}");
            SaveFailed?.Invoke(error);
            return false;
        }
    }

    public async Task StartAsync()
    {
        await Server.StartAsync(_options.Port, _options.LoopbackOnly);
        Advertise();
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
    }

    /// <summary>Da richiamare anche quando cambia il nome del PC.</summary>
    public void Advertise()
    {
        _mdns?.Dispose();
        _mdns = _options.LoopbackOnly ? null : new MdnsAdvertiser(Settings.PcName, Identity.HostId, Server.Port, Log.Write);
    }

    public string? PairingUri()
    {
        var addresses = LanGuard.LocalAddresses();
        return addresses.Count == 0 || Pairing.Current is not { } current
            ? null
            : PairingManager.BuildUri(Identity, Settings.PcName, addresses.Take(4).Select(a => $"{a.Address}:{Server.Port}"), current.Token);
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => Advertise();

    public async ValueTask DisposeAsync()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _mdns?.Dispose();
        await Server.DisposeAsync();
        Sounds.Dispose();
        Library.Dispose();
        Media.Dispose();
        Volume.Dispose();
    }
}
