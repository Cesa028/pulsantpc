using System.Net.WebSockets;
using PulsantPC.Core;

namespace PulsantPC.Tests;

public sealed class ServerTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pulsantpc-test").FullName;
    private readonly PairingManager _pairing = new();
    private readonly FakeVolume _volume = new();
    private readonly FakeMedia _media = new();
    private readonly FakeSounds _sounds = new();
    private DeviceStore _devices = null!;
    private HostServer _server = null!;

    public async Task InitializeAsync()
    {
        _devices = new DeviceStore(Path.Combine(_folder, "telefoni.json"));
        _server = new HostServer(HostIdentity.FromPfx("host-1", HostIdentity.CreatePfx()), _devices, _pairing, _volume, _media, _sounds, () => "PC di prova");
        await _server.StartAsync(0, loopbackOnly: true);
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        Directory.Delete(_folder, true);
    }

    private async Task<(Phone Phone, string DeviceId)> PairAsync()
    {
        _pairing.Open();
        var phone = await new Phone().ConnectAsync(_server.Port);
        await phone.PairWithTokenAsync(_pairing.Current!.Value.Token);
        var id = (await phone.ExpectAsync("pair.ok")).GetProperty("deviceId").GetString()!;
        await phone.ExpectAsync("volume.state");
        return (phone, id);
    }

    [Fact]
    public async Task Qr_abbina_e_consente_il_volume()
    {
        var (phone, _) = await PairAsync();
        await phone.SendAsync(new { t = "volume.set", id = "master", value = 0.25 });
        var state = await phone.ExpectAsync("volume.state");
        Assert.Equal(0.25f, state.GetProperty("master").GetProperty("volume").GetSingle());
        Assert.Equal("Pixel", Assert.Single(_devices.All).Name);
    }

    [Fact]
    public async Task Il_codice_qr_vale_una_sola_volta()
    {
        _pairing.Open();
        var token = _pairing.Current!.Value.Token;
        using var first = await new Phone().ConnectAsync(_server.Port);
        await first.PairWithTokenAsync(token);
        await first.ExpectAsync("pair.ok");
        using var second = await new Phone().ConnectAsync(_server.Port);
        await second.PairWithTokenAsync(token);
        Assert.Equal("token_expired", await second.ExpectFailureAsync());
    }

    [Fact]
    public async Task Senza_schermata_aperta_non_ci_si_abbina()
    {
        using var phone = await new Phone().ConnectAsync(_server.Port);
        await phone.PairWithTokenAsync(new byte[16]);
        Assert.Equal("pairing_closed", await phone.ExpectFailureAsync());
    }

    [Fact]
    public async Task Il_telefono_abbinato_rientra_con_la_sua_chiave()
    {
        var (phone, id) = await PairAsync();
        phone.Socket.Abort();
        using var again = await new Phone(phone.Key).ConnectAsync(_server.Port);
        await again.AuthenticateAsync(id);
        await again.ExpectAsync("session.ready");
    }

    [Fact]
    public async Task Una_chiave_diversa_viene_rifiutata()
    {
        var (_, id) = await PairAsync();
        using var thief = await new Phone().ConnectAsync(_server.Port);
        await thief.AuthenticateAsync(id);
        Assert.Equal("bad_signature", await thief.ExpectFailureAsync());
    }

    [Fact]
    public async Task Rimuovere_un_telefono_lo_scollega_e_lo_blocca()
    {
        var (phone, id) = await PairAsync();
        _devices.Remove(id);
        Assert.Equal("not_paired", await phone.ExpectFailureAsync());
        using var again = await new Phone(phone.Key).ConnectAsync(_server.Port);
        await again.AuthenticateAsync(id);
        Assert.Equal("not_paired", await again.ExpectFailureAsync());
    }

    [Theory]
    [InlineData("volume.set")]
    [InlineData("media.pause")]
    [InlineData("run")]
    public async Task Senza_accesso_nessun_comando(string type)
    {
        using var phone = await new Phone().ConnectAsync(_server.Port);
        await phone.SendAsync(new { t = type, id = "master", value = 0.1 });
        Assert.Equal("bad_request", (await phone.ExpectAsync("error")).GetProperty("reason").GetString());
        Assert.Empty(_volume.Calls);
        Assert.Empty(_media.Calls);
    }

    [Fact]
    public async Task Azioni_o_valori_non_previsti_chiudono_la_connessione()
    {
        foreach (var bad in new object[]
                 {
                     new { t = "run", path = "cmd.exe" },
                     new { t = "volume.set", id = "master", value = 7 },
                     new { t = "volume.set", id = "master", value = "1" },
                     new { t = "mute.set", id = "master", muted = 1 },
                     new { t = "media.stop", id = "m1" },
                     new { t = "media.play" },
                     new { t = "volume.set", id = new string('x', 9000), value = 0.5 }
                 })
        {
            var (phone, _) = await PairAsync();
            await phone.SendAsync(bad);
            await phone.ExpectAsync("error");
            Assert.Null(await phone.ReceiveAsync());
        }
        Assert.Empty(_volume.Calls);
        Assert.Empty(_media.Calls);
    }

    [Fact]
    public async Task Codice_a_sei_cifre_uguale_sui_due_lati()
    {
        _pairing.Open();
        var shown = new TaskCompletionSource<PairingRequest>();
        _pairing.Requested += shown.SetResult;
        using var phone = await new Phone().ConnectAsync(_server.Port);
        await phone.SendAsync(new { t = "pair.begin", name = "Pixel", publicKey = phone.PublicKey, sig = phone.Sign(Proofs.PairPayload(phone.Fingerprint, phone.Nonce, [])) });
        var commit = (await phone.ExpectAsync("pair.commit")).GetProperty("commit").GetBytesFromBase64();
        var nonce = new byte[32];
        await phone.SendAsync(new { t = "pair.nonce", nonce });
        var hostNonce = (await phone.ExpectAsync("pair.reveal")).GetProperty("nonce").GetBytesFromBase64();
        Assert.Equal(commit, Proofs.Commitment(hostNonce));

        var request = await shown.Task;
        Assert.Equal(Proofs.ShortCode(phone.Fingerprint, phone.PublicKey, nonce, hostNonce), request.Code);
        request.Accept();
        await phone.ExpectAsync("pair.accepted");
        Assert.Empty(_devices.All); // serve anche la conferma sul telefono
        await phone.SendAsync(new { t = "pair.confirm" });
        await phone.ExpectAsync("pair.ok");
        Assert.Single(_devices.All);
    }

    [Fact]
    public async Task Rifiuto_sul_pc_non_abbina()
    {
        _pairing.Open();
        _pairing.Requested += r => r.Reject();
        using var phone = await new Phone().ConnectAsync(_server.Port);
        await phone.SendAsync(new { t = "pair.begin", name = "Pixel", publicKey = phone.PublicKey, sig = phone.Sign(Proofs.PairPayload(phone.Fingerprint, phone.Nonce, [])) });
        await phone.ExpectAsync("pair.commit");
        await phone.SendAsync(new { t = "pair.nonce", nonce = new byte[32] });
        Assert.Equal("rejected", await phone.ExpectFailureAsync());
        Assert.Empty(_devices.All);
    }

    [Fact]
    public async Task Le_pagine_web_non_possono_collegarsi()
    {
        using var phone = new Phone();
        phone.Socket.Options.SetRequestHeader("Origin", "https://esempio.it");
        await Assert.ThrowsAsync<WebSocketException>(() => phone.ConnectAsync(_server.Port));
    }

    [Fact]
    public async Task Troppi_comandi_chiudono_la_connessione()
    {
        var (phone, _) = await PairAsync();
        for (var i = 0; i < 1000 && phone.Socket.State == WebSocketState.Open; i++)
        {
            try { await phone.SendAsync(new { t = "mute.set", id = "a1", muted = true }); }
            catch (WebSocketException) { break; }
        }
        Assert.InRange(_volume.Calls.Count, 1, 700);
    }

    [Fact]
    public async Task La_musica_arriva_con_la_copertina_e_si_comanda()
    {
        var (phone, _) = await PairAsync();
        var player = (await phone.ExpectAsync("media.state")).GetProperty("players")[0];
        Assert.Equal("Canzone", player.GetProperty("title").GetString());
        var art = await phone.ExpectAsync("art");
        Assert.Equal(player.GetProperty("art").GetString(), art.GetProperty("id").GetString());
        Assert.Equal([4, 5, 6], art.GetProperty("jpeg").GetBytesFromBase64());

        await phone.SendAsync(new { t = "media.pause", id = "m1" });
        Assert.False((await phone.ExpectAsync("media.state")).GetProperty("players")[0].GetProperty("playing").GetBoolean());
        Assert.Equal(["m1 Pause"], _media.Calls);
    }

    [Fact]
    public async Task Un_lettore_gia_chiuso_non_scollega_il_telefono()
    {
        var (phone, _) = await PairAsync();
        await phone.ExpectAsync("media.state");
        await phone.SendAsync(new { t = "media.next", id = "sparito" });
        await phone.ExpectAsync("media.state");
        Assert.Empty(_media.Calls);
    }

    [Fact]
    public async Task I_suoni_arrivano_e_si_comandano()
    {
        var (phone, _) = await PairAsync();
        var board = await phone.ExpectAsync("sound.board");
        var sound = board.GetProperty("pages")[0].GetProperty("sounds")[0];
        Assert.Equal("Applauso", sound.GetProperty("name").GetString());
        // Al telefono non servono volumi, uscite e microfono.
        Assert.Equal(["id", "name"], sound.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["t", "pages"], board.EnumerateObject().Select(p => p.Name));
        await phone.ExpectAsync("sound.now");

        await phone.SendAsync(new { t = "sound.play", id = "s1" });
        Assert.Equal("s1", (await phone.ExpectAsync("sound.now")).GetProperty("playing")[0].GetString());
        await phone.SendAsync(new { t = "sound.volume", value = 0.5 });
        Assert.Equal(0.5, (await phone.ExpectAsync("sound.now")).GetProperty("volume").GetDouble());
        await phone.SendAsync(new { t = "sound.stopAll" });
        Assert.Equal(0, (await phone.ExpectAsync("sound.now")).GetProperty("playing").GetArrayLength());
        Assert.Equal(["play s1", "volume 0,50", "stopAll"], _sounds.Calls.Select(c => c.Replace('.', ',')));
    }

    [Theory]
    [InlineData("..\\..\\segreto")]
    [InlineData("C:\\Windows\\Media\\tada.wav")]
    public async Task Un_suono_fuori_elenco_non_parte(string id)
    {
        var (phone, _) = await PairAsync();
        await phone.ExpectAsync("sound.now");
        await phone.SendAsync(new { t = "sound.play", id });
        await phone.SendAsync(new { t = "sound.stop", id = "s1" });
        await phone.ExpectAsync("sound.now");
        Assert.Equal(["stop s1"], _sounds.Calls);
    }

    [Theory]
    [InlineData("sound.microphone")]
    [InlineData("sound.add")]
    public async Task Il_telefono_non_attiva_il_microfono_e_non_aggiunge_file(string type)
    {
        var (phone, _) = await PairAsync();
        await phone.SendAsync(new { t = type, value = true });
        await phone.ExpectAsync("error");
        Assert.Null(await phone.ReceiveAsync());
        Assert.Empty(_sounds.Calls);
    }
}
