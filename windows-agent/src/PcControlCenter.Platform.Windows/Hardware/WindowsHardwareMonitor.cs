using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.Versioning;
using Microsoft.Win32;
using PcControlCenter.Core.Platform;
using PcControlCenter.Platform.Windows.Native;

namespace PcControlCenter.Platform.Windows.Hardware;

/// <summary>
/// Sensor sources, in order of preference:
///  1. LibreHardwareMonitor / OpenHardwareMonitor WMI provider (if the user runs it) — CPU/GPU temps and loads for any vendor.
///  2. nvidia-smi for NVIDIA GPUs.
///  3. ACPI thermal zone (needs admin, often not the real CPU temperature → flagged as approximate).
/// CPU usage and RAM always come from Win32 APIs. Anything else is reported as unavailable with the reason.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHardwareMonitor : IHardwareMonitor
{
    private (ulong Idle, ulong Total)? _lastCpu;
    private readonly Lazy<string?> _cpuName = new(() =>
        Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null)?.ToString()?.Trim());

    public async Task<HardwareSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        var cpuUsage = await CpuUsageAsync(ct);
        var (ramUsed, ramTotal, ramUsage) = Memory();
        var lhm = ReadHardwareMonitorWmi();
        var nvidia = await NvidiaSmiAsync(ct);

        var cpuTemp = lhm.CpuTemp is double ct1 ? new SensorReading(ct1, "°C", Source: lhm.Source)
            : AcpiTemperature() is double acpi ? new SensorReading(acpi, "°C", Source: "ACPI thermal zone (approximate)")
            : SensorReading.Missing("°C", "Windows exposes no CPU temperature API. Run LibreHardwareMonitor to enable this sensor.");

        SensorReading gpuUsage, gpuTemp, gpuMem;
        string? gpuName = nvidia?.Name ?? lhm.GpuName ?? VideoControllerName();
        if (nvidia is not null)
        {
            gpuUsage = new(nvidia.Usage, "%", Source: "nvidia-smi");
            gpuTemp = new(nvidia.Temp, "°C", Source: "nvidia-smi");
            gpuMem = new(nvidia.MemMb, "MB", Source: "nvidia-smi");
        }
        else
        {
            const string reason = "No GPU sensor source (nvidia-smi not found, LibreHardwareMonitor not running)";
            gpuUsage = lhm.GpuLoad is double gl ? new(gl, "%", Source: lhm.Source) : SensorReading.Missing("%", reason);
            gpuTemp = lhm.GpuTemp is double gt ? new(gt, "°C", Source: lhm.Source) : SensorReading.Missing("°C", reason);
            gpuMem = SensorReading.Missing("MB", reason);
        }

        return new HardwareSnapshot(DateTimeOffset.UtcNow, cpuUsage, cpuTemp, gpuUsage, gpuTemp, gpuMem, ramUsed, ramTotal, ramUsage, _cpuName.Value, gpuName);
    }

    private async Task<SensorReading> CpuUsageAsync(CancellationToken ct)
    {
        static (ulong Idle, ulong Total) Read()
        {
            NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user);
            return (idle.Value, kernel.Value + user.Value); // kernel time includes idle
        }
        var a = _lastCpu ?? Read();
        if (_lastCpu is null) await Task.Delay(300, ct);
        var b = Read();
        _lastCpu = b;
        var total = b.Total - a.Total;
        if (total == 0) return new SensorReading(0, "%", Source: "GetSystemTimes");
        return new SensorReading(Math.Clamp(100.0 * (total - (b.Idle - a.Idle)) / total, 0, 100), "%", Source: "GetSystemTimes");
    }

    private static (SensorReading Used, SensorReading Total, SensorReading Usage) Memory()
    {
        var m = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        if (!NativeMethods.GlobalMemoryStatusEx(ref m))
            return (SensorReading.Missing("GB", "GlobalMemoryStatusEx failed"), SensorReading.Missing("GB", "GlobalMemoryStatusEx failed"), SensorReading.Missing("%", "GlobalMemoryStatusEx failed"));
        const double gb = 1024d * 1024 * 1024;
        return (new((m.ullTotalPhys - m.ullAvailPhys) / gb, "GB", Source: "Win32"), new(m.ullTotalPhys / gb, "GB", Source: "Win32"), new(m.dwMemoryLoad, "%", Source: "Win32"));
    }

    private sealed record HwmValues(double? CpuTemp, double? GpuTemp, double? GpuLoad, string? GpuName, string? Source);

    private static HwmValues ReadHardwareMonitorWmi()
    {
        foreach (var ns in new[] { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(ns, "SELECT Name, SensorType, Value, Parent FROM Sensor");
                double? cpuTemp = null, gpuTemp = null, gpuLoad = null;
                foreach (ManagementObject o in searcher.Get())
                {
                    var name = o["Name"]?.ToString() ?? "";
                    var type = o["SensorType"]?.ToString();
                    var parent = o["Parent"]?.ToString() ?? "";
                    var value = Convert.ToDouble(o["Value"], CultureInfo.InvariantCulture);
                    if (type == "Temperature" && parent.Contains("cpu", StringComparison.OrdinalIgnoreCase) && (name.Contains("Package") || name.Contains("Tctl") || cpuTemp is null)) cpuTemp = value;
                    if (type == "Temperature" && parent.Contains("gpu", StringComparison.OrdinalIgnoreCase) && (name.Contains("Core") || gpuTemp is null)) gpuTemp = value;
                    if (type == "Load" && parent.Contains("gpu", StringComparison.OrdinalIgnoreCase) && name.Contains("Core")) gpuLoad = value;
                }
                if (cpuTemp is not null || gpuTemp is not null) return new HwmValues(cpuTemp, gpuTemp, gpuLoad, null, ns.Split('\\')[1]);
            }
            catch (ManagementException) { }
            catch (System.Runtime.InteropServices.COMException) { }
        }
        return new HwmValues(null, null, null, null, null);
    }

    private static double? AcpiTemperature()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            foreach (ManagementObject o in searcher.Get())
            {
                var kelvinTenths = Convert.ToDouble(o["CurrentTemperature"], CultureInfo.InvariantCulture);
                var c = kelvinTenths / 10 - 273.15;
                if (c is > 0 and < 125) return c;
            }
        }
        catch (ManagementException) { }   // usually access denied without admin rights
        catch (System.Runtime.InteropServices.COMException) { }
        return null;
    }

    private static string? VideoControllerName()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            return searcher.Get().Cast<ManagementObject>().Select(o => o["Name"]?.ToString()).FirstOrDefault(n => n is not null);
        }
        catch (ManagementException) { return null; }
    }

    private sealed record NvidiaReading(string Name, double Usage, double Temp, double MemMb);

    private static async Task<NvidiaReading?> NvidiaSmiAsync(CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo { FileName = "nvidia-smi", UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var a in new[] { "--query-gpu=name,utilization.gpu,temperature.gpu,memory.used", "--format=csv,noheader,nounits" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return null;
            var line = (await p.StandardOutput.ReadLineAsync(ct))?.Split(',').Select(s => s.Trim()).ToArray();
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0 || line is not { Length: 4 }) return null;
            return new NvidiaReading(line[0], Parse(line[1]), Parse(line[2]), Parse(line[3]));
        }
        catch (System.ComponentModel.Win32Exception) { return null; } // not installed
    }

    private static double Parse(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
