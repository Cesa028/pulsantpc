using System.IO;

namespace PulsantPC.App.Services;

public sealed class Log(string path)
{
    private const long MaxSize = 512 * 1024;
    private readonly Lock _gate = new();

    public string Path => path;

    public void Write(string message)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > MaxSize) File.Move(path, path + ".vecchio", true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch (IOException) { /* il registro non deve mai fermare il programma */ }
        }
    }
}
