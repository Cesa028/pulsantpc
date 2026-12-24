using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PulsantPC.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace PulsantPC.Windows;

/// <summary>
/// Musica e video in riproduzione, letti dai controlli multimediali di Windows: gli stessi dei tasti della tastiera.
/// Si controlla solo mentre un telefono è collegato. Tutte le chiamate avvengono su un unico thread MTA: gli oggetti di Windows
/// rifiutano di essere usati da altri.
/// </summary>
public sealed class MediaController : IMediaController, IDisposable
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);
    // Dopo un comando si guarda più spesso: il telefono deve vedere subito il risultato.
    private static readonly TimeSpan FastPoll = TimeSpan.FromMilliseconds(100);
    private const int FastMillis = 2000;
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(3);
    // La copertina arriva spesso qualche istante dopo il titolo.
    private const int ArtDelayMillis = 6000;
    private const int ArtSize = 480;
    private const int MaxArtBytes = 8 * 1024 * 1024;

    private readonly Func<bool> _isWatched;
    private readonly Action<string>? _log;
    private readonly ConcurrentQueue<(string Id, MediaAction Action)> _commands = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Dictionary<string, Cover> _covers = [];
    private readonly Dictionary<string, string> _names = [];
    private readonly Thread _thread;
    private volatile bool _stopping;
    private volatile IReadOnlyDictionary<string, byte[]> _arts = new Dictionary<string, byte[]>();
    private volatile MediaState _state = MediaState.Empty;
    private string? _lastError;

    public MediaController(Func<bool> isWatched, Action<string>? log = null)
    {
        _isWatched = isWatched;
        _log = log;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Musica" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public MediaState State => _state;
    public event Action<MediaState>? StateChanged;

    public byte[]? GetArt(string art) => _arts.GetValueOrDefault(art);

    public void Run(string id, MediaAction action)
    {
        _commands.Enqueue((id, action));
        _wake.Set();
    }

    /// <summary>Aggiorna subito, senza attendere il prossimo controllo.</summary>
    public void Refresh() => _wake.Set();

    public void Dispose()
    {
        _stopping = true;
        _wake.Set();
        if (_thread.Join(TimeSpan.FromSeconds(2))) _wake.Dispose();
    }

    private void Loop()
    {
        GlobalSystemMediaTransportControlsSessionManager? manager = null;
        long commandAt = -FastMillis;
        while (true)
        {
            try
            {
                _wake.WaitOne(!_isWatched() ? Timeout.InfiniteTimeSpan : Environment.TickCount64 - commandAt < FastMillis ? FastPoll : Poll);
                if (_stopping) return;
                if (!_isWatched()) continue;
                manager ??= Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask());
                var sessions = Sessions(manager);
                while (_commands.TryDequeue(out var command))
                    if (sessions.FirstOrDefault(s => s.Id == command.Id).Session is { } target)
                    {
                        Execute(target, command.Action);
                        commandAt = Environment.TickCount64;
                    }
                Publish(Read(sessions));
                _lastError = null;
            }
            catch (Exception error) when (error is COMException or TimeoutException or InvalidOperationException or UnauthorizedAccessException or InvalidCastException)
            {
                // Un lettore chiuso proprio ora, o Windows occupato: si riprova al giro dopo.
                if (_lastError != error.Message) _log?.Invoke($"Musica non disponibile: {error.HResult:X8} {error.Message}");
                _lastError = error.Message;
                manager = null;
                Thread.Sleep(Poll);
            }
        }
    }

    private static List<(string Id, Session Session)> Sessions(GlobalSystemMediaTransportControlsSessionManager manager)
    {
        var main = manager.GetCurrentSession()?.SourceAppUserModelId;
        var used = new Dictionary<string, int>();
        return [.. manager.GetSessions().OrderByDescending(s => s.SourceAppUserModelId == main).Select(session =>
        {
            // Il telefono riceve un identificativo opaco. Lo stesso programma può avere più riproduzioni.
            var app = session.SourceAppUserModelId;
            var number = used[app] = used.GetValueOrDefault(app) + 1;
            return (Hash(Encoding.UTF8.GetBytes($"{app}|{number}")), session);
        })];
    }

    private void Execute(Session session, MediaAction action)
    {
        var done = Wait((action switch
        {
            MediaAction.Play => session.TryPlayAsync(),
            MediaAction.Pause => session.TryPauseAsync(),
            MediaAction.Next => session.TrySkipNextAsync(),
            _ => session.TrySkipPreviousAsync()
        }).AsTask());
        if (!done) _log?.Invoke($"{NameOf(session.SourceAppUserModelId)} non ha eseguito il comando {action}");
    }

    private MediaState Read(List<(string Id, Session Session)> sessions)
    {
        var players = new List<Player>();
        foreach (var (id, session) in sessions)
        {
            var media = Wait(session.TryGetMediaPropertiesAsync().AsTask());
            var info = session.GetPlaybackInfo();
            if (media is null || info is null) continue;
            var playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var title = Clean(media.Title);
            if (title.Length == 0 && !playing) continue;
            var artist = Clean(media.Artist);

            if (!_covers.TryGetValue(id, out var cover) || cover.Title != title || cover.Artist != artist)
                _covers[id] = cover = new Cover(title, artist, Environment.TickCount64);
            if (Environment.TickCount64 - cover.Since < ArtDelayMillis || cover.Jpeg is null && playing && cover.Tries++ % 20 == 0)
                LoadArt(cover, media.Thumbnail);

            var can = info.Controls;
            players.Add(new Player(id, NameOf(session.SourceAppUserModelId), title, artist, playing,
                can.IsPlayPauseToggleEnabled || (playing ? can.IsPauseEnabled : can.IsPlayEnabled), can.IsPreviousEnabled, can.IsNextEnabled, cover.Id));
        }
        foreach (var gone in _covers.Keys.Where(id => players.All(p => p.Id != id)).ToList()) _covers.Remove(gone);
        _arts = _covers.Values.Where(c => c.Id is not null).DistinctBy(c => c.Id).ToDictionary(c => c.Id!, c => c.Jpeg!);
        return new MediaState(players);
    }

    private void Publish(MediaState state)
    {
        if (state.SameAs(_state)) return;
        _state = state;
        StateChanged?.Invoke(state);
    }

    private static void LoadArt(Cover cover, IRandomAccessStreamReference? reference)
    {
        if (reference is null) return;
        try
        {
            using var source = Wait(reference.OpenReadAsync().AsTask());
            if (source.Size is 0 or > MaxArtBytes) return;
            using var data = new MemoryStream();
            if (!source.AsStreamForRead().CopyToAsync(data).Wait(CallLimit)) return;
            var original = Hash(data.ToArray());
            if (original == cover.Original) return;
            data.Position = 0;
            cover.Jpeg = Shrink(data);
            cover.Original = original;
            cover.Id = Hash(cover.Jpeg);
        }
        catch (Exception error) when (error is COMException or AggregateException or IOException or NotSupportedException or FileFormatException or TimeoutException or ArgumentException or OverflowException)
        {
            // Senza copertina il telefono mostra un'icona.
        }
    }

    private static byte[] Shrink(Stream data)
    {
        BitmapSource image = BitmapFrame.Create(data, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        var scale = (double)ArtSize / Math.Max(image.PixelWidth, image.PixelHeight);
        if (scale < 1) image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        var encoder = new JpegBitmapEncoder { QualityLevel = 85, Frames = { BitmapFrame.Create(image) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static T Wait<T>(Task<T> task) => task.WaitAsync(CallLimit).GetAwaiter().GetResult();

    private string NameOf(string app)
    {
        if (_names.TryGetValue(app, out var known)) return known;
        // Il menu Start conosce il nome vero anche dei programmi con identificativi illeggibili, come Firefox.
        // I profili dei browser aggiungono qualcosa in coda, per esempio Chrome.UserData.Profile1.
        var name = StartMenuName(app) ?? StartMenuName(app.Split('.')[0]);
        name ??= Path.GetFileNameWithoutExtension(app.Split('!')[^1]);
        return _names[app] = Clean(name) is { Length: > 0 } clean ? char.ToUpper(clean[0]) + clean[1..] : "Programma";
    }

    private static string? StartMenuName(string app) =>
        SHCreateItemFromParsingName(@"shell:AppsFolder\" + app, 0, typeof(IShellItem).GUID, out var item) == 0 && item is not null &&
        item.GetDisplayName(0, out var text) == 0 ? text : null;

    private static string Clean(string? text)
    {
        var clean = new string([.. (text ?? "").Where(c => !char.IsControl(c))]).Trim();
        return clean.Length > 200 ? clean[..200] : clean;
    }

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data).AsSpan(0, 8));

    private sealed class Cover(string title, string artist, long since)
    {
        public string Title => title;
        public string Artist => artist;
        public long Since => since;
        public int Tries { get; set; }
        public string? Original { get; set; }
        public string? Id { get; set; }
        public byte[]? Jpeg { get; set; }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid kind, out IShellItem? item);

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    }
}
