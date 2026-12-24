using System.Text.Json;

namespace PulsantPC.Core;

/// <param name="Volume">Da 0 a 1, si somma al volume generale dei suoni.</param>
public sealed record Sound(string Id, string Name, float Volume = 1);

public sealed record SoundPage(string Id, string Name, IReadOnlyList<Sound> Sounds);

/// <param name="Output">Dove li sente chi usa il PC. Null: l'uscita predefinita di Windows.</param>
/// <param name="Share">Manda i suoni anche al cavo virtuale, che Discord e i giochi usano come microfono.</param>
/// <param name="ShareOutput">Null: il cavo virtuale trovato da solo.</param>
/// <param name="Microphone">Unisce la voce ai suoni sul cavo virtuale. Si attiva solo dal PC.</param>
public sealed record SoundAudio(
    string? Output = null, float Volume = 0.8f,
    bool Share = false, string? ShareOutput = null, float ShareVolume = 0.8f,
    bool Microphone = false, string? MicrophoneInput = null);

public sealed record SoundBoard(IReadOnlyList<SoundPage> Pages, SoundAudio Audio)
{
    public Sound? Find(string id) => Pages.SelectMany(p => p.Sounds).FirstOrDefault(s => s.Id == id);
}

/// <param name="NoOutput">Il PC non ha un'uscita da cui far sentire i suoni.</param>
public sealed record SoundNow(float Volume, IReadOnlyList<string> Playing, bool NoOutput);

/// <summary>Quello che un telefono può vedere e fare con i suoni.</summary>
public interface ISoundController
{
    SoundBoard Board { get; }
    SoundNow Now { get; }
    event Action? BoardChanged;
    event Action? NowChanged;

    void Play(string id);
    void Stop(string id);
    void StopAll();
    void SetVolume(float volume);
}

/// <summary>Suoni, pagine e scelte audio. I file sono copie, così l'originale si può spostare o cancellare.</summary>
public sealed class SoundLibrary : IDisposable
{
    public const int MaxName = 40;
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(400);

    private readonly string _file;
    private readonly string _folder;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private SoundBoard _board;
    private bool _dirty;

    public SoundLibrary(string dataFolder)
    {
        _file = Path.Combine(dataFolder, "suoni.json");
        _folder = Path.Combine(dataFolder, "suoni");
        _timer = new Timer(_ => Flush());
        _board = Load();
    }

    public SoundBoard Board { get { lock (_gate) return _board; } }
    public event Action? Changed;
    public event Action<Exception>? SaveFailed;

    public static string NewId() => Guid.NewGuid().ToString("N");
    public string PathOf(string id) => Path.Combine(_folder, id + ".wav");

    public static string CleanName(string name, string fallback)
    {
        var text = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        return text.Length == 0 ? fallback : text[..Math.Min(text.Length, MaxName)].Trim();
    }

    public SoundPage AddPage(string name)
    {
        var page = new SoundPage(NewId(), CleanName(name, "Pagina"), []);
        Edit(b => b with { Pages = [.. b.Pages, page] });
        return page;
    }

    public void RenamePage(string id, string name) => EditPage(id, p => p with { Name = CleanName(name, p.Name) });

    public void MovePage(string id, int step) => Edit(b =>
    {
        var pages = b.Pages.ToList();
        var from = pages.FindIndex(p => p.Id == id);
        var to = from + step;
        if (from < 0 || to < 0 || to >= pages.Count) return b;
        (pages[from], pages[to]) = (pages[to], pages[from]);
        return b with { Pages = pages };
    });

    /// <summary>Resta sempre almeno una pagina.</summary>
    public void RemovePage(string id) => Edit(b => b.Pages.Count < 2 ? b : b with { Pages = [.. b.Pages.Where(p => p.Id != id)] });

    /// <summary>Se la pagina è stata eliminata nel frattempo, il suono va nella prima.</summary>
    public void Add(string pageId, Sound sound) => Edit(b =>
    {
        var target = b.Pages.FirstOrDefault(p => p.Id == pageId) ?? b.Pages[0];
        return b with { Pages = [.. b.Pages.Select(p => p == target ? p with { Sounds = [.. p.Sounds, sound] } : p)] };
    });

    public void Rename(string id, string name) => EditSound(id, s => s with { Name = CleanName(name, s.Name) });
    public void SetVolume(string id, float volume) => EditSound(id, s => s with { Volume = Math.Clamp(volume, 0, 1) });
    public void Remove(string id) => Edit(b => Without(b, id));

