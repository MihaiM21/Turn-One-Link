using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Turn_One_Link.Services;

/// <summary>The address a phone or a console on the same network reaches this PC at.</summary>
public static class LanAddress
{
    /// <summary>One network adapter, as far as the choice needs it.</summary>
    public readonly record struct Adapter(string Name, bool IsUp, bool IsLan, bool HasGateway, string? IPv4);

    // Adapters made by VPNs and virtual machines look like Ethernet. What they lead to isn't the home network.
    private static readonly string[] VirtualNames =
        ["vpn", "virtual", "vmware", "virtualbox", "hyper-v", "vethernet", "wsl", "docker", "tap-", "tun", "wireguard", "tailscale", "zerotier", "hamachi", "bluetooth"];

    public static string Find()
    {
        try
        {
            return Pick(NetworkInterface.GetAllNetworkInterfaces().Select(n =>
            {
                var ip = n.GetIPProperties();
                return new Adapter(
                    $"{n.Name} {n.Description}",
                    n.OperationalStatus == OperationalStatus.Up,
                    n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211,
                    ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && g.Address.ToString() != "0.0.0.0"),
                    ip.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString());
            })) ?? "localhost";
        }
        catch (NetworkInformationException)
        {
            return "localhost";
        }
    }

    /// <summary>A real adapter that leads somewhere, before one that doesn't, before a virtual one.</summary>
    public static string? Pick(IEnumerable<Adapter> adapters) =>
        adapters
            .Where(a => a.IsUp && a.IPv4 != null && !a.IPv4.StartsWith("127.") && !a.IPv4.StartsWith("169.254."))
            .OrderBy(a => VirtualNames.Any(v => a.Name.Contains(v, StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(a => a.HasGateway)
            .ThenByDescending(a => a.IsLan)
            .FirstOrDefault().IPv4;
}
