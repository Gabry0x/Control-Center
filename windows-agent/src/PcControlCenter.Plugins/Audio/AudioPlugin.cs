namespace PcControlCenter.Plugins.Audio;

public sealed class AudioPlugin(IAudioService audio, IAudioMixer mixer) : BuiltinPlugin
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
        }, ctx =>
        {
            Ensure();
            var before = audio.GetMasterVolume();
            audio.SetMasterVolume(ctx.GetInt("level")!.Value);
            return State($"Volume set to {ctx.GetInt("level")}%").WithUndo(() => RestoreVolume(before));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.change_volume", Title = "Change volume", Category = "audio", Description = "Raises or lowers the master volume by a number of points.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "change_system_volume",
            Parameters = new[] { new ParameterSpec { Name = "delta", Kind = ParameterKind.Integer, Required = true, Min = -100, Max = 100 } },
        }, ctx =>
        {
            Ensure();
            var before = audio.GetMasterVolume();
            var level = Math.Clamp(before + ctx.GetInt("delta")!.Value, 0, 100);
            audio.SetMasterVolume(level);
            return State($"Volume {level}%").WithUndo(() => RestoreVolume(before));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.mute", Title = "Mute / unmute", Category = "audio", Description = "Mutes, unmutes or toggles the master output.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_mute",
            Parameters = new[] { new ParameterSpec { Name = "mode", Kind = ParameterKind.Enum, EnumValues = new[] { "toggle", "mute", "unmute" }, Default = "toggle" } },
        }, ctx =>
        {
            Ensure();
            var before = audio.GetMute();
            var mute = ctx.GetString("mode") switch { "mute" => true, "unmute" => false, _ => !before };
            audio.SetMute(mute);
            return State(mute ? "Muted" : "Unmuted").WithUndo(() =>
            {
                audio.SetMute(before);
                return ActionResult.Ok(before ? "Audio di nuovo muto" : "Audio di nuovo attivo");
            });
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
        }, ctx =>
        {
            Ensure();
            var before = audio.GetOutputDevices().FirstOrDefault(d => d.IsDefault);
            if (SwitchDevice(ctx.RequireString("device")) is { } failed) return failed;
            var done = State("Output device changed");
            return before is null ? done : done.WithUndo(() => SwitchDevice(before.Id) ?? ActionResult.Ok($"Audio di nuovo su {before.Name}"));
        });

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
            var (volume, muted, output) = (audio.GetMasterVolume(), audio.GetMute(), audio.GetOutputDevices().FirstOrDefault(d => d.IsDefault));
            if (profile["outputDevice"]?.ToString() is { Length: > 0 } device && SwitchDevice(device) is { } failure) return failure;
            if (profile["volume"] is JsonValue v && v.TryGetValue<int>(out var vol)) audio.SetMasterVolume(Math.Clamp(vol, 0, 100));
            if (profile["mute"] is JsonValue m && m.TryGetValue<bool>(out var mute)) audio.SetMute(mute);
            return State($"Audio profile '{name}' applied").WithUndo(() =>
            {
                if (output is not null) SwitchDevice(output.Id);
                audio.SetMasterVolume(volume);
                audio.SetMute(muted);
                return ActionResult.Ok($"Audio com'era prima (volume {volume}%)");
            });
        });
        foreach (var h in MixerHandlers()) yield return h;
    }

    private IEnumerable<IActionHandler> MixerHandlers()
    {
        static JsonNode Ep(AudioEndpoint e) => new JsonObject { ["id"] = e.Id, ["name"] = e.Name, ["default"] = e.IsDefault, ["volume"] = e.Volume, ["muted"] = e.Muted };
        var flowParam = new ParameterSpec { Name = "flow", Kind = ParameterKind.Enum, EnumValues = new[] { "output", "input" }, Default = "output" };

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.list_devices", Title = "Audio devices", Category = "audio", ReadOnly = true,
            Description = "Lists playback and recording devices with volume and mute state.",
            RequiredPermissions = new[] { P.AudioRead }, AiToolName = "list_audio_devices",
        }, _ =>
        {
            EnsureMixer();
            return ActionResult.Ok("Audio devices", new JsonObject
            {
                ["output"] = new JsonArray(mixer.GetEndpoints(AudioFlow.Output).Select(Ep).ToArray()),
                ["input"] = new JsonArray(mixer.GetEndpoints(AudioFlow.Input).Select(Ep).ToArray()),
            });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.set_device_volume", Title = "Device volume", Category = "audio",
            Description = "Sets the volume of a specific playback or recording device (e.g. the microphone).",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_device_volume",
            Parameters = new[] { Builtin.Str("device", "Device id or part of its name"), flowParam, new ParameterSpec { Name = "level", Kind = ParameterKind.Integer, Required = true, Min = 0, Max = 100 } },
        }, ctx =>
        {
            var ep = FindEndpoint(ctx.RequireString("device"), ctx.GetString("flow"));
            mixer.SetEndpointVolume(ep.Id, ctx.GetInt("level")!.Value);
            return ActionResult.Ok($"{ep.Name}: {ctx.GetInt("level")}%").WithUndo(() =>
            {
                mixer.SetEndpointVolume(ep.Id, ep.Volume);
                return ActionResult.Ok($"{ep.Name} di nuovo al {ep.Volume}%");
            });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.mute_device", Title = "Mute device", Category = "audio",
            Description = "Mutes/unmutes a device. Use flow=input for the microphone; without device the default one is used.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "mute_device",
            Parameters = new[]
            {
                Builtin.Str("device", "Device id or name (default device if empty)", required: false), flowParam,
                new ParameterSpec { Name = "mode", Kind = ParameterKind.Enum, EnumValues = new[] { "toggle", "mute", "unmute" }, Default = "toggle" },
            },
        }, ctx =>
        {
            var ep = FindEndpoint(ctx.GetString("device"), ctx.GetString("flow"));
            var mute = ctx.GetString("mode") switch { "mute" => true, "unmute" => false, _ => !ep.Muted };
            mixer.SetEndpointMute(ep.Id, mute);
            return ActionResult.Ok($"{ep.Name} {(mute ? "muted" : "unmuted")}").WithUndo(() =>
            {
                mixer.SetEndpointMute(ep.Id, ep.Muted);
                return ActionResult.Ok($"{ep.Name} di nuovo {(ep.Muted ? "muto" : "attivo")}");
            });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.set_default_device", Title = "Default device", Category = "audio",
            Description = "Makes a playback or recording device the Windows default.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_default_audio_device",
            Parameters = new[] { Builtin.Str("device", "Device id or name"), flowParam },
        }, ctx =>
        {
            var ep = FindEndpoint(ctx.RequireString("device"), ctx.GetString("flow"));
            var before = FindEndpoint(null, ctx.GetString("flow"));
            if (!mixer.TrySetDefaultEndpoint(ep.Id)) return ActionResult.Fail("Changing the default device is not supported on this system");
            return ActionResult.Ok($"{ep.Name} is now the default device").WithUndo(() => mixer.TrySetDefaultEndpoint(before.Id)
                ? ActionResult.Ok($"{before.Name} di nuovo predefinito") : ActionResult.Fail("Non riesco a rimettere il dispositivo di prima"));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.list_apps", Title = "App volumes", Category = "audio", ReadOnly = true,
            Description = "Lists applications currently playing audio with their volume.",
            RequiredPermissions = new[] { P.AudioRead }, AiToolName = "list_app_volumes",
        }, _ =>
        {
            EnsureMixer();
            var sessions = mixer.GetSessions();
            return ActionResult.Ok($"{sessions.Count} audio session(s)", new JsonArray(sessions.Select(s => (JsonNode)new JsonObject
            {
                ["process"] = s.ProcessName, ["name"] = s.DisplayName, ["volume"] = s.Volume, ["muted"] = s.Muted,
            }).ToArray()));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.set_app_volume", Title = "App volume", Category = "audio",
            Description = "Sets the volume of one application (e.g. Discord, Spotify, a game) in the Windows mixer.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_app_volume",
            Parameters = new[] { Builtin.Str("application", "Process name, e.g. Discord"), new ParameterSpec { Name = "level", Kind = ParameterKind.Integer, Required = true, Min = 0, Max = 100 } },
        }, ctx =>
        {
            EnsureMixer();
            var app = ctx.RequireString("application");
            var before = Session(app)?.Volume;
            var n = mixer.SetSessionVolume(app, ctx.GetInt("level")!.Value);
            var done = ActionResult.Ok($"{app}: {ctx.GetInt("level")}%");
            if (before is { } level) done = done.WithUndo(() => mixer.SetSessionVolume(app, level) > 0
                ? ActionResult.Ok($"{app} di nuovo al {level}%") : ActionResult.Fail($"{app} non sta più suonando"));
            return n > 0 ? done : ActionResult.Fail($"'{ctx.GetString("application")}' has no active audio session");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "audio.mute_app", Title = "Mute app", Category = "audio",
            Description = "Mutes or unmutes one application in the Windows mixer.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "mute_app",
            Parameters = new[] { Builtin.Str("application", "Process name"), new ParameterSpec { Name = "mute", Kind = ParameterKind.Boolean, Default = true } },
        }, ctx =>
        {
            EnsureMixer();
            var app = ctx.RequireString("application");
            var before = Session(app)?.Muted;
            var n = mixer.SetSessionMute(app, ctx.GetBool("mute", true));
            var done = ActionResult.Ok("Done");
            if (before is { } muted) done = done.WithUndo(() => mixer.SetSessionMute(app, muted) > 0
                ? ActionResult.Ok($"{app} di nuovo {(muted ? "muto" : "attivo")}") : ActionResult.Fail($"{app} non sta più suonando"));
            return n > 0 ? done : ActionResult.Fail($"'{ctx.GetString("application")}' has no active audio session");
        });
    }

    private AudioSession? Session(string app) =>
        mixer.GetSessions().FirstOrDefault(s => s.ProcessName.Equals(app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app, StringComparison.OrdinalIgnoreCase));

    private ActionResult RestoreVolume(int percent)
    {
        audio.SetMasterVolume(percent);
        return ActionResult.Ok($"Volume di nuovo al {percent}%");
    }

    private AudioEndpoint FindEndpoint(string? query, string? flow)
    {
        EnsureMixer();
        var list = mixer.GetEndpoints(flow == "input" ? AudioFlow.Input : AudioFlow.Output);
        if (string.IsNullOrWhiteSpace(query)) return list.FirstOrDefault(e => e.IsDefault) ?? throw new InvalidOperationException("No default device");
        return list.FirstOrDefault(e => e.Id == query) ?? list.FirstOrDefault(e => e.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"No {flow ?? "output"} device matches '{query}'");
    }

    private void EnsureMixer()
    {
        if (!mixer.IsSupported) throw new PlatformNotSupportedException("Audio control is not available on this system");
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
