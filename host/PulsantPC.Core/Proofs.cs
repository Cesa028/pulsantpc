using System.Security.Cryptography;
using System.Text;

namespace PulsantPC.Core;

/// <summary>Prove crittografiche condivise con l'app Android (vedi docs/protocollo.md).</summary>
public static class Proofs
{
    public const int NonceSize = 32;

    public static byte[] AuthPayload(string hostId, byte[] fingerprint, byte[] nonce) =>
        Join("PulsantPC-auth-v1", Encoding.UTF8.GetBytes(hostId), fingerprint, nonce);

    public static byte[] PairPayload(byte[] fingerprint, byte[] nonce, byte[] token) =>
        Join("PulsantPC-pair-v1", fingerprint, nonce, token);

    public static byte[] Commitment(byte[] hostNonce) =>
        SHA256.HashData(Join("PulsantPC-commit-v1", hostNonce));

    /// <summary>Codice di 6 cifre mostrato su entrambi gli schermi. Dipende dal certificato visto da ciascun lato.</summary>
    public static string ShortCode(byte[] fingerprint, byte[] publicKey, byte[] clientNonce, byte[] hostNonce)
    {
        var hash = SHA256.HashData(Join("PulsantPC-code-v1", fingerprint, publicKey, clientNonce, hostNonce));
        var number = ((ulong)hash[0] << 40) | ((ulong)hash[1] << 32) | ((ulong)hash[2] << 24)
                     | ((ulong)hash[3] << 16) | ((ulong)hash[4] << 8) | hash[5];
        return (number % 1_000_000).ToString("D6");
    }

    public static bool Verify(byte[] publicKey, byte[] payload, byte[] signature)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKey, out var read);
            return read == publicKey.Length && key.KeySize == 256 &&
                   key.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    // Ogni parte è preceduta dalla lunghezza, così campi diversi non possono confondersi.
    private static byte[] Join(string label, params byte[][] parts)
    {
        using var stream = new MemoryStream();
        foreach (var part in parts.Prepend(Encoding.ASCII.GetBytes(label)))
        {
            stream.WriteByte((byte)(part.Length >> 8));
            stream.WriteByte((byte)part.Length);
            stream.Write(part);
        }
        return stream.ToArray();
    }
}

public static class Base64Url
{
    public static string Encode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
