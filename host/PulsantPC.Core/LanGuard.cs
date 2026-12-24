using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PulsantPC.Core;

public sealed record LanAddress(IPAddress Address, int PrefixLength, string InterfaceName);

/// <summary>Decide quali indirizzi appartengono alla rete locale. VPN e indirizzi pubblici sono esclusi.</summary>
public static class LanGuard
{
    public static IReadOnlyList<LanAddress> LocalAddresses()
    {
        var found = new List<(LanAddress Address, bool Gateway)>();
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus != OperationalStatus.Up || !IsPhysicalKind(network)) continue;
            var properties = network.GetIPProperties();
            var gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            foreach (var unicast in properties.UnicastAddresses)
                if (IsPrivate(unicast.Address))
                    found.Add((new LanAddress(unicast.Address, unicast.PrefixLength, network.Name), gateway));
        }
        // Prima le reti con un router: sono quelle dove si trova il telefono.
        return [.. found.OrderByDescending(f => f.Gateway).Select(f => f.Address)];
    }

    public static bool IsAllowed(IPAddress remote, IReadOnlyList<LanAddress> local)
    {
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        if (IPAddress.IsLoopback(remote)) return true;
        return IsPrivate(remote) && local.Any(l => SameSubnet(remote, l.Address, l.PrefixLength));
    }

    public static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static bool SameSubnet(IPAddress a, IPAddress b, int prefix)
    {
        if (prefix is < 8 or > 32) return false;
        var mask = uint.MaxValue << (32 - prefix);
        return (ToNumber(a) & mask) == (ToNumber(b) & mask);
    }

    private static uint ToNumber(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }

    private static bool IsPhysicalKind(NetworkInterface network) =>
        network.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet &&
        !new[] { "Tailscale", "WireGuard", "ZeroTier", "TAP-", "VPN", "Hyper-V", "VirtualBox", "VMware" }
            .Any(word => network.Description.Contains(word, StringComparison.OrdinalIgnoreCase));
}
