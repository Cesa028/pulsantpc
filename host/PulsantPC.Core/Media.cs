namespace PulsantPC.Core;

/// <param name="Art">Identificativo della copertina, se c'è.</param>
public sealed record Player(string Id, string App, string Title, string Artist, bool Playing, bool CanToggle, bool CanPrevious, bool CanNext, string? Art);

/// <param name="Players">Il primo è quello che Windows considera principale.</param>
public sealed record MediaState(IReadOnlyList<Player> Players)
{
    public static readonly MediaState Empty = new([]);

    public bool Has(string id) => Players.Any(p => p.Id == id);
    public bool SameAs(MediaState other) => Players.SequenceEqual(other.Players);
}

public enum MediaAction { Play, Pause, Next, Previous }

public interface IMediaController
{
    MediaState State { get; }
    event Action<MediaState>? StateChanged;

    void Run(string id, MediaAction action);

    /// <summary>Copertina JPEG.</summary>
    byte[]? GetArt(string art);
}
