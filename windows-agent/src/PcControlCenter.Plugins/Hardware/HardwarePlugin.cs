namespace PcControlCenter.Plugins.Hardware;

public sealed class HardwarePlugin(IHardwareMonitor monitor, IApplicationService apps, IAudioService audio, ISystemInfoProvider system) : BuiltinPlugin
{
    protected override string Id => "com.pcc.hardware";
    protected override string Name => "Hardware monitor";
    protected override string Description => "CPU, GPU and RAM usage and temperatures, plus a combined PC context for the AI assistant.";
    protected override string Icon => "memory";
    protected override string[] RequestedPermissions => new[] { P.HardwareRead, P.ProcessRead };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "hardware.status", Title = "Hardware status", Category = "hardware", ReadOnly = true,
            Description = "CPU/GPU usage and temperature, RAM usage. Sensors that cannot be read are reported with 'unavailable' and a reason — never guessed.",
            RequiredPermissions = new[] { P.HardwareRead }, AiToolName = "get_hardware_status",
        }, async (_, ct) =>
        {
            var snap = await monitor.GetSnapshotAsync(ct);
            return ActionResult.Ok(Summary(snap), ToJson(snap));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "system.info", Title = "System information", Category = "hardware", ReadOnly = true,
            Description = "Computer name, OS, uptime, CPU threads, disks (capacity/free) and network interfaces (IP, current download/upload speed).",
            RequiredPermissions = new[] { P.HardwareRead }, AiToolName = "get_system_info",
        }, _ => { var i = system.GetInfo(); return ActionResult.Ok($"{i.MachineName} — up {(int)i.Uptime.TotalHours} h {i.Uptime.Minutes} min", ToJson(i)); });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "pc.get_context", Title = "PC context", Category = "hardware", ReadOnly = true,
            Description = "Snapshot of the PC for analysis: hardware sensors, top processes by CPU and RAM, audio state.",
            RequiredPermissions = new[] { P.HardwareRead, P.ProcessRead }, AiToolName = "get_pc_context",
        }, async (_, ct) =>
        {
            var snap = await monitor.GetSnapshotAsync(ct);
            var procs = apps.GetProcesses();
            JsonNode Proc(ProcessSnapshot p) => new JsonObject { ["name"] = p.Name, ["memoryMB"] = Math.Round(p.WorkingSetBytes / 1048576.0), ["cpuPercent"] = Math.Round(p.CpuPercent, 1) };
            var data = new JsonObject
            {
                ["hardware"] = ToJson(snap),
                ["topByMemory"] = new JsonArray(procs.OrderByDescending(p => p.WorkingSetBytes).Take(8).Select(Proc).ToArray()),
                ["topByCpu"] = new JsonArray(procs.OrderByDescending(p => p.CpuPercent).Take(8).Select(Proc).ToArray()),
                ["processCount"] = procs.Count,
                ["system"] = ToJson(system.GetInfo()),
                ["audio"] = audio.IsSupported ? new JsonObject { ["volume"] = audio.GetMasterVolume(), ["mute"] = audio.GetMute() } : new JsonObject { ["unavailable"] = "audio not supported" },
            };
            return ActionResult.Ok(Summary(snap), data);
        });
    }

    public static JsonObject ToJson(HardwareSnapshot s)
    {
        // Non-finite values (NaN/∞ from a misbehaving sensor) would make the JSON serializer throw and break the stream.
        JsonNode R(SensorReading r) => r.Value is double v && double.IsFinite(v)
            ? new JsonObject { ["value"] = Math.Round(v, 1), ["unit"] = r.Unit, ["source"] = r.Source }
            : new JsonObject { ["value"] = null, ["unit"] = r.Unit, ["unavailable"] = r.Unavailable ?? "not supported" };
        return new JsonObject
        {
            ["timestamp"] = s.Timestamp.ToString("O"),
            ["cpu"] = new JsonObject { ["name"] = s.CpuName, ["usage"] = R(s.CpuUsage), ["temperature"] = R(s.CpuTemperature) },
            ["gpu"] = new JsonObject { ["name"] = s.GpuName, ["usage"] = R(s.GpuUsage), ["temperature"] = R(s.GpuTemperature), ["memoryUsed"] = R(s.GpuMemoryUsed) },
            ["ram"] = new JsonObject { ["used"] = R(s.RamUsed), ["total"] = R(s.RamTotal), ["usage"] = R(s.RamUsage) },
        };
    }

    public static JsonObject ToJson(SystemInfo i) => new()
    {
        ["machineName"] = i.MachineName,
        ["os"] = i.OsDescription,
        ["uptimeSeconds"] = (long)i.Uptime.TotalSeconds,
        ["logicalProcessors"] = i.LogicalProcessors,
        ["disks"] = new JsonArray(i.Disks.Select(d => (JsonNode)new JsonObject
        {
            ["name"] = d.Name, ["label"] = d.Label, ["totalGB"] = Finite(d.TotalGb), ["freeGB"] = Finite(d.FreeGb),
            ["usedPercent"] = d.TotalGb > 0 ? Finite(Math.Round(100 * (1 - d.FreeGb / d.TotalGb), 1)) : null, ["ready"] = d.IsReady,
        }).ToArray()),
        ["network"] = new JsonArray(i.Networks.Select(n => (JsonNode)new JsonObject
        {
            ["name"] = n.Name, ["type"] = n.Type, ["addresses"] = new JsonArray(n.Addresses.Select(a => (JsonNode)a!).ToArray()),
            ["downloadKBps"] = Finite(n.DownloadKBps), ["uploadKBps"] = Finite(n.UploadKBps),
        }).ToArray()),
    };

    private static double? Finite(double? v) => v is double d && double.IsFinite(d) ? d : null;

    private static string Summary(HardwareSnapshot s)
    {
        static string F(SensorReading r) => r.Value is double v ? $"{v:0.#}{r.Unit}" : "n/a";
        return $"CPU {F(s.CpuUsage)} ({F(s.CpuTemperature)}), GPU {F(s.GpuUsage)} ({F(s.GpuTemperature)}), RAM {F(s.RamUsage)}";
    }
}
