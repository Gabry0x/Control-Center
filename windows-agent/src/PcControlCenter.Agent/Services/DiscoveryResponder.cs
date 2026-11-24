using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// LAN discovery: answers UDP datagrams "PCC_DISCOVER_V1" on port 5288 (only from private addresses) with
/// the agent name, id, HTTPS port and certificate fingerprint. It reveals nothing that grants access.
/// </summary>
public sealed class DiscoveryResponder(AgentOptions options, AgentRuntime runtime, ILogger<DiscoveryResponder> log) : BackgroundService
{
    public const int Port = 5288;
    public const string Probe = "PCC_DISCOVER_V1";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        UdpClient udp;
        try { udp = new UdpClient(new IPEndPoint(IPAddress.Any, Port)); }
        catch (SocketException ex) { log.LogWarning("LAN discovery disabled: {Message}", ex.Message); return; }
        using (udp)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                UdpReceiveResult r;
                try { r = await udp.ReceiveAsync(stoppingToken); } catch (OperationCanceledException) { break; } catch (SocketException) { continue; }
                if (!IsPrivate(r.RemoteEndPoint.Address) || Encoding.UTF8.GetString(r.Buffer).Trim() != Probe) continue;
                var info = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    protocol = "pcc-discovery/1", name = options.AgentName, agentId = runtime.AgentId, port = options.Port, https = options.UseHttps,
                    certificateSha256 = runtime.CertificateFingerprint,
                });
                try { await udp.SendAsync(info, r.RemoteEndPoint, stoppingToken); } catch (SocketException) { }
            }
        }
    }

    public static bool IsPrivate(IPAddress a)
    {
        if (IPAddress.IsLoopback(a)) return true;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (a.AddressFamily == AddressFamily.InterNetworkV6) return a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal;
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }
}
