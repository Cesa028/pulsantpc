using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PulsantPC.App.Services;
using PulsantPC.App.ViewModels;
using Forms = System.Windows.Forms;

namespace PulsantPC.App;

public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _showSignal;
    private EventWaitHandle? _quitSignal;
    private HostRuntime? _host;
    private MainWindow? _window;
    private Forms.NotifyIcon? _tray;
    private bool _updateHint;
    private bool _quitting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var options = Options.Parse(e.Args);

        // Una sola copia per cartella dati: la seconda mostra la finestra della prima.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(options.DataFolder).ToLowerInvariant())).AsSpan(0, 8));
        _single = new Mutex(true, $@"Local\PulsantPC-{key}", out var first);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\PulsantPC-show-{key}");
        _quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\PulsantPC-quit-{key}");
        if (options.Quit)
        {
            if (!first) CloseOther();
            Shutdown();
            return;
        }
        if (!first)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, false);
        ThreadPool.RegisterWaitForSingleObject(_quitSignal, (_, _) => Dispatcher.BeginInvoke(Quit), null, Timeout.Infinite, true);

        _host = new HostRuntime(options);
        if (!e.Args.Contains("--data")) PulsantPC.Windows.Autostart.Refresh();
        DispatcherUnhandledException += (_, failure) =>
        {
            _host.Log.Write($"Errore imprevisto: {failure.Exception}");
            failure.Handled = true;
            if (_window?.Model is not { } current) return;
            current.ErrorDetails = failure.Exception.ToString();
            ShowWindow();
        };

        Theme.Start(_host.Settings.Theme, options.Solid);
        var model = new MainViewModel(_host, Dispatcher);
        _window = new MainWindow(_host, model);
        _window.HiddenToTray += HintTray;
        CreateTray();
        model.Updates.Found += version =>
        {
            _updateHint = true;
            _tray!.ShowBalloonTip(5000, $"È uscita la versione {version}", "Tocca qui per aggiornare PulsantPC.", Forms.ToolTipIcon.None);
        };
        model.Updates.Installing += Quit;
        if (!options.Minimized) ShowWindow();
        else _ = model.Updates.CheckQuietlyAsync();

        try
        {
            await _host.StartAsync();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            _host.Log.Write($"Avvio della connessione non riuscito: {error}");
            model.StartError = "I telefoni non possono collegarsi: le porte di rete sono occupate da un altro programma. Chiudilo e riavvia PulsantPC.";
            ShowWindow();
        }
    }

    /// <summary>Chiede alla copia aperta di chiudersi e aspetta che abbia salvato e finito.</summary>
    private void CloseOther()
    {
        _quitSignal!.Set();
        try { _single!.WaitOne(TimeSpan.FromSeconds(10)); }
        catch (AbandonedMutexException) { } // e' finita senza rilasciarlo: va bene lo stesso
    }

    private void ShowWindow()
    {
        _window!.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void CreateTray()
    {
        using var stream = GetResourceStream(new Uri("Assets/app.ico", UriKind.Relative)).Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "PulsantPC",
            Visible = true
        };
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_updateHint) _window!.Model.Page = MainViewModel.SettingsPage; // la scheda Aggiornamenti è nelle Impostazioni
            ShowWindow();
        };
        _tray.BalloonTipClosed += (_, _) => _updateHint = false;
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        menu.Items.Add(Item("Apri PulsantPC", ShowWindow));
        menu.Items.Add(Item("Collega un telefono", () =>
        {
            ShowWindow();
            _window!.Model.Pairing.OpenCommand.Execute(null);
        }));
        menu.Items.Add(Item("Esci", Quit));
        _tray.MouseUp += (_, click) =>
        {
            if (click.Button == Forms.MouseButtons.Left) ShowWindow();
            if (click.Button != Forms.MouseButtons.Right) return;
            menu.IsOpen = true;
            // Senza il primo piano il menu non si chiuderebbe cliccando altrove.
            if (PresentationSource.FromVisual(menu) is System.Windows.Interop.HwndSource source) SetForegroundWindow(source.Handle);
        };

        static MenuItem Item(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            return item;
        }
    }

    private void HintTray()
    {
        if (_host!.Settings.TrayHintShown) return;
        _host.Settings.TrayHintShown = true;
        _host.SaveSettings();
        _tray!.ShowBalloonTip(5000, "PulsantPC resta attivo", "Lo trovi vicino all'orologio. Per chiuderlo: clic destro, Esci.", Forms.ToolTipIcon.None);
    }

    private async void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _tray!.Visible = false;
        _window!.CloseForReal();
        await _host!.DisposeAsync();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        base.OnExit(e);
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}
