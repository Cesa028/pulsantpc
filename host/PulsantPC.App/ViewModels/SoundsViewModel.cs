using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PulsantPC.App.Services;
using PulsantPC.Core;
using PulsantPC.Windows;

namespace PulsantPC.App.ViewModels;

public sealed partial class SoundViewModel(SoundsViewModel owner, Sound sound) : ObservableObject
{
    private Sound _sound = sound;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayLabel))]
    private bool _playing;
    /// <summary>Durante il trascinamento indica dove finirà il suono.</summary>
    [ObservableProperty] private bool _dropHere;

    public string Id => _sound.Id;
    public string PlayLabel => $"{(Playing ? "Ferma" : "Ascolta")} {_sound.Name.Replace("_", "__")}";
    public string VolumeLabel => $"Volume di {_sound.Name}";
    public string MoreLabel => $"Altre azioni per {_sound.Name.Replace("_", "__")}";

    public string Name
    {
        get => _sound.Name;
        set
        {
            owner.Library.Rename(Id, value);
            OnPropertyChanged(); // un nome vuoto torna quello di prima
        }
    }

    public double Volume { get => _sound.Volume; set => owner.Library.SetVolume(Id, (float)value); }

    public void Update(Sound latest)
    {
        var before = _sound;
        _sound = latest;
        if (before.Volume != latest.Volume) OnPropertyChanged(nameof(Volume));
        if (before.Name == latest.Name) return;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(PlayLabel));
        OnPropertyChanged(nameof(VolumeLabel));
        OnPropertyChanged(nameof(MoreLabel));
    }

    [RelayCommand]
    private void Toggle()
    {
        if (Playing) owner.Player.Stop(Id);
        else owner.Player.Play(Id);
    }

    [RelayCommand] private void Up() => owner.Shift(this, -1);
    [RelayCommand] private void Down() => owner.Shift(this, 1);
    [RelayCommand] private void Remove() => owner.Remove(this);

    /// <summary>Le altre pagine, per il menu "Sposta in".</summary>
    public IEnumerable<PageTarget> Targets => owner.Pages.Where(p => !p.Selected)
        .Select(p => new PageTarget($"Sposta in «{p.Name.Replace("_", "__")}»", new RelayCommand(() => owner.Library.Move(Id, p.Id, int.MaxValue))));
}

public sealed record PageTarget(string Label, IRelayCommand Command);

public sealed partial class SoundPageViewModel(SoundsViewModel owner, SoundPage page) : ObservableObject
{
    [ObservableProperty] private string _name = page.Name;
    [ObservableProperty] private bool _selected;

    public string Id => page.Id;

    partial void OnSelectedChanged(bool value)
    {
        if (value) owner.Select(this);
    }
}

/// <summary>Pagina Suoni: raccolta, ordine, uscite e microfono.</summary>
public sealed partial class SoundsViewModel : ObservableObject
{
    private readonly Action<string, Action?> _toast;
    private IReadOnlyList<SoundPage>? _afterRemoval;
    private CancellationTokenSource? _import;
    private string? _pageId;

    [ObservableProperty] private bool _noSounds;
    [ObservableProperty] private bool _manyPages;
    [ObservableProperty] private bool _anyPlaying;
    [ObservableProperty] private string? _importing;
    /// <summary>File non aggiunti e motivo.</summary>
    [ObservableProperty] private string? _importProblem;
    [ObservableProperty] private bool _dropping;

    public SoundsViewModel(HostRuntime host, Dispatcher dispatcher, Action<string, Action?> toast)
    {
        Library = host.Library;
        Player = host.Sounds;
        _toast = toast;
        Player.BoardChanged += () => dispatcher.BeginInvoke(Load);
        Player.NowChanged += () => dispatcher.BeginInvoke(ShowPlaying);
        Player.DevicesChanged += () => dispatcher.BeginInvoke(ShowDevices);
        Load();
        ShowDevices();
    }

