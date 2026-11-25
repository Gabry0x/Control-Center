using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// One brand's local protocol. Drivers open a connection per command and keep nothing running in the background
/// (only small per-device sessions), so an idle agent costs no extra RAM or CPU.
/// </summary>
public interface ISmartDriver
{
    string Provider { get; }
    Task<DeviceState> GetStateAsync(SmartDevice device, CancellationToken ct);
    Task SetPowerAsync(SmartDevice device, bool on, CancellationToken ct);
    Task SetBrightnessAsync(SmartDevice device, int percent, CancellationToken ct);
    Task SetColorAsync(SmartDevice device, Rgb color, CancellationToken ct);
    Task SetColorTempAsync(SmartDevice device, int kelvin, CancellationToken ct);
    Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct);
}

/// <summary>IR/RF blasters (Broadlink).</summary>
public interface IRemoteDriver
{
    Task SendAsync(SmartDevice device, byte[] code, CancellationToken ct);
    /// <summary>Waits for the user to press a remote button aimed at the device; returns the code.</summary>
    Task<byte[]> LearnAsync(SmartDevice device, string signal, CancellationToken ct);
}

/// <summary>Raised for problems the user can fix (wrong key, unreachable device); the message is shown as is.</summary>
public class SmartHomeException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

internal static class Net
{
    public static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(5);

    public static async Task<TcpClient> ConnectAsync(string host, int port, CancellationToken ct)
    {
        var client = new TcpClient { NoDelay = true };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(CommandTimeout);
        try
        {
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            return client;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            client.Dispose();
            throw new SmartHomeException($"{host}:{port} non risponde (spento o indirizzo cambiato?)", ex);
        }
    }

    /// <summary>Reads exactly <paramref name="count"/> bytes or throws on timeout/close.</summary>
    public static async Task<byte[]> ReadExactAsync(Stream s, int count, CancellationToken ct, TimeSpan? timeout = null)
    {
        var buffer = new byte[count];
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? CommandTimeout);
        var read = 0;
        while (read < count)
        {
            var n = await s.ReadAsync(buffer.AsMemory(read), cts.Token).ConfigureAwait(false);
            if (n == 0) throw new SmartHomeException("Il dispositivo ha chiuso la connessione");
            read += n;
        }
        return buffer;
    }

    /// <summary>IPv4 addresses of this PC's active LAN interfaces with their broadcast addresses.</summary>
    public static IReadOnlyList<(IPAddress Local, IPAddress Broadcast)> LanInterfaces()
    {
        var result = new List<(IPAddress, IPAddress)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask is null) continue;
                    var ip = ua.Address.GetAddressBytes();
                    var mask = ua.IPv4Mask.GetAddressBytes();
                    var bc = new byte[4];
                    for (var i = 0; i < 4; i++) bc[i] = (byte)(ip[i] | ~mask[i]);
                    result.Add((ua.Address, new IPAddress(bc)));
                }
            }
        }
        catch (NetworkInformationException) { }
        return result;
    }

    /// <summary>
    /// Sends <paramref name="packet"/> as a broadcast on every LAN interface and collects the replies for
    /// <paramref name="window"/>. <paramref name="build"/> may tailor the packet to the local address/port.
    /// </summary>
    public static async Task<List<(IPEndPoint From, byte[] Data)>> BroadcastAsync(int port, Func<IPEndPoint, byte[]> build, TimeSpan window, CancellationToken ct)
    {
        var replies = new List<(IPEndPoint, byte[])>();
        var interfaces = LanInterfaces();
        if (interfaces.Count == 0) interfaces = new[] { (IPAddress.Any, IPAddress.Broadcast) };
        var tasks = interfaces.Select(async nic =>
        {
            using var udp = new UdpClient(new IPEndPoint(nic.Local, 0)) { EnableBroadcast = true };
            var local = (IPEndPoint)udp.Client.LocalEndPoint!;
            var packet = build(local);
            await udp.SendAsync(packet, new IPEndPoint(nic.Broadcast, port), ct).ConfigureAwait(false);
            if (!nic.Broadcast.Equals(IPAddress.Broadcast))
                await udp.SendAsync(packet, new IPEndPoint(IPAddress.Broadcast, port), ct).ConfigureAwait(false);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(window);
            try
            {
                while (true)
                {
                    var r = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                    lock (replies) replies.Add((r.RemoteEndPoint, r.Buffer));
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (SocketException) { }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return replies;
    }
}
