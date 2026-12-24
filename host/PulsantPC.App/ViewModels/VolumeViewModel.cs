using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PulsantPC.Core;

namespace PulsantPC.App.ViewModels;

public sealed class VolumeItemViewModel(IVolumeController controller, VolumeItem item) : ObservableObject
{
    private float _volume = item.Volume;
    private bool _muted = item.Muted;
    private long _lastEdit;

    public string Id => item.Id;
    public string Name => item.Name;
    public ImageSource? Icon { get; } = LoadIcon(controller.GetIcon(item.Id));
    public bool HasIcon => Icon is not null;
    /// <summary>Percentuale, oppure "Muto".</summary>
    public string Level => _muted ? "Muto" : $"{MathF.Round(_volume * 100)}%";
    public string VolumeLabel => $"Volume di {Name}";
    public string MuteLabel => $"Muto, {Name.Replace("_", "__")}";

    public double Volume
    {
        get => _volume;
        set
        {
            if (!SetProperty(ref _volume, (float)value)) return;
            _lastEdit = Environment.TickCount64;
            OnPropertyChanged(nameof(Level));
            controller.SetVolume(Id, _volume);
        }
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            if (!SetProperty(ref _muted, value)) return;
            _lastEdit = Environment.TickCount64;
            OnPropertyChanged(nameof(Level));
            controller.SetMuted(Id, value);
        }
    }

    public void Update(VolumeItem latest)
    {
        // Durante il trascinamento comanda il cursore, non lo stato appena superato.
        if (Environment.TickCount64 - _lastEdit < 500) return;
        if (SetProperty(ref _volume, latest.Volume, nameof(Volume))) OnPropertyChanged(nameof(Level));
        if (SetProperty(ref _muted, latest.Muted, nameof(Muted))) OnPropertyChanged(nameof(Level));
    }

    private static ImageSource? LoadIcon(byte[]? png)
    {
        if (png is null) return null;
        var image = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        image.Freeze();
        return image;
    }
}

public sealed partial class VolumeViewModel : ObservableObject
{
    private readonly IVolumeController _controller;

    [ObservableProperty] private VolumeItemViewModel? _master;
    [ObservableProperty] private bool _hasOutput;
    [ObservableProperty] private bool _noApps;

    public ObservableCollection<VolumeItemViewModel> Apps { get; } = [];

    public VolumeViewModel(IVolumeController controller)
    {
        _controller = controller;
        Apply(controller.State);
    }

    public void Apply(VolumeState state)
    {
        HasOutput = state.Master is not null;
        if (state.Master is null) Master = null;
        else if (Master is null) Master = new VolumeItemViewModel(_controller, state.Master);
        else Master.Update(state.Master);

        for (var i = Apps.Count - 1; i >= 0; i--)
            if (state.Apps.All(a => a.Id != Apps[i].Id)) Apps.RemoveAt(i);
        for (var i = 0; i < state.Apps.Count; i++)
        {
            var existing = Apps.FirstOrDefault(a => a.Id == state.Apps[i].Id);
            if (existing is null)
            {
                Apps.Insert(i, new VolumeItemViewModel(_controller, state.Apps[i]));
                continue;
            }
            var position = Apps.IndexOf(existing);
            if (position != i) Apps.Move(position, i);
            existing.Update(state.Apps[i]);
        }
        NoApps = HasOutput && Apps.Count == 0;
    }
}
