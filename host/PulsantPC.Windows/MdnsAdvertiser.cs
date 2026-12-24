using System.Runtime.InteropServices;

namespace PulsantPC.Windows;

/// <summary>Annuncia il PC sulla rete locale con il servizio mDNS già incluso in Windows.</summary>
public sealed unsafe partial class MdnsAdvertiser : IDisposable
{
    public const string ServiceType = "_pulsantpc._tcp";
    private const int RequestPending = 9506;

    private readonly Action<string>? _log;
    // Windows usa la richiesta anche dopo la chiamata: resta allocata finché il programma è aperto.
    private readonly RegisterRequest* _request;
    private bool _registered;

    public MdnsAdvertiser(string pcName, string hostId, int port, Action<string>? log = null)
    {
        _log = log;
        // Un punto separerebbe il nome in più parti.
        var label = new string([.. pcName.Where(c => c is not ('.' or '\\') && !char.IsControl(c))]);
        if (label.Length == 0) label = "PC";
        if (label.Length > 40) label = label[..40];

        var keys = stackalloc nint[2];
        var values = stackalloc nint[2];
        keys[0] = Marshal.StringToHGlobalUni("id");
        values[0] = Marshal.StringToHGlobalUni(hostId);
        keys[1] = Marshal.StringToHGlobalUni("v");
        values[1] = Marshal.StringToHGlobalUni("1");
        var instance = DnsServiceConstructInstance($"{label}.{ServiceType}.local", $"{Environment.MachineName}.local",
            0, 0, (ushort)port, 0, 0, 2, keys, values);
        for (var i = 0; i < 2; i++)
        {
            Marshal.FreeHGlobal(keys[i]);
            Marshal.FreeHGlobal(values[i]);
        }

        _request = (RegisterRequest*)NativeMemory.AllocZeroed((nuint)sizeof(RegisterRequest));
        if (instance == 0)
        {
            _log?.Invoke("Annuncio in rete non riuscito");
            return;
        }
        _request->Version = 1;
        _request->Instance = instance;
        _request->Callback = &Completed;
        var result = DnsServiceRegister(_request, 0);
        _registered = result == RequestPending;
        if (!_registered) _log?.Invoke($"Annuncio in rete non riuscito ({result})");
    }

    public void Dispose()
    {
        if (!_registered) return;
        _registered = false;
        DnsServiceDeRegister(_request, 0);
    }

    [UnmanagedCallersOnly]
    private static void Completed(uint status, nint context, nint instance)
    {
        if (instance != 0) DnsServiceFreeInstance(instance);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RegisterRequest
    {
        public uint Version;
        public uint InterfaceIndex;
        public nint Instance;
        public delegate* unmanaged<uint, nint, nint, void> Callback;
        public nint Context;
        public nint Credentials;
        public int UnicastEnabled;
    }

    [LibraryImport("dnsapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint DnsServiceConstructInstance(string serviceName, string hostName, nint ip4, nint ip6,
        ushort port, ushort priority, ushort weight, uint propertyCount, nint* keys, nint* values);

    [LibraryImport("dnsapi.dll")]
    private static partial int DnsServiceRegister(RegisterRequest* request, nint cancel);

    [LibraryImport("dnsapi.dll")]
    private static partial int DnsServiceDeRegister(RegisterRequest* request, nint cancel);

    [LibraryImport("dnsapi.dll")]
    private static partial void DnsServiceFreeInstance(nint instance);
}
