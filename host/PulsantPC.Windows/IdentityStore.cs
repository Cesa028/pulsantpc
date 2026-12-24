using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using PulsantPC.Core;

namespace PulsantPC.Windows;

/// <summary>Identità del PC. La chiave privata è cifrata da Windows per l'utente corrente (DPAPI).</summary>
public static class IdentityStore
{
    private sealed record Saved(string HostId, byte[] ProtectedPfx);

    public static HostIdentity LoadOrCreate(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllBytes(path))!;
                return HostIdentity.FromPfx(saved.HostId, ProtectedData.Unprotect(saved.ProtectedPfx, null, DataProtectionScope.CurrentUser));
            }
            catch (Exception error) when (error is CryptographicException or JsonException)
            {
                // Illeggibile (per esempio copiata da un altro PC): se ne crea una nuova e i telefoni vanno riabbinati.
                File.Move(path, path + ".rovinato", overwrite: true);
            }
        }
        var pfx = HostIdentity.CreatePfx();
        var hostId = Guid.NewGuid().ToString("N");
        AtomicFile.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(
            new Saved(hostId, ProtectedData.Protect(pfx, null, DataProtectionScope.CurrentUser))));
        return HostIdentity.FromPfx(hostId, pfx);
    }
}
