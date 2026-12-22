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
            Description = "CPU/GPU usage and temperature, RAM, and via LibreHardwareMonitor every temperature (CPU, GPU, disks, motherboard), fan speed, voltage and power. Missing sensors come with 'unavailable' and a reason; if sensors.hint is set, tell the user how to enable them.",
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
            ["sensors"] = SensorsJson(s.Sensors),
        };
    }

    // Per-core/per-thread rows would multiply the event size for little value: the dashboard and Aurora get the
    // package/average values, every fan, every disk and board temperature, the main voltages and power draws.
    private static readonly System.Text.RegularExpressions.Regex PerCore = new(@"(Core|Thread|CCD\d*)\s*#\d+|#\d+\s*Thread", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private const int MaxRows = 24;

    public static JsonObject SensorsJson(LhmResult? r)
    {
        var json = new JsonObject { ["source"] = "LibreHardwareMonitor", ["status"] = r?.Status ?? "unsupported" };
        if (r?.Hint is { } hint) json["hint"] = hint;
        if (r?.Report is not { } rep)
        {
            if (r is null) json["hint"] = "Sensori avanzati disponibili solo su Windows con LibreHardwareMonitor.";
            return json;
        }
        static double Round(double v) => Math.Round(v, v < 10 ? 2 : 1);
        JsonArray Rows(string type, Func<LhmHardware, LhmSensor, bool>? keep = null) => new(rep.Hardware
            .SelectMany(h => h.OfType(type).Where(x => !PerCore.IsMatch(x.Name) && (keep?.Invoke(h, x) ?? true))
                .Select(x => (JsonNode)new JsonObject { ["name"] = x.Name, ["hardware"] = h.Name, ["kind"] = h.Kind, ["value"] = Round(x.Value) }))
            .Take(MaxRows).ToArray());
        json["temperatures"] = Temperatures(rep);
        json["fans"] = Rows("Fan");
        json["fanControls"] = Rows("Control");
        json["voltages"] = Rows("Voltage", (h, _) => h.Kind is "motherboard" or "cpu" or "gpu" or "psu");
        json["power"] = Rows("Power");
        json["summary"] = new JsonObject
        {
            ["cpuTemperature"] = Nullable(rep.CpuTemperature), ["cpuPower"] = Nullable(rep.CpuPower),
            ["gpuTemperature"] = Nullable(rep.GpuTemperature), ["gpuHotSpot"] = Nullable(rep.GpuHotSpot), ["gpuPower"] = Nullable(rep.GpuPower),
            ["hottestDisk"] = Nullable(rep.OfKind("storage").SelectMany(h => h.OfType("Temperature")).Select(x => (double?)x.Value).Max()),
            ["fastestFanRpm"] = Nullable(rep.Hardware.SelectMany(h => h.OfType("Fan")).Select(x => (double?)x.Value).Max()),
        };
        return json;
    }

    // One row per processor, video card, drive and memory module; a video card's Hot Spot and memory temperatures
    // travel inside its row. Motherboard chips keep every sensor, because each one measures a different spot.
    private static JsonArray Temperatures(LhmReport rep)
    {
        static bool Sane(LhmSensor x) => x.Value is > -40 and < 150;
        static JsonObject Row(LhmHardware h, LhmSensor x) =>
            new() { ["name"] = x.Name, ["hardware"] = h.Name, ["kind"] = h.Kind, ["value"] = Math.Round(x.Value, 1) };
        var rows = new List<JsonNode>();
        foreach (var h in rep.Hardware)
        {
            var sane = h with { Sensors = h.Sensors.Where(x => Sane(x) && !PerCore.IsMatch(x.Name)).ToList() };
            if (h.Kind is not ("cpu" or "gpu" or "storage" or "memory"))
            {
                rows.AddRange(sane.OfType("Temperature").Select(x => Row(h, x)));
                continue;
            }
            if (sane.MainTemperature is not { } main) continue;
            var row = Row(h, main);
            if (h.Kind == "gpu")
            {
                var extra = sane.OfType("Temperature").Where(x => x != main &&
                        (x.Name.Contains("Hot", StringComparison.OrdinalIgnoreCase) || x.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase)))
                    .Select(x => (JsonNode)new JsonObject { ["name"] = x.Name.Replace("GPU ", ""), ["value"] = Math.Round(x.Value, 1) })
                    .ToArray();
                if (extra.Length > 0) row["extra"] = new JsonArray(extra);
            }
            rows.Add(row);
        }
        return new JsonArray(rows.Take(MaxRows).ToArray());
    }

    private static JsonNode? Nullable(double? v) => v is double d && double.IsFinite(d) ? JsonValue.Create(Math.Round(d, 1)) : null;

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
        var text = $"CPU {F(s.CpuUsage)} ({F(s.CpuTemperature)}), GPU {F(s.GpuUsage)} ({F(s.GpuTemperature)}), RAM {F(s.RamUsage)}";
        if (s.Sensors?.Report is { } r)
        {
            var fans = r.Hardware.SelectMany(h => h.OfType("Fan")).Where(f => f.Value > 0).ToList();
            if (fans.Count > 0) text += $", fans {string.Join(", ", fans.Take(4).Select(f => $"{f.Name} {f.Value:0} RPM"))}";
            var disk = r.OfKind("storage").SelectMany(h => h.OfType("Temperature")).Select(x => (double?)x.Value).Max();
            if (disk is double d) text += $", hottest disk {d:0.#}°C";
        }
        else if (s.Sensors?.Hint is { } hint) text += $". {hint}";
        return text;
    }
}