    /// <param name="index">Posizione finale nella pagina.</param>
    public void Move(string id, string pageId, int index) => Edit(b =>
    {
        if (b.Find(id) is not { } sound || b.Pages.All(p => p.Id != pageId)) return b;
        var rest = Without(b, id);
        return rest with
        {
            Pages = [.. rest.Pages.Select(p =>
            {
                if (p.Id != pageId) return p;
                var sounds = p.Sounds.ToList();
                sounds.Insert(Math.Clamp(index, 0, sounds.Count), sound);
                return p with { Sounds = sounds };
            })]
        };
    });

    public void SetAudio(Func<SoundAudio, SoundAudio> change) => Edit(b => b with { Audio = change(b.Audio) });

    /// <summary>Per annullare un'eliminazione: i file si cancellano solo al prossimo avvio.</summary>
    public void Restore(IReadOnlyList<SoundPage> pages) => Edit(b => b with { Pages = pages });

    private static SoundBoard Without(SoundBoard board, string id) =>
        board with { Pages = [.. board.Pages.Select(p => p.Sounds.Any(s => s.Id == id) ? p with { Sounds = [.. p.Sounds.Where(s => s.Id != id)] } : p)] };

    private void EditPage(string id, Func<SoundPage, SoundPage> change) =>
        Edit(b => b with { Pages = [.. b.Pages.Select(p => p.Id == id ? change(p) : p)] });

    private void EditSound(string id, Func<Sound, Sound> change) =>
        Edit(b => b with { Pages = [.. b.Pages.Select(p => p with { Sounds = [.. p.Sounds.Select(s => s.Id == id ? change(s) : s)] })] });

    private void Edit(Func<SoundBoard, SoundBoard> change)
    {
        lock (_gate)
        {
            _board = change(_board);
            _dirty = true;
            // Trascinando un cursore le modifiche sono tante: si scrive quando ci si ferma.
            _timer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
        }
        Changed?.Invoke();
    }

    public void Flush()
    {
        try
        {
            lock (_gate)
            {
                if (!_dirty) return;
                _dirty = false;
                AtomicFile.WriteAllBytes(_file, JsonSerializer.SerializeToUtf8Bytes(_board, Json.Options));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SaveFailed?.Invoke(error);
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        Flush();
    }

    private SoundBoard Load()
    {
        var empty = new SoundBoard([new SoundPage(NewId(), "Principale", [])], new SoundAudio());
        if (!File.Exists(_file)) return empty;
        try
        {
            var saved = JsonSerializer.Deserialize<SoundBoard>(File.ReadAllBytes(_file), Json.Options);
            // Il nome del file viene dall'identificativo: si accettano solo quelli creati qui.
            var pages = saved?.Pages?.Where(p => p?.Sounds is not null && IsId(p.Id))
                .Select(p => p with { Name = p.Name ?? "Pagina", Sounds = [.. p.Sounds.Where(s => s is not null && IsId(s.Id) && s.Name is not null && File.Exists(PathOf(s.Id)))] })
                .ToList();
            if (pages is null or { Count: 0 }) return empty;
            var board = new SoundBoard(pages, saved!.Audio ?? new SoundAudio());
            RemoveLeftovers(board);
            return board;
        }
        catch (JsonException)
        {
            // Si conserva una copia e non si tocca nessun file audio.
            File.Move(_file, _file + ".rovinato", overwrite: true);
            return empty;
        }
    }

    private static bool IsId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower);

    /// <summary>Cancella le copie dei suoni eliminati nelle aperture precedenti.</summary>
    private void RemoveLeftovers(SoundBoard board)
    {
        if (!Directory.Exists(_folder)) return;
        foreach (var file in Directory.EnumerateFiles(_folder, "*.wav"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!IsId(id) || board.Find(id) is not null) continue;
            try { File.Delete(file); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* si riprova al prossimo avvio */ }
        }
    }
}

/// <summary>
/// Porta la voce al centro. Con le schede audio il microfono è spesso su un canale solo:
/// facendo la media con l'altro, vuoto, gli altri sentirebbero metà volume.
/// </summary>
public sealed class VoiceCentering
{
    private float _left, _right;

    public void Apply(Span<float> stereo)
    {
        for (var i = 0; i + 1 < stereo.Length; i += 2)
        {
            // Picchi che calano piano, in circa un secondo.
            _left = Math.Max(Math.Abs(stereo[i]), _left * 0.99995f);
            _right = Math.Max(Math.Abs(stereo[i + 1]), _right * 0.99995f);
            var value = _right < _left * 0.05f ? stereo[i] : _left < _right * 0.05f ? stereo[i + 1] : (stereo[i] + stereo[i + 1]) / 2;
            stereo[i] = stereo[i + 1] = value;
        }
    }
}
