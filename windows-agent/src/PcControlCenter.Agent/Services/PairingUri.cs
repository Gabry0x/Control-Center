using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// pcc://pair?host=…&amp;port=…&amp;code=…&amp;fp=…[&amp;remote=…] — encoded in the tray QR code and accepted by the app.
/// <c>remote</c> is the PC's Tailscale address, used by the phone when the home address cannot be reached.
/// </summary>
public static class PairingUri
{
    public static string Build(string host, int port, string code, string? fingerprint, string? remoteHost = null) =>
        $"pcc://pair?host={Uri.EscapeDataString(host)}&port={port}&code={code}" + (fingerprint is null ? "" : $"&fp={fingerprint}")
        + (string.IsNullOrEmpty(remoteHost) ? "" : $"&remote={Uri.EscapeDataString(remoteHost)}");

    public static string LocalAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            // Not Docker's internal networks, which a phone cannot reach.
            .Where(n => !new[] { "docker", "br-", "veth" }.Any(p => n.Name.StartsWith(p, StringComparison.Ordinal)))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && DiscoveryResponder.IsPrivate(a) && !IPAddress.IsLoopback(a))
            ?.ToString() ?? "127.0.0.1";
}
