namespace PcControlCenter.Plugins.Audio;

public sealed class AudioPlugin(IAudioService audio) : BuiltinPlugin
{
    public static JsonObject DefaultProfiles() => new()
    {
        ["gaming"] = new JsonObject { ["volume"] = 80, ["mute"] = false },
        ["music"] = new JsonObject { ["volume"] = 60, ["mute"] = false },
        ["meeting"] = new JsonObject { ["volume"] = 45, ["mute"] = false },
        ["night"] = new JsonObject { ["volume"] = 20, ["mute"] = false },
    };

    protected override string Id => "com.pcc.audio";
    protected override string Name => "Audio";
    protected override string Description => "Master volume, mute, output devices and audio profiles.";
    protected override string Icon => "volume_up";
    protected override string[] RequestedPermissions => new[] { P.AudioControl, P.AudioRead };
    protected override ParameterSpec[] Configuration => new[]
    {
        new ParameterSpec { Name = "profiles", Kind = ParameterKind.Object, Default = DefaultProfiles(),
            Description = "name → { volume: 0-100, mute: bool, outputDevice?: device id or name }" },
    };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.set_volume", Title = "Set volume", Category = "audio", Description = "Sets the master volume (0-100%).",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_system_volume",
            Parameters = new[] { new ParameterSpec { Name = "level", Kind = ParameterKind.Integer, Required = true, Min = 0, Max = 100 } },
        }, ctx => { Ensure(); audio.SetMasterVolume(ctx.GetInt("level")!.Value); return State($"Volume set to {ctx.GetInt("level")}%"); });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.change_volume", Title = "Change volume", Category = "audio", Description = "Raises or lowers the master volume by a number of points.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "change_system_volume",
            Parameters = new[] { new ParameterSpec { Name = "delta", Kind = ParameterKind.Integer, Required = true, Min = -100, Max = 100 } },
        }, ctx =>
        {
            Ensure();
            var level = Math.Clamp(audio.GetMasterVolume() + ctx.GetInt("delta")!.Value, 0, 100);
            audio.SetMasterVolume(level);
            return State($"Volume {level}%");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.mute", Title = "Mute / unmute", Category = "audio", Description = "Mutes, unmutes or toggles the master output.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_mute",
            Parameters = new[] { new ParameterSpec { Name = "mode", Kind = ParameterKind.Enum, EnumValues = new[] { "toggle", "mute", "unmute" }, Default = "toggle" } },
        }, ctx =>
        {
            Ensure();
            var mute = ctx.GetString("mode") switch { "mute" => true, "unmute" => false, _ => !audio.GetMute() };
            audio.SetMute(mute);
            return State(mute ? "Muted" : "Unmuted");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.get_state", Title = "Audio status", Category = "audio", ReadOnly = true,
            Description = "Returns master volume, mute state and output devices.",
            RequiredPermissions = new[] { P.AudioRead }, AiToolName = "get_audio_state",
        }, _ => { Ensure(); return State("Audio state"); });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.set_output_device", Title = "Set output device", Category = "audio",
            Description = "Makes a playback device the default (by id or name).",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_audio_output_device",
            Parameters = new[] { Builtin.Str("device", "Device id or part of its name") },
        }, ctx => { Ensure(); return SwitchDevice(ctx.RequireString("device")) ?? State("Output device changed"); });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.set_profile", Title = "Apply audio profile", Category = "audio",
            Description = "Applies a saved audio profile (volume, mute, output device). Default profiles: gaming, music, meeting, night.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_audio_profile",
            Parameters = new[] { Builtin.Str("profile", "Profile name", maxLength: 60) },
        }, ctx =>
        {
            Ensure();
            var profiles = ctx.PluginConfiguration["profiles"] as JsonObject ?? DefaultProfiles();
            var name = ctx.RequireString("profile");
            var profile = profiles.FirstOrDefault(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Value as JsonObject;
            if (profile is null) return ActionResult.Fail($"Unknown audio profile '{name}'. Available: {string.Join(", ", profiles.Select(p => p.Key))}");
            if (profile["outputDevice"]?.ToString() is { Length: > 0 } device && SwitchDevice(device) is { } failure) return failure;
            if (profile["volume"] is JsonValue v && v.TryGetValue<int>(out var vol)) audio.SetMasterVolume(Math.Clamp(vol, 0, 100));
            if (profile["mute"] is JsonValue m && m.TryGetValue<bool>(out var mute)) audio.SetMute(mute);
            return State($"Audio profile '{name}' applied");
        });
    }

    private ActionResult? SwitchDevice(string query)
    {
        var device = audio.GetOutputDevices().FirstOrDefault(d => d.Id == query)
            ?? audio.GetOutputDevices().FirstOrDefault(d => d.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (device is null) return ActionResult.Fail($"No output device matches '{query}'");
        return audio.TrySetDefaultOutputDevice(device.Id) ? null : ActionResult.Fail("Switching the default device is not supported on this system");
    }

    private void Ensure()
    {
        if (!audio.IsSupported) throw new PlatformNotSupportedException("Audio control is not available on this system");
    }

    private ActionResult State(string message) => ActionResult.Ok(message, new JsonObject
    {
        ["volume"] = audio.GetMasterVolume(),
        ["mute"] = audio.GetMute(),
        ["devices"] = new JsonArray(audio.GetOutputDevices().Select(d => (JsonNode)new JsonObject { ["id"] = d.Id, ["name"] = d.Name, ["default"] = d.IsDefault }).ToArray()),
    });
}
