using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using PulsantPC.Core;

namespace PulsantPC.Windows;

/// <summary>
/// Quali programmi usano l'audio e con che volume. Serve per mostrarli appena si aprono e per applicare,
/// quando iniziano a suonare, il volume scelto nel frattempo. Usato solo dal thread del volume.
/// </summary>
internal sealed class AudioMemory
{
    /// <param name="Planned">Scelto mentre il programma non suonava: va ancora applicato.</param>
    public sealed record Level(float Volume, bool Muted, bool Planned);

    // Windows tiene qui il volume di ogni programma che ha usato l'audio. Si legge soltanto.
    private const string WindowsHistory = @"Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore";
    private static readonly Level Full = new(1, false, false);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(20);

    private readonly string _path;
    private readonly Action<string>? _log;
    private readonly HashSet<string> _played;
    private readonly Dictionary<string, Level> _levels = [];
    private bool _dirty;
    private long _savedAt = Environment.TickCount64;

    public AudioMemory(string path, Action<string>? log)
    {
        _path = path;
        _log = log;
        try
        {
            if (File.Exists(path)) _levels = JsonSerializer.Deserialize<Dictionary<string, Level>>(File.ReadAllBytes(path)) ?? [];
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { /* si riparte da zero */ }
        _played = [.. _levels.Keys, .. ReadWindowsHistory()];
    }

    public bool HasPlans => _levels.Values.Any(l => l.Planned);
    public bool HasPlayed(string file) => _played.Contains(file);
    public Level Last(string file) => _levels.GetValueOrDefault(file, Full);

    public void Plan(string file, float? volume, bool? muted)
    {
        var last = Last(file);
        Set(file, new Level(volume ?? last.Volume, muted ?? last.Muted, true));
    }

    public Level? TakePlan(string file)
    {
        if (Last(file) is not { Planned: true } plan) return null;
        Set(file, plan with { Planned = false });
        return plan;
    }

    public void Seen(string file, float volume, bool muted)
    {
        _played.Add(file);
        Set(file, new Level(volume, muted, false));
    }

    public void SaveSometimes()
    {
        if (_dirty && Environment.TickCount64 - _savedAt > SaveEvery.TotalMilliseconds) Save();
    }

    public void Save()
    {
        if (!_dirty) return;
        _dirty = false;
        _savedAt = Environment.TickCount64;
        try { AtomicFile.WriteAllBytes(_path, JsonSerializer.SerializeToUtf8Bytes(_levels)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log?.Invoke($"Volumi non salvati: {error.Message}"); }
    }

    private void Set(string file, Level level)
    {
        if (_levels.TryGetValue(file, out var old) && old == level) return;
        _levels[file] = level;
        _dirty = true;
    }

    private static HashSet<string> ReadWindowsHistory()
    {
        var files = new HashSet<string>();
        using var history = Registry.CurrentUser.OpenSubKey(WindowsHistory);
        foreach (var name in history?.GetSubKeyNames() ?? [])
        {
            using var entry = history!.OpenSubKey(name);
            // Per esempio: {2}...|\Device\HarddiskVolume3\...\Spotify.exe%b{0000...}
            if (entry?.GetValue(null) is not string text) continue;
            var end = text.LastIndexOf("%b", StringComparison.Ordinal);
            var start = text.LastIndexOf('\\', end < 0 ? text.Length - 1 : end);
            if (end > start && start >= 0) files.Add(text[(start + 1)..end].ToLowerInvariant());
        }
        return files;
    }
}
