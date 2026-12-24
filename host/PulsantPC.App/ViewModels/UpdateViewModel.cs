using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PulsantPC.App.Services;
using PulsantPC.Core;

namespace PulsantPC.App.ViewModels;

/// <summary>Cerca una versione nuova da solo o su richiesta. Scarica e installa soltanto se si preme il pulsante.</summary>
public sealed partial class UpdateViewModel(HostRuntime host) : ObservableObject
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(15);
    private readonly Updater _updater = new();
    private readonly Version _current = Assembly.GetExecutingAssembly().GetName().Version!;
    private CancellationTokenSource? _download;
    private Update? _update;

    [ObservableProperty] private string? _message;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Ready))] private bool _available;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Ready))] private bool _downloading;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Ready))] private bool _checking;
    [ObservableProperty] private double _progress;

    /// <summary>C'è qualcosa da installare e non si sta facendo altro.</summary>
    public bool Ready => Available && !Downloading && !Checking;
    public string Installed => $"Versione installata: {_current.ToString(3)}";
    public string InstallLabel => $"Scarica e installa {_update?.Version}";

    public string LastCheck => host.Settings.LastUpdateCheck is not { } moment ? "Mai controllato" :
        moment.ToLocalTime() is var local && local.Date == DateTime.Today ? $"Ultimo controllo: oggi alle {local:HH:mm}" : $"Ultimo controllo: {local:dd/MM/yyyy}";

    public bool Automatic
    {
        get => host.Settings.CheckUpdates;
        set
        {
            host.Settings.CheckUpdates = value;
            host.SaveSettings();
            OnPropertyChanged();
        }
    }

    /// <summary>Versione nuova trovata dal controllo automatico, una volta sola per versione.</summary>
    public event Action<string>? Found;
    /// <summary>L'installazione è partita: il programma deve chiudersi.</summary>
    public event Action? Installing;

    /// <summary>In silenzio: senza rete si riprova alla prossima apertura.</summary>
    public async Task CheckQuietlyAsync()
    {
        if (!Automatic || Checking || Downloading || DateTimeOffset.Now - host.Settings.LastUpdateCheck < CheckEvery) return;
        try
        {
            await FindAsync();
        }
        catch (UpdateException error)
        {
            host.Log.Write($"Controllo aggiornamenti non riuscito: {error.InnerException?.Message ?? error.Message}");
            return;
        }
        if (_update is null || host.Settings.AnnouncedVersion == _update.Version.ToString()) return;
        host.Settings.AnnouncedVersion = _update.Version.ToString();
        host.SaveSettings();
        Found?.Invoke(_update.Version.ToString());
    }

    [RelayCommand]
    private async Task Check()
    {
        Checking = true;
        Message = "Controllo in corso...";
        try
        {
            await FindAsync();
            if (_update is null) Message = "Hai già l'ultima versione.";
        }
        catch (UpdateException error)
        {
            Message = error.Message;
        }
        finally
        {
            Checking = false;
        }
    }

    [RelayCommand]
    private async Task Install()
    {
        if (_update is not { } update || Downloading) return;
        using var stop = _download = new CancellationTokenSource();
        Progress = 0;
        Downloading = true;
        Message = $"Scarico la versione {update.Version}...";
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "PulsantPC-aggiornamento");
            var installer = await _updater.DownloadAsync(update, folder, new Progress<double>(value => Progress = value * 100), stop.Token);
            Process.Start(new ProcessStartInfo(installer, "/SILENT") { UseShellExecute = true });
            Installing?.Invoke();
        }
        catch (OperationCanceledException)
        {
            Message = "Scaricamento annullato.";
        }
        catch (UpdateException error)
        {
            Message = error.Message;
        }
        catch (Win32Exception)
        {
            Message = "Installazione annullata. Puoi riprovare quando vuoi.";
        }
        finally
        {
            _download = null;
            Downloading = false;
        }
    }

    [RelayCommand] private void CancelDownload() => _download?.Cancel();

    private async Task FindAsync()
    {
        _update = await _updater.CheckAsync(_current, CancellationToken.None);
        host.Settings.LastUpdateCheck = DateTimeOffset.Now;
        host.SaveSettings();
        Available = _update is not null;
        if (_update is not null) Message = $"È disponibile la versione {_update.Version}.";
        OnPropertyChanged(nameof(InstallLabel));
        OnPropertyChanged(nameof(LastCheck));
    }
}
