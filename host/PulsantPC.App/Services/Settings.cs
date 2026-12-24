using System.IO;
using System.Text.Json;
using PulsantPC.Core;

namespace PulsantPC.App.Services;

public enum ThemeChoice { System, Light, Dark }

public sealed class Settings
{
    public string PcName { get; set; } = Environment.MachineName;
    public ThemeChoice Theme { get; set; }
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 920;
    public double Height { get; set; } = 640;
    /// <summary>L'avviso "resto attivo vicino all'orologio" si mostra una volta sola.</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>La pagina di benvenuto si mostra finché non si sceglie come proseguire.</summary>
    public bool WelcomeSeen { get; set; }

    /// <summary>Cerca da solo una versione nuova all'apertura.</summary>
    public bool CheckUpdates { get; set; } = true;
    public DateTimeOffset? LastUpdateCheck { get; set; }
    /// <summary>Ultima versione nuova già segnalata: non si avvisa due volte.</summary>
    public string? AnnouncedVersion { get; set; }

    private string _path = "";

    public static Settings Load(string path)
    {
        Settings? settings = null;
        try
        {
            if (File.Exists(path)) settings = JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(path));
        }
        catch (JsonException) { /* si riparte dai valori predefiniti */ }
        settings ??= new Settings();
        settings._path = path;
        return settings;
    }

    public void Save() => AtomicFile.WriteAllBytes(_path, JsonSerializer.SerializeToUtf8Bytes(this));
}
