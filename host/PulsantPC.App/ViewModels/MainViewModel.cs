using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PulsantPC.App.Services;
using PulsantPC.Core;
using PulsantPC.Windows;

namespace PulsantPC.App.ViewModels;

public sealed record NavEntry(string IconName, string Label, int Number)
{
    public Geometry Icon => (Geometry)System.Windows.Application.Current.FindResource("Icon" + IconName);
    public string Hint => $"{Label} (Ctrl+{Number})";
}

public sealed partial class DeviceViewModel(PairedDevice device, bool connected, DeviceStore store) : ObservableObject
{
    [ObservableProperty] private bool _confirming;

    public string Name => device.Name;
    // "_" segna i tasti rapidi: va raddoppiato, o il lettore di schermo lo perde.
    public string RemoveLabel => $"Rimuovi {device.Name.Replace("_", "__")}";
    public bool Connected => connected;
    public string Status => connected ? "Collegato ora" : $"Visto {Describe(device.LastSeen ?? device.PairedAt)}";

    [RelayCommand] private void AskRemove() => Confirming = true;
    [RelayCommand] private void Cancel() => Confirming = false;
    [RelayCommand] private void Remove() => store.Remove(device.Id);

    private static string Describe(DateTimeOffset moment)
    {
        var local = moment.ToLocalTime();
        var days = (DateTime.Today - local.Date).Days;
        return days switch
        {
            0 => $"oggi alle {local:HH:mm}",
            1 => $"ieri alle {local:HH:mm}",
            _ => $"il {local:dd/MM/yyyy}"
        };
    }
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly HostRuntime _host;
    private readonly Dispatcher _dispatcher;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OnPhones), nameof(OnVolume), nameof(OnSounds), nameof(OnSettings), nameof(OnAbout))]
    private int _page;
    [ObservableProperty] private bool _welcome;
    [ObservableProperty] private bool _noDevices;
    [ObservableProperty] private bool _publicNetwork;
    [ObservableProperty] private bool _firewallClosed;
    [ObservableProperty] private bool _fixingFirewall;
    [ObservableProperty] private string? _startError;
    /// <summary>Testo tecnico dell'ultimo errore imprevisto: si può copiare, non viene mostrato.</summary>
    [ObservableProperty] private string? _errorDetails;
    [ObservableProperty] private string? _toast;
    private int _toastNumber;
    /// <summary>Quello che fa «Annulla» nell'avviso breve, se c'è.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUndo))]
    private Action? _toastUndo;
    public bool CanUndo => ToastUndo is not null;

    public const int SoundsPage = 2;
    public const int SettingsPage = 3;

    public MainViewModel(HostRuntime host, Dispatcher dispatcher)
    {
        _host = host;
        _dispatcher = dispatcher;
        Volume = new VolumeViewModel(host.Volume);
        Pairing = new PairingViewModel(host, dispatcher);
        Updates = new UpdateViewModel(host);
        Sounds = new SoundsViewModel(host, dispatcher, ShowToast);
        host.Volume.StateChanged += state => dispatcher.BeginInvoke(() => Volume.Apply(state));
        host.Devices.Changed += () => dispatcher.BeginInvoke(LoadDevices);
        host.Server.ConnectionsChanged += () => dispatcher.BeginInvoke(LoadDevices);
        host.Server.ConnectionsChanged += () => dispatcher.BeginInvoke(AnnounceConnections);
        host.SaveFailed += error => ErrorDetails = error.ToString();
        LoadDevices();
        Welcome = NoDevices && !host.Settings.WelcomeSeen;
    }

    public IReadOnlyList<NavEntry> Pages { get; } =
    [
        new("Phone", "Telefoni", 1), new("Sliders", "Volume", 2), new("Sounds", "Suoni", 3), new("Settings", "Impostazioni", 4), new("Info", "Informazioni", 5)
    ];

    public VolumeViewModel Volume { get; }
    public PairingViewModel Pairing { get; }
    public UpdateViewModel Updates { get; }
    public SoundsViewModel Sounds { get; }
    public ObservableCollection<DeviceViewModel> Devices { get; } = [];

    public bool OnPhones => Page == 0;
    public bool OnVolume => Page == 1;
    public bool OnSounds => Page == SoundsPage;
    public bool OnSettings => Page == SettingsPage;
    public bool OnAbout => Page == 4;

    public string Version { get; } = "Versione " + Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    public string PcName
    {
        get => _host.Settings.PcName;
        set
        {
            var name = value.Trim();
            if (name.Length == 0) name = Environment.MachineName;
            if (name.Length > 40) name = name[..40];
            if (name != _host.Settings.PcName)
            {
                _host.Settings.PcName = name;
                _host.Advertise();
                if (_host.SaveSettings()) ShowToast("Nome salvato");
            }
            OnPropertyChanged();
        }
    }

    public bool StartWithWindows
    {
        get => Autostart.Enabled;
        set
        {
            Autostart.Enabled = value;
            OnPropertyChanged();
        }
    }

    public bool ThemeSystem { get => Is(ThemeChoice.System); set => Choose(value, ThemeChoice.System); }
    public bool ThemeLight { get => Is(ThemeChoice.Light); set => Choose(value, ThemeChoice.Light); }
    public bool ThemeDark { get => Is(ThemeChoice.Dark); set => Choose(value, ThemeChoice.Dark); }

    public async Task CheckNetworkAsync()
    {
        var problem = await Task.Run(NetworkCheck.Run);
        PublicNetwork = problem == NetworkProblem.PublicNetwork;
        FirewallClosed = problem == NetworkProblem.FirewallClosed;
    }

    [RelayCommand]
    private async Task FixFirewall()
    {
        FixingFirewall = true;
        await NetworkCheck.OpenFirewallAsync();
        await CheckNetworkAsync();
        FixingFirewall = false;
    }

    [RelayCommand] private void OpenNetworkSettings() => NetworkCheck.OpenNetworkSettings();
    [RelayCommand] private async Task RecheckNetwork()
    {
        await CheckNetworkAsync();
        ShowToast(PublicNetwork ? "La rete è ancora pubblica" : FirewallClosed ? "Il firewall blocca ancora PulsantPC" : "Rete a posto");
    }

    [RelayCommand] private void OpenLog() => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_host.Log.Path}\""));
    [RelayCommand] private void ShowPage(string index) => Page = int.Parse(index);

    [RelayCommand] private void OpenLicenses() => Process.Start(new ProcessStartInfo(System.IO.Path.Combine(AppContext.BaseDirectory, "licenses")) { UseShellExecute = true });
    [RelayCommand] private void DismissError() => ErrorDetails = null;

    [RelayCommand]
    private void CopyError()
    {
        try
        {
            System.Windows.Clipboard.SetText($"PulsantPC, {Version}\n{ErrorDetails}");
            ShowToast("Dettagli copiati");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            ShowToast("Appunti occupati da un altro programma. Riprova.");
        }
    }

    private void ShowToast(string text) => ShowToast(text, null);

    private async void ShowToast(string text, Action? undo)
    {
        var number = ++_toastNumber;
        ToastUndo = undo;
        Toast = text;
        await Task.Delay(undo is null ? 3000 : 7000);
        if (number != _toastNumber) return;
        Toast = null;
        ToastUndo = null;
    }

    [RelayCommand]
    private void Undo()
    {
        if (ToastUndo is not { } undo) return;
        Toast = null;
        ToastUndo = null;
        undo();
    }

    private IReadOnlySet<string> _announced = new HashSet<string>();

    private void AnnounceConnections()
    {
        var now = _host.Server.ConnectedDevices;
        var arrived = _host.Devices.All.FirstOrDefault(d => now.Contains(d.Id) && !_announced.Contains(d.Id));
        var left = _host.Devices.All.FirstOrDefault(d => !now.Contains(d.Id) && _announced.Contains(d.Id));
        _announced = now;
        if (arrived is not null) ShowToast($"{arrived.Name} collegato");
        else if (left is not null) ShowToast($"{left.Name} scollegato");
    }

    private void LoadDevices()
    {
        var connected = _host.Server.ConnectedDevices;
        Devices.Clear();
        foreach (var device in _host.Devices.All.OrderByDescending(d => connected.Contains(d.Id)).ThenByDescending(d => d.LastSeen))
            Devices.Add(new DeviceViewModel(device, connected.Contains(device.Id), _host.Devices));
        NoDevices = Devices.Count == 0;
    }

    [RelayCommand]
    private void EndWelcome(string? pair)
    {
        Welcome = false;
        _host.Settings.WelcomeSeen = true;
        _host.SaveSettings();
        if (pair is not null) Pairing.OpenCommand.Execute(null);
    }

    private bool Is(ThemeChoice choice) => _host.Settings.Theme == choice;

    private void Choose(bool selected, ThemeChoice choice)
    {
        if (!selected || Is(choice)) return;
        _host.Settings.Theme = choice;
        _host.SaveSettings();
        Theme.Apply(choice);
    }
}
