using System.Text.Json;

namespace PcControlCenter.Plugins.Audio;

public sealed class EqualizerPresetStore(string path)
{
    public static readonly IReadOnlyDictionary<string, double[]> BuiltIn = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Flat"] = new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
        ["Bass Boost"] = new double[] { 6, 5, 4, 2, 0, 0, 0, 0, 0, 0 },
        ["Treble Boost"] = new double[] { 0, 0, 0, 0, 0, 1, 2, 4, 5, 6 },
        ["Vocal"] = new double[] { -2, -2, -1, 1, 3, 4, 3, 1, 0, -1 },
        ["Gaming"] = new double[] { 3, 2, 0, -1, 0, 2, 3, 3, 2, 1 },
        ["FPS"] = new double[] { -3, -2, -1, 0, 1, 3, 5, 5, 3, 1 },
        ["Movies"] = new double[] { 4, 3, 1, 0, 0, 1, 2, 2, 1, 0 },
        ["Music"] = new double[] { 3, 2, 1, 0, -1, 0, 1, 2, 3, 3 },
    };

    private readonly object _lock = new();

    public Dictionary<string, double[]> Custom()
    {
        lock (_lock)
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, double[]>>(File.ReadAllText(path)) ?? new() : new();
    }

    public IReadOnlyDictionary<string, double[]> All()
    {
        var all = new Dictionary<string, double[]>(BuiltIn, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in Custom()) all[k] = v;
        return all;
    }

    public void Save(string name, double[] gains)
    {
        lock (_lock)
        {
            var c = Custom();
            c[name] = gains;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(c));
        }
    }

    public bool Delete(string name)
    {
        lock (_lock)
        {
            var c = Custom();
            var key = c.Keys.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (key is null) return false;
            c.Remove(key);
            File.WriteAllText(path, JsonSerializer.Serialize(c));
            return true;
        }
    }
}

/// <summary>10-band graphic equalizer (31 Hz – 16 kHz, ±12 dB) that changes real system audio via Equalizer APO.</summary>
public sealed class EqualizerPlugin(IEqualizerBackend backend, EqualizerPresetStore presets) : BuiltinPlugin
{
    public static readonly string[] Bands = { "g31", "g62", "g125", "g250", "g500", "g1k", "g2k", "g4k", "g8k", "g16k" };

    protected override string Id => "com.pcc.equalizer";
    protected override string Name => "Equalizer";
    protected override string Description => "10-band system equalizer with presets (requires Equalizer APO). If SteelSeries Sonar's EQ is also active, both are applied.";
    protected override string Icon => "equalizer";
    protected override string[] RequestedPermissions => new[] { P.AudioControl, P.AudioRead };

    private static ParameterSpec[] BandParams(bool required) => Bands.Select(b => new ParameterSpec
    {
        Name = b, Kind = ParameterKind.Number, Required = required, Min = -12, Max = 12, Default = required ? null : JsonValue.Create(0.0), Description = "Gain in dB",
    }).ToArray();

    private static double[] ReadBands(ActionExecutionContext ctx) =>
        Bands.Select(b => ctx.Parameters[b] is JsonValue v ? ParameterValidator.ToDouble(v) : 0).ToArray();

    private static JsonObject ToJson(IReadOnlyList<double> g) => new(Bands.Select((b, i) => KeyValuePair.Create(b, (JsonNode?)JsonValue.Create(g[i]))));

    private void EnsureAvailable()
    {
        var s = backend.GetStatus();
        if (!s.Available) throw new PlatformNotSupportedException(s.Reason ?? "Equalizer backend not available");
    }

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "equalizer.status", Title = "Equalizer status", Category = "audio", ReadOnly = true,
            Description = "Backend availability, active gains and available presets.",
            RequiredPermissions = new[] { P.AudioRead }, AiToolName = "get_equalizer_status",
        }, _ =>
        {
            var s = backend.GetStatus();
            var data = new JsonObject
            {
                ["available"] = s.Available, ["backend"] = s.Backend, ["reason"] = s.Reason,
                ["active"] = s.ActiveGains is null ? null : ToJson(s.ActiveGains),
                ["presets"] = new JsonObject(presets.All().Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)ToJson(kv.Value)))),
            };
            return s.Available ? ActionResult.Ok("Equalizer available", data) : new ActionResult { Status = ActionStatus.Failed, Message = s.Reason ?? "Unavailable", Data = data };
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "equalizer.set_bands", Title = "Set equalizer", Category = "audio",
            Description = "Applies the given gains (dB, -12..+12) to the 10 bands immediately.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_equalizer_bands", Parameters = BandParams(false),
        }, ctx => { EnsureAvailable(); backend.Apply(ReadBands(ctx)); return ActionResult.Ok("Equalizer applied", ToJson(ReadBands(ctx))); });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "equalizer.apply_preset", Title = "Apply EQ preset", Category = "audio",
            Description = "Applies a preset: Flat, Bass Boost, Treble Boost, Vocal, Gaming, FPS, Movies, Music or a saved custom preset.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "apply_equalizer_preset",
            Parameters = new[] { Builtin.Str("preset", "Preset name", maxLength: 40) },
        }, ctx =>
        {
            EnsureAvailable();
            var name = ctx.RequireString("preset");
            if (!presets.All().TryGetValue(name, out var gains)) return ActionResult.Fail($"Unknown preset '{name}'. Available: {string.Join(", ", presets.All().Keys)}");
            backend.Apply(gains);
            return ActionResult.Ok($"Preset '{name}' applied", ToJson(gains));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "equalizer.save_preset", Title = "Save EQ preset", Category = "audio",
            Description = "Saves (or overwrites) a custom preset.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "save_equalizer_preset",
            Parameters = new[] { Builtin.Str("name", "Preset name", maxLength: 40) }.Concat(BandParams(false)).ToArray(),
        }, ctx =>
        {
            var name = ctx.RequireString("name");
            if (EqualizerPresetStore.BuiltIn.ContainsKey(name)) return ActionResult.Fail("Built-in presets cannot be overwritten; choose another name");
            presets.Save(name, ReadBands(ctx));
            return ActionResult.Ok($"Preset '{name}' saved");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "equalizer.delete_preset", Title = "Delete EQ preset", Category = "audio", Risk = RiskLevel.Sensitive,
            Description = "Deletes a custom preset.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "delete_equalizer_preset",
            Parameters = new[] { Builtin.Str("name", "Preset name", maxLength: 40) },
        }, ctx => presets.Delete(ctx.RequireString("name")) ? ActionResult.Ok("Preset deleted") : ActionResult.Fail("Custom preset not found"));

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "equalizer.disable", Title = "Disable equalizer", Category = "audio",
            Description = "Removes the PC Control Center equalizer curve (restores the original sound).",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "disable_equalizer",
        }, _ => { EnsureAvailable(); backend.Disable(); return ActionResult.Ok("Equalizer disabled"); });
    }
}
