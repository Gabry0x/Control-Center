using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Platform.Windows.Info;

/// <summary>Uses only documented, cross-platform .NET APIs. Network rates are computed from two samples.</summary>
public sealed class SystemInfoProvider : ISystemInfoProvider
{
    private readonly object _lock = new();
    private Dictionary<string, (long Rx, long Tx, long At)> _last = new();

    public Core.Platform.SystemInfo GetInfo()
    {
        var disks = DriveInfo.GetDrives()
            .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable)
            .Select(d =>
            {
                try { return new DiskInfo(d.Name, d.IsReady ? d.VolumeLabel : "", d.IsReady ? d.DriveFormat : "", Gb(d.TotalSize), Gb(d.AvailableFreeSpace), d.IsReady); }
                catch (IOException) { return new DiskInfo(d.Name, "", "", 0, 0, false); }
                catch (UnauthorizedAccessException) { return new DiskInfo(d.Name, "", "", 0, 0, false); }
            })
            .Where(d => !d.Name.StartsWith("/snap", StringComparison.Ordinal) && !d.Name.StartsWith("/proc", StringComparison.Ordinal))
            .ToList();

        var now = Stopwatch.GetTimestamp();
        var nets = new List<NetworkInfo>();
        lock (_lock)
        {
            var next = new Dictionary<string, (long, long, long)>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceStatistics stats;
                try { stats = nic.GetIPStatistics(); } catch (NetworkInformationException) { continue; } catch (PlatformNotSupportedException) { continue; }
                double down = 0, up = 0;
                if (_last.TryGetValue(nic.Id, out var prev))
                {
                    var seconds = (now - prev.At) / (double)Stopwatch.Frequency;
                    if (seconds > 0.2)
                    {
                        down = Math.Max(0, (stats.BytesReceived - prev.Rx) / 1024.0 / seconds);
                        up = Math.Max(0, (stats.BytesSent - prev.Tx) / 1024.0 / seconds);
                    }
                }
                next[nic.Id] = (stats.BytesReceived, stats.BytesSent, now);
                var addresses = nic.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork || (a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal))
                    .Select(a => a.Address.ToString()).ToList();
                nets.Add(new NetworkInfo(nic.Name, nic.Description, nic.NetworkInterfaceType.ToString(), addresses, Math.Round(down, 1), Math.Round(up, 1), stats.BytesReceived, stats.BytesSent));
            }
            _last = next;
        }

        return new Core.Platform.SystemInfo(Environment.MachineName, RuntimeInformation.OSDescription, Environment.OSVersion.VersionString,
            TimeSpan.FromMilliseconds(Environment.TickCount64), Environment.ProcessorCount, disks, nets);
    }

    private static double Gb(long bytes) => Math.Round(bytes / 1024d / 1024 / 1024, 1);
}