    public SoundLibrary Library { get; }
    public SoundPlayer Player { get; }
    public ObservableCollection<SoundPageViewModel> Pages { get; } = [];
    public ObservableCollection<SoundViewModel> Sounds { get; } = [];

    // ---------- Raccolta ----------

    private void Load()
    {
        var board = Library.Board;
        if (_afterRemoval is not null && !ReferenceEquals(_afterRemoval, board.Pages) && !SamePages(_afterRemoval, board.Pages)) _afterRemoval = null;

        for (var i = 0; i < board.Pages.Count; i++)
        {
            var page = board.Pages[i];
            var known = Pages.FirstOrDefault(p => p.Id == page.Id);
            if (known is null) Pages.Insert(i, new SoundPageViewModel(this, page));
            else
            {
                if (Pages.IndexOf(known) != i) Pages.Move(Pages.IndexOf(known), i);
                known.Name = page.Name;
            }
        }
        while (Pages.Count > board.Pages.Count) Pages.RemoveAt(Pages.Count - 1);
        ManyPages = Pages.Count > 1;

        var current = Pages.FirstOrDefault(p => p.Id == _pageId) ?? Pages[0];
        _pageId = current.Id;
        foreach (var page in Pages) page.Selected = page == current;
        OnPropertyChanged(nameof(PageName));
        LoadSounds(board.Pages.First(p => p.Id == _pageId).Sounds);
        OnPropertyChanged(nameof(Volume));
        OnPropertyChanged(nameof(VolumeText));
        OnPropertyChanged(nameof(ShareVolume));
        OnPropertyChanged(nameof(ShareVolumeText));
    }

    private static bool SamePages(IReadOnlyList<SoundPage> a, IReadOnlyList<SoundPage> b) =>
        a.Count == b.Count && a.Zip(b).All(x => x.First.Id == x.Second.Id && x.First.Name == x.Second.Name && x.First.Sounds.SequenceEqual(x.Second.Sounds));

    private void LoadSounds(IReadOnlyList<Sound> sounds)
    {
        for (var i = Sounds.Count - 1; i >= 0; i--)
            if (sounds.All(s => s.Id != Sounds[i].Id)) Sounds.RemoveAt(i);
        for (var i = 0; i < sounds.Count; i++)
        {
            var known = Sounds.FirstOrDefault(s => s.Id == sounds[i].Id);
            if (known is null) Sounds.Insert(i, new SoundViewModel(this, sounds[i]));
            else
            {
                if (Sounds.IndexOf(known) != i) Sounds.Move(Sounds.IndexOf(known), i);
                known.Update(sounds[i]);
            }
        }
        NoSounds = Sounds.Count == 0;
        ShowPlaying();
    }

    private void ShowPlaying()
    {
        var playing = Player.Now.Playing;
        foreach (var sound in Sounds) sound.Playing = playing.Contains(sound.Id);
        AnyPlaying = playing.Count > 0;
    }

    public void Select(SoundPageViewModel page)
    {
        if (page.Id == _pageId) return;
        _pageId = page.Id;
        Load();
    }

    public string PageName
    {
        get => Pages.FirstOrDefault(p => p.Id == _pageId)?.Name ?? "";
        set => Library.RenamePage(_pageId!, value);
    }

    [RelayCommand]
    private void AddPage()
    {
        _pageId = Library.AddPage($"Pagina {Pages.Count + 1}").Id;
        Load();
    }

    [RelayCommand] private void PageLeft() => Library.MovePage(_pageId!, -1);
    [RelayCommand] private void PageRight() => Library.MovePage(_pageId!, 1);

    [RelayCommand]
    private void RemovePage()
    {
        var name = PageName;
        Undoable(() => Library.RemovePage(_pageId!), $"Pagina «{name}» eliminata");
    }

    public void Remove(SoundViewModel sound) => Undoable(() => Library.Remove(sound.Id), $"«{sound.Name}» eliminato");

    private void Undoable(Action change, string text)
    {
        var before = Library.Board.Pages;
        change();
        _afterRemoval = Library.Board.Pages;
        _toast(text, () =>
        {
            if (_afterRemoval is not null) Library.Restore(before);
            else _toast("Nel frattempo i suoni sono cambiati: non posso annullare", null);
        });
    }

