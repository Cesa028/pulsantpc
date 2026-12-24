using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PulsantPC.App.Services;
using PulsantPC.App.ViewModels;

namespace PulsantPC.App;

public partial class MainWindow : Window
{
    private readonly HostRuntime _host;
    private bool _closing;

    public MainWindow(HostRuntime host, MainViewModel model)
    {
        _host = host;
        Model = model;
        DataContext = model;
        InitializeComponent();
        RestorePlacement();
        SourceInitialized += (_, _) => Theme.Dress(this);
        // Ogni pagina si apre dall'inizio, anche se quella di prima era stata fatta scorrere.
        model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Page)) PageScroll.ScrollToTop(); };
        model.Sounds.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SoundsViewModel.OnOutputs)) PageScroll.ScrollToTop(); };
        SizeChanged += (_, _) => Compact = ActualWidth < 760;
        Activated += async (_, _) =>
        {
            await model.CheckNetworkAsync();
            await model.Updates.CheckQuietlyAsync();
        };
        IsVisibleChanged += (_, _) =>
        {
            host.WindowVisible = IsVisible;
            if (IsVisible) host.Volume.Refresh();
        };
        PreviewKeyDown += (_, e) =>
        {
            // Invio conferma il testo di una casella, come uscirne.
            if (e.Key == Key.Enter && e.OriginalSource is TextBox box) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            if (e.Key == Key.Escape && model.Pairing.IsOpen)
            {
                model.Pairing.CloseCommand.Execute(null);
                e.Handled = true;
            }
        };
        InputBindings.Add(new KeyBinding(model.Pairing.OpenCommand, Key.N, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(model.UndoCommand, Key.Z, ModifierKeys.Control));
        for (var page = 0; page < model.Pages.Count; page++)
            InputBindings.Add(new KeyBinding(model.ShowPageCommand, Key.D1 + page, ModifierKeys.Control) { CommandParameter = page.ToString() });
        // All'apertura del riquadro il fuoco passa dentro, così Tab e Invio agiscono lì.
        PairingPanel.IsVisibleChanged += (_, _) =>
        {
            if (PairingPanel.IsVisible) Dispatcher.BeginInvoke(() => PairingPanel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
        };
    }

    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(MainWindow));

    /// <summary>Finestra stretta: la barra laterale mostra solo le icone.</summary>
    public bool Compact { get => (bool)GetValue(CompactProperty); private set => SetValue(CompactProperty, value); }

    public MainViewModel Model { get; }
    public event Action? HiddenToTray;

    // ---------- Suoni: file trascinati e ordine ----------

    // Eventi "Preview": altrimenti le caselle di testo rifiuterebbero ciò che ci passa sopra.
    protected override void OnPreviewDragEnter(DragEventArgs e) => OnFilesOver(e);
    protected override void OnPreviewDragOver(DragEventArgs e) => OnFilesOver(e);
    protected override void OnPreviewDragLeave(DragEventArgs e) => Model.Sounds.Dropping = false;

    private void OnFilesOver(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var allowed = !Model.Welcome && !Model.Pairing.IsOpen;
        Model.Sounds.Dropping = allowed;
        e.Effects = allowed ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override async void OnPreviewDrop(DragEventArgs e)
    {
        Model.Sounds.Dropping = false;
        if (Model.Welcome || Model.Pairing.IsOpen || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        Model.Page = MainViewModel.SoundsPage;
        Model.Sounds.OnKeys = true;
        await Model.Sounds.ImportAsync(files);
    }

    private void OnGripMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && ((FrameworkElement)sender).DataContext is SoundViewModel sound)
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(SoundViewModel), sound), DragDropEffects.Move);
    }

    private void OnSoundDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(SoundViewModel)) is not SoundViewModel) return;
        ((SoundViewModel)((FrameworkElement)sender).DataContext).DropHere = true;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnSoundDragLeave(object sender, DragEventArgs e) => ((SoundViewModel)((FrameworkElement)sender).DataContext).DropHere = false;

    private void OnSoundDrop(object sender, DragEventArgs e)
    {
        var target = (SoundViewModel)((FrameworkElement)sender).DataContext;
        target.DropHere = false;
        if (e.Data.GetData(typeof(SoundViewModel)) is not SoundViewModel dragged) return;
        e.Handled = true;
        if (dragged != target) Model.Sounds.MoveTo(dragged, Model.Sounds.Sounds.IndexOf(target));
    }

    private void OnSoundMore(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var sound = (SoundViewModel)button.DataContext;
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = "Sposta su", Command = sound.UpCommand });
        menu.Items.Add(new MenuItem { Header = "Sposta giù", Command = sound.DownCommand });
        foreach (var page in sound.Targets) menu.Items.Add(new MenuItem { Header = page.Label, Command = page.Command });
        menu.Items.Add(new MenuItem { Header = "Elimina", Command = sound.RemoveCommand });
        menu.IsOpen = true;
    }

    public void CloseForReal()
    {
        _closing = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SavePlacement();
        Model.Pairing.CloseCommand.Execute(null);
        if (!_closing)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
        }
        base.OnClosing(e);
    }

    private void SavePlacement()
    {
        var bounds = RestoreBounds;
        if (bounds.IsEmpty) return;
        var settings = _host.Settings;
        (settings.Left, settings.Top, settings.Width, settings.Height) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        _host.SaveSettings();
    }

    private void RestorePlacement()
    {
        var settings = _host.Settings;
        Width = Math.Clamp(settings.Width, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
        Height = Math.Clamp(settings.Height, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
        if (settings.Left is not { } left || settings.Top is not { } top) return;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // Se il monitor di prima non c'è più, la finestra torna al centro.
        if (!screen.Contains(new Point(left + 80, top + 20))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (left, top);
    }
}
