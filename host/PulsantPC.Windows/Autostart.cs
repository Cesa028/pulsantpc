using Microsoft.Win32;

namespace PulsantPC.Windows;

/// <summary>Avvio automatico con Windows, per il solo utente corrente.</summary>
public static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "PulsantPC";
    private static string Command => $"\"{Environment.ProcessPath}\" --minimized";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(Name) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            if (value) key.SetValue(Name, Command);
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    /// <summary>Se il programma ha cambiato cartella, l'avvio automatico segue la copia aperta adesso.</summary>
    public static void Refresh()
    {
        if (Enabled) Enabled = true;
    }
}
