using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using PulsantPC.Core;

namespace PulsantPC.Tests;

public sealed class UpdaterTests : IDisposable
{
    private static readonly byte[] Setup = [.. Enumerable.Range(0, 300_000).Select(i => (byte)i)];
    private static readonly Version Current = new(0, 4, 0, 0);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pulsantpc-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public async Task Scarica_e_verifica_la_versione_nuova()
    {
        using var updater = new Updater(new FakeGitHub(Release("v0.5.0")));
        var update = await updater.CheckAsync(Current, default);
        Assert.Equal(new Version(0, 5, 0), update!.Version);
        Assert.Equal(Setup, File.ReadAllBytes(await updater.DownloadAsync(update, _folder, null, default)));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData("v0.4.0")]
    [InlineData("v0.3.9")]
    public async Task Versioni_uguali_o_vecchie_non_contano(string tag)
    {
        using var updater = new Updater(new FakeGitHub(Release(tag)));
        Assert.Null(await updater.CheckAsync(Current, default));
    }

    [Fact]
    public async Task Senza_versioni_pubblicate_non_c_e_errore()
    {
        using var updater = new Updater(new FakeGitHub(null));
        Assert.Null(await updater.CheckAsync(Current, default));
    }

    [Fact]
    public async Task Un_file_alterato_non_si_installa()
    {
        using var updater = new Updater(new FakeGitHub(Release("v0.5.0", sha: new string('a', 64))));
        var update = await updater.CheckAsync(Current, default);
        await Assert.ThrowsAsync<UpdateException>(() => updater.DownloadAsync(update!, _folder, null, default));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task Indirizzi_estranei_sono_rifiutati()
    {
        using var other = new Updater(new FakeGitHub(Release("v0.5.0", url: "https://esempio.it/PulsantPC-Setup-0.5.0.exe")));
        await Assert.ThrowsAsync<UpdateException>(() => other.CheckAsync(Current, default));

        using var redirected = new Updater(new FakeGitHub(Release("v0.5.0"), "https://esempio.it/file.exe"));
        var update = await redirected.CheckAsync(Current, default);
        await Assert.ThrowsAsync<UpdateException>(() => redirected.DownloadAsync(update!, _folder, null, default));
    }

    private static string Release(string tag, string? sha = null, string? url = null)
    {
        var name = $"PulsantPC-Setup-{tag[1..]}.exe";
        return JsonSerializer.Serialize(new
        {
            tag_name = tag, draft = false, prerelease = false,
            assets = new[]
            {
                new
                {
                    name, size = Setup.Length, digest = "sha256:" + (sha ?? Convert.ToHexStringLower(SHA256.HashData(Setup))),
                    browser_download_url = url ?? $"https://github.com/{Updater.Repository}/releases/download/{tag}/{name}"
                }
            }
        });
    }

    private sealed class FakeGitHub(string? release, string storage = "https://release-assets.githubusercontent.com/file") : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) => Task.FromResult(request.RequestUri!.Host switch
        {
            "api.github.com" when release is null => new HttpResponseMessage(HttpStatusCode.NotFound),
            "api.github.com" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(release) },
            "github.com" => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(storage) } },
            "release-assets.githubusercontent.com" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Setup) },
            _ => throw new InvalidOperationException("Indirizzo mai autorizzato: " + request.RequestUri)
        });
    }
}
