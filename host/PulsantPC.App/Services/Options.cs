using System.IO;

namespace PulsantPC.App.Services;

/// <summary>Opzioni da riga di comando. --quit chiude la copia aperta: lo usa l'installer. --data, --port, --loopback e --solid servono alle prove.</summary>
public sealed record Options(bool Minimized, string DataFolder, int Port, bool LoopbackOnly, bool Solid, bool Quit)
{
    public static Options Parse(string[] args)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PulsantPC");
        return new Options(args.Contains("--minimized"), Value("--data") ?? folder,
            int.TryParse(Value("--port"), out var port) ? port : Core.HostServer.DefaultPort, args.Contains("--loopback"), args.Contains("--solid"), args.Contains("--quit"));

        string? Value(string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}
