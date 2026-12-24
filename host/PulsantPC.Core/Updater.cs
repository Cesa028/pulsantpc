using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PulsantPC.Core;

public sealed record Update(Version Version, string File, Uri Address, long Size, string Sha256);

/// <summary>Errore da mostrare così com'è.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Legge l'ultima versione pubblicata su GitHub, la scarica e ne controlla nome, indirizzo, dimensione e impronta SHA-256.
/// La richiesta non contiene dati dell'utente. Non installa nulla: decide chi usa il programma.
/// </summary>
public sealed partial class Updater(HttpMessageHandler? handler = null) : IDisposable
{
    public const string Repository = "Cesa028/pulsantpc";
    private const long MaxSize = 300L * 1024 * 1024;
    private const int MaxAnswer = 2 * 1024 * 1024;
    private static readonly Uri Latest = new($"https://api.github.com/repos/{Repository}/releases/latest");
    private static readonly HashSet<string> Hosts = ["api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10) })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        DefaultRequestHeaders = { { "User-Agent", "PulsantPC-updater" } }
    };

    /// <returns>Null se non c'è niente di più nuovo.</returns>
    public async Task<Update?> CheckAsync(Version current, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        return await FriendlyAsync(async () =>
        {
            using var answer = await GetAsync(Latest, limit.Token);
            if (answer.StatusCode == HttpStatusCode.NotFound) return null; // ancora nessuna versione pubblicata
            Expect(answer);
            await using var stream = await answer.Content.ReadAsStreamAsync(limit.Token);
            using var data = new MemoryStream();
            await CopyAsync(stream, MaxAnswer, (part, _) => data.Write(part.Span), limit.Token);
            data.Position = 0;
            using var release = await JsonDocument.ParseAsync(data, cancellationToken: limit.Token);
            return Pick(release.RootElement, current);
        }, cancellation);
    }

    /// <returns>Percorso del file, già verificato.</returns>
    public async Task<string> DownloadAsync(Update update, string folder, IProgress<double>? progress, CancellationToken cancellation)
    {
        var target = Path.Combine(folder, update.File);
        var partial = target + ".part";
        try
        {
            return await FriendlyAsync(async () =>
            {
                Directory.CreateDirectory(folder);
                using var answer = await GetAsync(update.Address, cancellation);
                Expect(answer);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long length;
                await using (var file = File.Create(partial))
                await using (var stream = await answer.Content.ReadAsStreamAsync(cancellation))
                    length = await CopyAsync(stream, update.Size, (part, total) =>
                    {
                        file.Write(part.Span);
                        hash.AppendData(part.Span);
                        progress?.Report((double)total / update.Size);
                    }, cancellation);
                if (length != update.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != update.Sha256)
                    throw new UpdateException("Il file scaricato è incompleto o alterato: non lo installo. Riprova.");
                File.Move(partial, target, overwrite: true);
                return target;
            }, cancellation);
        }
        finally
        {
            try { File.Delete(partial); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static Update? Pick(JsonElement release, Version current)
    {
        if (Flag("draft") || Flag("prerelease")) return null;
        var tag = Text(release, "tag_name");
        if (!TagPattern().IsMatch(tag)) throw new UpdateException("L'ultima versione pubblicata ha un numero che non riconosco.");
        var version = Version.Parse(tag.TrimStart('v'));
        if (version <= new Version(current.Major, current.Minor, Math.Max(current.Build, 0))) return null;

        var name = $"PulsantPC-Setup-{version}.exe";
        var address = $"https://github.com/{Repository}/releases/download/{tag}/{name}";
        foreach (var asset in release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array ? assets.EnumerateArray() : default)
        {
            if (Text(asset, "name") != name) continue;
            var digest = DigestPattern().Match(Text(asset, "digest"));
            if (Text(asset, "browser_download_url") != address || !digest.Success ||
                !asset.TryGetProperty("size", out var size) || !size.TryGetInt64(out var length) || length is <= 0 or > MaxSize) break;
            return new Update(version, name, new Uri(address), length, digest.Groups[1].Value);
        }
        throw new UpdateException($"La versione {version} è uscita, ma non contiene un programma di installazione verificabile.");

        bool Flag(string field) => release.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.True;
        static string Text(JsonElement item, string field) =>
            item.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    }

    private async Task<HttpResponseMessage> GetAsync(Uri address, CancellationToken cancellation)
    {
        for (var hop = 0; hop < 6; hop++)
        {
            if (address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || !Hosts.Contains(address.Host))
                throw new UpdateException("L'indirizzo dell'aggiornamento non è attendibile: non lo scarico.");
            var answer = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellation);
            if ((int)answer.StatusCode is < 300 or >= 400 || answer.Headers.Location is not { } next) return answer;
            answer.Dispose();
            address = new Uri(address, next);
        }
        throw new UpdateException("L'indirizzo dell'aggiornamento non è attendibile: non lo scarico.");
    }

    private static async Task<long> CopyAsync(Stream from, long max, Action<ReadOnlyMemory<byte>, long> onPart, CancellationToken cancellation)
    {
        var buffer = new byte[128 * 1024];
        long total = 0;
        while (true)
        {
            // Una rete ferma non deve lasciare l'operazione appesa.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            var count = await from.ReadAsync(buffer, limit.Token);
            if (count == 0) return total;
            total += count;
            if (total > max) throw new UpdateException("Il file ricevuto è più grande del previsto: non lo uso.");
            onPart(buffer.AsMemory(0, count), total);
        }
    }

    private static void Expect(HttpResponseMessage answer)
    {
        if (answer.StatusCode != HttpStatusCode.OK)
            throw new UpdateException($"GitHub non risponde come previsto (codice {(int)answer.StatusCode}). Riprova più tardi.");
    }

    private static async Task<T> FriendlyAsync<T>(Func<Task<T>> work, CancellationToken cancellation)
    {
        try
        {
            return await work();
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new UpdateException("Non riesco a contattare GitHub. Controlla la connessione a Internet e riprova.", error);
        }
        catch (JsonException error)
        {
            throw new UpdateException("La risposta di GitHub non è leggibile. Riprova più tardi.", error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException("Non riesco a salvare l'aggiornamento. Controlla lo spazio libero sul disco e riprova.", error);
        }
    }

    [GeneratedRegex(@"^v?\d{1,3}\.\d{1,3}\.\d{1,3}$")] private static partial Regex TagPattern();
    [GeneratedRegex("^sha256:([0-9a-f]{64})$")] private static partial Regex DigestPattern();

    public void Dispose() => _http.Dispose();
}
