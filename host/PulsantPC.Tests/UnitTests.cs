using System.Net;
using PulsantPC.Core;

namespace PulsantPC.Tests;

public sealed class UnitTests
{
    private static readonly LanAddress[] Home = [new(IPAddress.Parse("192.168.1.10"), 24, "Wi-Fi")];

    [Theory]
    [InlineData("192.168.1.77", true)]
    [InlineData("::ffff:192.168.1.77", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.2.77", false)]
    [InlineData("100.101.102.103", false)] // Tailscale
    [InlineData("8.8.8.8", false)]
    [InlineData("fe80::1", false)]
    public void Solo_rete_locale(string address, bool allowed) =>
        Assert.Equal(allowed, LanGuard.IsAllowed(IPAddress.Parse(address), Home));

    [Fact]
    public void Il_codice_scade_dopo_due_minuti()
    {
        var clock = new Clock();
        var pairing = new PairingManager(clock);
        pairing.Open();
        var token = pairing.Current!.Value.Token;
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.False(pairing.TryUseToken(token));
    }

    [Fact]
    public void Cinque_tentativi_sbagliati_cambiano_il_codice()
    {
        var pairing = new PairingManager();
        pairing.Open();
        var token = pairing.Current!.Value.Token;
        for (var i = 0; i < 5; i++) Assert.False(pairing.TryUseToken(new byte[16]));
        Assert.False(pairing.TryUseToken(token));
    }

    /// <summary>Lo stesso valore è verificato nei test dell'app Android.</summary>
    [Fact]
    public void Vettore_di_prova_condiviso_con_android()
    {
        byte[] Fill(byte value, int length) => [.. Enumerable.Repeat(value, length)];
        Assert.Equal(SharedCode, Proofs.ShortCode(Fill(1, 32), Fill(2, 91), Fill(3, 32), Fill(4, 32)));
    }

    private const string SharedCode = "914541";

    [Fact]
    public void Elenco_rovinato_non_blocca_l_avvio()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "{rotto");
        Assert.Empty(new DeviceStore(path).All);
        File.Delete(path + ".rovinato");
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
