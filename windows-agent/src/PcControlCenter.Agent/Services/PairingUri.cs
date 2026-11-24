using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PcControlCenter.Agent.Services;

/// <summary>pcc://pair?host=…&amp;port=…&amp;code=…&amp;fp=… — encoded in the tray QR code and accepted by the app.</summary>
public static class PairingUri
{
    public static string Build(string host, int port, string code, string? fingerprint) =>
        $"pcc://pair?host={Uri.EscapeDataString(host)}&port={port}&code={code}" + (fingerprint is null ? "" : $"&fp={fingerprint}");

    public static string LocalAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && DiscoveryResponder.IsPrivate(a) && !IPAddress.IsLoopback(a))
            ?.ToString() ?? "127.0.0.1";
}