    public void Shift(SoundViewModel sound, int step) => MoveTo(sound, Sounds.IndexOf(sound) + step);

    public void MoveTo(SoundViewModel sound, int index)
    {
        if (index >= 0 && index < Sounds.Count) Library.Move(sound.Id, _pageId!, index);
    }

    /// <summary>La pagina ha due parti: i tasti, oppure uscita e Discord.</summary>
    public bool OnKeys { get => !OnOutputs; set => OnOutputs = !value; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OnKeys))]
    private bool _onOutputs;

    [RelayCommand] private void StopAll() => Player.StopAll();

    [RelayCommand]
    private async Task ChooseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Aggiungi suoni", Multiselect = true,
            Filter = $"File audio|{string.Join(';', SoundImport.Extensions.Select(e => "*" + e))}"
        };
        if (dialog.ShowDialog() == true) await ImportAsync(dialog.FileNames);
    }

    public async Task ImportAsync(IReadOnlyList<string> files)
    {
        if (_import is not null || files.Count == 0) return;
        using var import = _import = new CancellationTokenSource();
        var page = _pageId!;
        var problems = new List<string>();
        var added = 0;
        ImportProblem = null;
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                var name = Path.GetFileName(file);
                Importing = files.Count == 1 ? $"Aggiungo {name}..." : $"Aggiungo {i + 1} di {files.Count}: {name}";
                try
                {
                    if (!SoundImport.Accepts(file)) throw new SoundImportException("formato non supportato. Usa MP3, WAV, M4A o FLAC");
                    var sound = await Task.Run(() => SoundImport.Run(Library, file, import.Token), import.Token);
                    Library.Add(page, sound);
                    added++;
                }
                catch (SoundImportException error) { problems.Add($"{name}: {error.Message}."); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    problems.Add($"{name}: non riesco a copiarlo. Controlla che il file esista e che ci sia spazio sul disco.");
                }
            }
        }
        catch (OperationCanceledException) { /* restano i suoni già aggiunti */ }
        finally
        {
            _import = null;
            Importing = null;
        }
        if (problems.Count > 0) ImportProblem = string.Join('\n', problems.Take(5)) + (problems.Count > 5 ? $"\ne altri {problems.Count - 5}." : "");
        if (added > 0) _toast(added == 1 ? "Suono aggiunto" : $"{added} suoni aggiunti", null);
        else if (problems.Count == 0) _toast("Nessun suono aggiunto", null);
    }

    [RelayCommand] private void CancelImport() => _import?.Cancel();
    [RelayCommand] private void DismissImportProblem() => ImportProblem = null;

    // ---------- Uscite e microfono ----------

    private static readonly AudioDevice DefaultOutput = new("", "Predefinita di Windows");
    private static readonly AudioDevice AutoCable = new("", "Trova da solo il cavo virtuale");
    private static readonly AudioDevice DefaultInput = new("", "Predefinito di Windows");

    private SoundAudio Audio => Library.Board.Audio;

    public ObservableCollection<AudioDevice> Outputs { get; } = [];
    public ObservableCollection<AudioDevice> ShareOutputs { get; } = [];
    public ObservableCollection<AudioDevice> Inputs { get; } = [];

    public double Volume { get => Audio.Volume; set => Player.SetVolume((float)value); }
    public string VolumeText => Percent(Audio.Volume);
    public double ShareVolume { get => Audio.ShareVolume; set => Library.SetAudio(a => a with { ShareVolume = (float)value }); }
    public string ShareVolumeText => Percent(Audio.ShareVolume);
    private static string Percent(float value) => $"{MathF.Round(value * 100)}%";

    // Mentre si aggiorna l'elenco la casella vale null per un istante: non è una scelta.
    public AudioDevice? Output { get => Pick(Outputs, Audio.Output); set { if (value is not null) Library.SetAudio(a => a with { Output = IdOf(value) }); } }
    public AudioDevice? ShareOutput { get => Pick(ShareOutputs, Audio.ShareOutput); set { if (value is not null) Library.SetAudio(a => a with { ShareOutput = IdOf(value) }); } }
    public AudioDevice? Input { get => Pick(Inputs, Audio.MicrophoneInput); set { if (value is not null) Library.SetAudio(a => a with { MicrophoneInput = IdOf(value) }); } }

    private static string? IdOf(AudioDevice device) => device.Id.Length == 0 ? null : device.Id;
    private static AudioDevice? Pick(ObservableCollection<AudioDevice> list, string? id) => list.FirstOrDefault(d => d.Id == (id ?? "")) ?? list.FirstOrDefault();

    public bool Share
    {
        get => Audio.Share;
        set
        {
            Library.SetAudio(a => a with { Share = value });
            OnPropertyChanged();
        }
    }

    public bool Microphone
    {
        get => Audio.Microphone;
        set
        {
            Library.SetAudio(a => a with { Microphone = value });
            OnPropertyChanged();
        }
    }

    public bool NoCable => Player.Devices.Share == ShareStatus.NoCable;
    public bool ShareReady => Player.Devices.Share == ShareStatus.Ready;
    public string? ShareProblem => Player.Devices.Share switch
    {
        ShareStatus.SameAsOutput => "È la stessa uscita da cui senti tu. Scegline un'altra.",
        ShareStatus.Failed => "Questa uscita non risponde. Chiudi i programmi che la usano o scegline un'altra.",
        _ => null
    };
    public string? VoiceProblem => Microphone && Player.Devices.Voice == VoiceStatus.Failed
        ? "Il microfono non risponde. Controlla che sia collegato e che Windows permetta alle app di usarlo." : null;

    private void ShowDevices()
    {
        var devices = Player.Devices;
        Fill(Outputs, [DefaultOutput, .. devices.Outputs]);
        Fill(ShareOutputs, [AutoCable, .. devices.Outputs]);
        Fill(Inputs, [DefaultInput, .. devices.Inputs.Where(d => !SoundPlayer.IsVirtualCable(d.Name))]);
        foreach (var name in new[] { nameof(Output), nameof(ShareOutput), nameof(Input), nameof(NoCable), nameof(ShareReady), nameof(ShareProblem), nameof(VoiceProblem) })
            OnPropertyChanged(name);
    }

    private static void Fill(ObservableCollection<AudioDevice> list, IReadOnlyList<AudioDevice> latest)
    {
        for (var i = list.Count - 1; i >= 0; i--)
            if (!latest.Contains(list[i])) list.RemoveAt(i);
        for (var i = 0; i < latest.Count; i++)
            if (!list.Contains(latest[i])) list.Insert(i, latest[i]);
    }

    /// <summary>Il pacchetto originale di VB-Audio, copiato dall'installer accanto al programma.</summary>
    private static readonly string CableSetup = Path.Combine(AppContext.BaseDirectory, "VB-CABLE", "VBCABLE_Setup_x64.exe");
    public bool CableIncluded { get; } = File.Exists(CableSetup);

    [RelayCommand]
    private async Task InstallCable()
    {
        try
        {
            using var setup = Process.Start(new ProcessStartInfo(CableSetup) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(CableSetup)! })!;
            await setup.WaitForExitAsync();
        }
        catch (Win32Exception)
        {
            _toast("Installazione annullata", null);
            return;
        }
        await Recheck();
    }

    [RelayCommand] private void OpenCableSite() => Process.Start(new ProcessStartInfo("https://www.vb-cable.com") { UseShellExecute = true });
    [RelayCommand] private void OpenMicrophoneSettings() => Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });

    [RelayCommand]
    private async Task Recheck()
    {
        Player.Refresh();
        await Task.Delay(400);
        _toast(NoCable ? "Il microfono virtuale non c'è ancora. Se l'hai appena installato, riavvia il PC." : "Microfono virtuale trovato", null);
    }
}
