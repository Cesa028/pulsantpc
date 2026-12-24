namespace PulsantPC.Core;

public sealed record VolumeItem(string Id, string Name, float Volume, bool Muted);

/// <param name="Master">Assente se il PC non ha uscite audio.</param>
public sealed record VolumeState(VolumeItem? Master, IReadOnlyList<VolumeItem> Apps)
{
    public const string MasterId = "master";
    public static readonly VolumeState Empty = new(null, []);

    public bool Has(string id) => (Master is not null && id == MasterId) || Apps.Any(a => a.Id == id);

    public bool SameAs(VolumeState other) => Master == other.Master && Apps.SequenceEqual(other.Apps);
}

public interface IVolumeController
{
    VolumeState State { get; }
    event Action<VolumeState>? StateChanged;

    void SetVolume(string id, float volume);
    void SetMuted(string id, bool muted);

    /// <summary>Icona PNG del programma, se disponibile.</summary>
    byte[]? GetIcon(string id);
}
