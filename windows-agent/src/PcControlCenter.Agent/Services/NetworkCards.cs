using System.Net.NetworkInformation;

namespace PcControlCenter.Agent.Services;

/// <summary>A network card of this PC, as far as Wake-on-LAN cares.</summary>
public sealed record NetworkCard(string Name, string Description, NetworkInterfaceType Type, bool HasGateway, string Mac);

/// <summary>
/// The wired card the server must wake: a server linked to the PC by its Tailscale address cannot read it from the home
/// network, so the PC says it itself.
/// </summary>
public static class NetworkCards
{
    private static readonly string[] Virtual = { "virtual", "vethernet", "hyper-v", "vmware", "tailscale", "bluetooth", "tap-", "vpn", "wireguard", "docker" };

    /// <summary>MAC addresses of the real wired cards, the one on the home network (with a gateway) first.</summary>
    public static IReadOnlyList<string> WakeAddresses(IEnumerable<NetworkCard> cards) => cards
        .Where(c => c.Type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet)
        .Where(c => c.Mac.Length == 17 && !Virtual.Any(v => (c.Name + " " + c.Description).Contains(v, StringComparison.OrdinalIgnoreCase)))
        .OrderByDescending(c => c.HasGateway)
        .Select(c => c.Mac).Distinct().ToList();

    public static IReadOnlyList<NetworkCard> OfThisPc() => NetworkInterface.GetAllNetworkInterfaces()
        .Select(n => new NetworkCard(n.Name, n.Description, n.NetworkInterfaceType,
            // A card with the cable out keeps its place in the list, after the ones in use.
            n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0,
            string.Join(':', n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")))))
        .ToList();
}
