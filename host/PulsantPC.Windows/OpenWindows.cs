using System.Runtime.InteropServices;

namespace PulsantPC.Windows;

/// <summary>Processi che hanno una finestra aperta, anche ridotta a icona.</summary>
internal static unsafe partial class OpenWindows
{
    private const uint Owner = 4;

    public static HashSet<uint> Processes()
    {
        var found = new HashSet<uint>();
        var handle = GCHandle.Alloc(found);
        try
        {
            EnumWindows(&Visit, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        found.Remove((uint)Environment.ProcessId);
        return found;
    }

    [UnmanagedCallersOnly]
    private static int Visit(nint window, nint state)
    {
        if (IsWindowVisible(window) != 0 && GetWindow(window, Owner) == 0 && GetWindowTextLength(window) > 0)
        {
            GetWindowThreadProcessId(window, out var process);
            ((HashSet<uint>)GCHandle.FromIntPtr(state).Target!).Add(process);
        }
        return 1;
    }

    [LibraryImport("user32.dll")]
    private static partial int EnumWindows(delegate* unmanaged<nint, nint, int> visit, nint state);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint relation);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    private static partial int GetWindowTextLength(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);
}
