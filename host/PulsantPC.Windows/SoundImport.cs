using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using PulsantPC.Core;

namespace PulsantPC.Windows;

public sealed class SoundImportException(string message) : Exception(message);

/// <summary>Copia un file audio nella raccolta, già convertito: così parte subito e non dipende più dall'originale.</summary>
public static class SoundImport
{
    public static readonly string[] Extensions = [".mp3", ".wav", ".m4a", ".aac", ".flac", ".wma"];
    private static readonly TimeSpan MaxLength = TimeSpan.FromMinutes(10);

    public static bool Accepts(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static Sound Run(SoundLibrary library, string source, CancellationToken cancellation)
    {
        var id = SoundLibrary.NewId();
        var target = library.PathOf(id);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            using (var reader = new MediaFoundationReader(source))
            {
                if (reader.TotalTime > MaxLength) throw new SoundImportException("dura più di 10 minuti");
                var samples = Stereo(reader.ToSampleProvider());
                if (samples.WaveFormat.SampleRate != SoundPlayer.Format.SampleRate) samples = new WdlResamplingSampleProvider(samples, SoundPlayer.Format.SampleRate);
                using var writer = new WaveFileWriter(target, new WaveFormat(SoundPlayer.Format.SampleRate, 16, 2));
                var buffer = new float[SoundPlayer.Format.SampleRate * 2];
                var limit = (long)(MaxLength.TotalSeconds + 1) * buffer.Length;
                long total = 0;
                int read;
                while ((read = samples.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    // La durata dichiarata dal file può essere sbagliata.
                    if ((total += read) > limit) throw new SoundImportException("dura più di 10 minuti");
                    writer.WriteSamples(buffer, 0, read);
                }
                if (total == 0) throw new SoundImportException("non contiene audio");
            }
            return new Sound(id, SoundLibrary.CleanName(Path.GetFileNameWithoutExtension(source), "Suono"));
        }
        catch (Exception error)
        {
            File.Delete(target);
            if (error is COMException or InvalidOperationException or ArgumentException or InvalidDataException or FormatException)
                throw new SoundImportException("il file è rovinato o non contiene audio");
            throw;
        }
    }

    private static ISampleProvider Stereo(ISampleProvider source) => source.WaveFormat.Channels switch
    {
        1 => new MonoToStereoSampleProvider(source),
        2 => source,
        // Audio surround: bastano i canali davanti.
        _ => new MultiplexingSampleProvider([source], 2)
    };
}
