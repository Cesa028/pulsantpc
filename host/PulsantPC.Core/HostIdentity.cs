using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PulsantPC.Core;

public sealed record HostIdentity(string HostId, X509Certificate2 Certificate)
{
    public byte[] Fingerprint { get; } = SHA256.HashData(Certificate.RawData);

    public static byte[] CreatePfx()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=PulsantPC", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
        return certificate.Export(X509ContentType.Pfx);
    }

    public static HostIdentity FromPfx(string hostId, byte[] pfx) =>
        new(hostId, X509CertificateLoader.LoadPkcs12(pfx, null));
}
