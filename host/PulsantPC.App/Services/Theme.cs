using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace PulsantPC.App.Services;

/// <summary>
/// Tema chiaro o scuro e vetro. Il vetro (sfocatura di ciò che sta dietro la finestra) serve Windows 11 con gli
/// effetti di trasparenza accesi; in tutti gli altri casi, contrasto elevato compreso, le superfici sono piene.
/// </summary>
public static partial class Theme
{
    // Posizioni in App.xaml
    private const int ColorsSlot = 1, GlassSlot = 2;

    private static ThemeChoice _choice;
    private static bool _solid;

    public static bool IsDark { get; private set; }
    public static bool Glass { get; private set; }

    /// <param name="solid">vero per provare le superfici piene anche dove il vetro funziona</param>
    public static void Start(ThemeChoice choice, bool solid)
    {
        _solid = solid;
        Apply(choice);
        SystemEvents.UserPreferenceChanged += (_, change) =>
        {
            if (change.Category is UserPreferenceCategory.General or UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color)
                Application.Current?.Dispatcher.BeginInvoke(() => Apply(_choice));
        };
    }

    public static void Apply(ThemeChoice choice)
    {
        _choice = choice;
        IsDark = choice == ThemeChoice.Dark || (choice == ThemeChoice.System && SystemUsesDark());
        Glass = !_solid && GlassAvailable();
        Load();
        foreach (Window window in Application.Current.Windows) Dress(window);
    }

    /// <summary>Applica alla finestra la barra del titolo e lo sfondo sfocato.</summary>
    public static void Dress(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        Set(handle, 20, IsDark ? 1 : 0);
        if (Glass)
        {
            HwndSource.FromHwnd(handle)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
            var all = new Margins(-1, -1, -1, -1);
            if (DwmExtendFrameIntoClientArea(handle, ref all) != 0 || Set(handle, 38, 3) != 0)
            {
                // Windows ha rifiutato l'effetto: superfici piene.
                _solid = true;
                Glass = false;
                Load();
            }
        }
        if (!Glass) Set(handle, 38, 1);
        var side = ((SolidColorBrush)Application.Current.FindResource("SideBg")).Color;
        Set(handle, 35, side.R | side.G << 8 | side.B << 16); // Windows 11; altrove viene ignorato
    }

    private static void Load()
    {
        var name = IsDark ? "Dark" : "Light";
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        dictionaries[ColorsSlot] = Themed(name);
        dictionaries[GlassSlot] = Glass ? Themed(name + "Glass") : [];

        static ResourceDictionary Themed(string file) => new() { Source = new Uri($"Themes/{file}.xaml", UriKind.Relative) };
    }

    private const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static bool SystemUsesDark() => Registry.GetValue(Personalize, "AppsUseLightTheme", 1) is 0;

    private static bool GlassAvailable() =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && !SystemParameters.HighContrast && !SystemParameters.IsRemoteSession
        && Registry.GetValue(Personalize, "EnableTransparency", 1) is not 0;

    private static int Set(nint window, int attribute, int value) => DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Margins(int Left, int Right, int Top, int Bottom);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);
}
