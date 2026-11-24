namespace PcControlCenter.Plugins.Hardware;

public sealed class HardwarePlugin(IHardwareMonitor monitor, IApplicationService apps, IAudioService audio) : BuiltinPlugin
{
    protected override string Id => "com.pcc.hardware";
    protected override string Name => "Hardware monitor";
    protected override string Description => "CPU, GPU and RAM usage and temperatures, plus a combined PC context for the AI assistant.";
    protected override string Icon => "memory";
    protected override string[] RequestedPermissions => new[] { P.HardwareRead, P.ProcessRead };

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
                ["audio"] = audio.IsSupported ? new JsonObject { ["volume"] = audio.GetMasterVolume(), ["mute"] = audio.GetMute() } : new JsonObject { ["unavailable"] = "audio not supported" },
            };
            return ActionResult.Ok(Summary(snap), data);
        });
    }

    public static JsonObject ToJson(HardwareSnapshot s)
    {
        JsonNode R(SensorReading r) => r.Value is double v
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

    private static string Summary(HardwareSnapshot s)
    {
        static string F(SensorReading r) => r.Value is double v ? $"{v:0.#}{r.Unit}" : "n/a";
        return $"CPU {F(s.CpuUsage)} ({F(s.CpuTemperature)}), GPU {F(s.GpuUsage)} ({F(s.GpuTemperature)}), RAM {F(s.RamUsage)}";
    }
}
