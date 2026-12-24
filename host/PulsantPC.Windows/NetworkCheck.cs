using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using PulsantPC.Core;

namespace PulsantPC.Windows;

public enum NetworkProblem { None, PublicNetwork, FirewallClosed }

/// <summary>Capisce se il firewall di Windows impedisce al telefono di collegarsi.</summary>
public static class NetworkCheck
{
    private const string RuleName = "PulsantPC";
    private const int DomainProfile = 1, PrivateProfile = 2, PublicProfile = 4, Inbound = 1, Block = 0, Allow = 1, Tcp = 6, AnyProtocol = 256;

    public static NetworkProblem Run()
    {
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type) return NetworkProblem.None;
            dynamic policy = Activator.CreateInstance(type)!;
            // Conta solo la rete da cui arriva il telefono: le VPN sono spesso "pubbliche" ma non c'entrano.
            var profile = LanProfile() ?? PrivateProfile;
            if (!(bool)policy.FirewallEnabled[profile] || IsAllowed(policy, profile)) return NetworkProblem.None;
            return profile == PublicProfile ? NetworkProblem.PublicNetwork : NetworkProblem.FirewallClosed;
        }
        catch (Exception error) when (error is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException)
        {
            return NetworkProblem.None;
        }
    }

    /// <summary>Profilo del firewall per la rete locale; se ce n'è più d'una basta che una non sia pubblica.</summary>
    private static int? LanProfile()
    {
        var lan = LanGuard.LocalAddresses().Select(a => a.InterfaceName).ToHashSet();
        var adapters = NetworkInterface.GetAllNetworkInterfaces().Where(n => lan.Contains(n.Name)).Select(n => Guid.Parse(n.Id)).ToHashSet();
        dynamic manager = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!)!;
        var found = new List<int>();
        foreach (var item in manager.GetNetworkConnections())
        {
            var connection = (INetworkConnection)item;
            if (!adapters.Contains(connection.GetAdapterId())) continue;
            dynamic network = connection.GetNetwork();
            found.Add((int)network.GetCategory() switch { 0 => PublicProfile, 2 => DomainProfile, _ => PrivateProfile });
        }
        return found.Count == 0 ? null : found.Min();
    }

    /// <summary>Vale anche la regola creata da Windows quando si preme "Consenti" nella sua finestra.</summary>
    private static bool IsAllowed(dynamic policy, int profile)
    {
        var allowed = false;
        foreach (var rule in policy.Rules)
        {
            if (!string.Equals((string?)rule.ApplicationName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) continue;
            if (!(bool)rule.Enabled || (int)rule.Direction != Inbound || ((int)rule.Profiles & profile) == 0 || (int)rule.Protocol is not (Tcp or AnyProtocol)) continue;
            if ((int)rule.Action == Block) return false; // il blocco ha la precedenza
            allowed |= (int)rule.Action == Allow;
        }
        return allowed;
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkConnection
    {
        [return: MarshalAs(UnmanagedType.IDispatch)] object GetNetwork();
        bool IsConnectedToInternet { get; }
        bool IsConnected { get; }
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    /// <summary>
    /// Aggiunge una regola valida solo per questo programma, sulle reti private e dalla rete locale.
    /// Windows chiede la conferma dell'amministratore. Restituisce falso se l'utente annulla.
    /// </summary>
    public static async Task<bool> OpenFirewallAsync()
    {
        var program = Environment.ProcessPath!;
        // Le vecchie regole dello stesso programma (anche di blocco) avrebbero la precedenza.
        var commands = $"/c netsh advfirewall firewall delete rule name=all dir=in program=\"{program}\" & " +
                       $"netsh advfirewall firewall delete rule name=\"{RuleName}\" & " +
                       $"netsh advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow program=\"{program}\" " +
                       "protocol=TCP profile=private remoteip=localsubnet";
        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", commands)
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
            })!;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    public static void OpenNetworkSettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:network-status") { UseShellExecute = true });
}
