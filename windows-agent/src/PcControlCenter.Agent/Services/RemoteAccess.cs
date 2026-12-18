using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// "Accesso da fuori casa": the phone reaches the PC through Tailscale (a free private WireGuard network between the
/// user's own devices), so nothing is exposed to the Internet and no router port is opened. When on, the agent also
/// accepts requests from Tailscale addresses (100.64.0.0/10 and fd7a:115c:a1e0::/48); every other public address is
/// still refused, and pairing, token and the pinned certificate stay exactly as on the home network.
/// Off by default. Nothing runs in the background: the address is read from the network interfaces when asked.
/// </summary>
public sealed class RemoteAccess
{
    private readonly string _path;
    private readonly Func<IEnumerable<(string Name, string Description, IPAddress Address)>> _addresses;
    private volatile bool _enabled;

    public RemoteAccess(string dataDirectory, Func<IEnumerable<(string Name, string Description, IPAddress Address)>>? addresses = null)
    {
        _path = Path.Combine(dataDirectory, "remote-access.json");
        _addresses = addresses ?? SystemAddresses;
        try
        {
            if (File.Exists(_path))
                _enabled = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path), JsonOpts)?.Enabled ?? false;
        }
        catch (Exception e) when (e is IOException or JsonException) { _enabled = false; }
    }

    public bool Enabled => _enabled;

    /// <summary>Raised after <see cref="SetEnabled"/> changes the setting (tray menu and app stay in sync).</summary>
    public event Action<bool>? Changed;

    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(new Saved(enabled), JsonOpts));
        Changed?.Invoke(enabled);
    }

    /// <summary>True when a request from <paramref name="remote"/> may reach the API.</summary>
    public bool Allows(IPAddress remote) => DiscoveryResponder.IsPrivate(remote) || (_enabled && IsTailscale(remote));

    /// <summary>The PC's own Tailscale IPv4 address (100.x.y.z), or null when Tailscale is not installed or not connected.</summary>
    public string? TailscaleAddress()
    {
        var candidates = _addresses().Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && IsTailscale(a.Address)).ToList();
        // Prefer the Tailscale adapter itself: another VPN or a carrier-grade NAT could also hand out 100.64/10 addresses.
        var best = candidates.FirstOrDefault(a => a.Name.Contains("Tailscale", StringComparison.OrdinalIgnoreCase)
                                                  || a.Description.Contains("Tailscale", StringComparison.OrdinalIgnoreCase));
        return (best.Address ?? candidates.FirstOrDefault().Address)?.ToString();
    }

    /// <summary>What the app shows and saves: the switch and the address to use when away from home.</summary>
    public object Status()
    {
        var address = TailscaleAddress();
        return new { enabled = _enabled, tailscaleAddress = address, tailscaleConnected = address is not null };
    }

    /// <summary>Tailscale's ranges: CGNAT 100.64.0.0/10 for IPv4, fd7a:115c:a1e0::/48 for IPv6.</summary>
    public static bool IsTailscale(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        var b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetwork) return b[0] == 100 && (b[1] & 0xC0) == 64;
        return a.AddressFamily == AddressFamily.InterNetworkV6 && b[0] == 0xFD && b[1] == 0x7A && b[2] == 0x11 && b[3] == 0x5C && b[4] == 0xA1 && b[5] == 0xE0;
    }

    private static IEnumerable<(string, string, IPAddress)> SystemAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(u => (n.Name, n.Description, u.Address)));

    private sealed record Saved(bool Enabled);
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}
