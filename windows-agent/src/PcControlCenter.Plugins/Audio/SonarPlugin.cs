namespace PcControlCenter.Plugins.Audio;

/// <summary>
/// SteelSeries Sonar. When SteelSeries GG is running, it talks to Sonar's local web API (<see cref="ISonarApi"/>):
/// master and per-channel volume/mute in Sonar's own mixer, and the EQ preset of each channel. Otherwise it falls
/// back to the virtual Windows devices Sonar registers ("SteelSeries Sonar - Gaming", "- Chat", …) for volume/mute.
/// </summary>
public sealed class SonarPlugin(IAudioMixer mixer, ISonarApi? api = null) : BuiltinPlugin
{
    /// <summary>User-facing channel names, in display order.</summary>
    public static readonly string[] Channels = { "master", "gaming", "chat", "media", "aux", "microphone" };

    /// <summary>Channel → Sonar virtual device name used by its API.</summary>
    public static readonly IReadOnlyDictionary<string, string> Devices = new Dictionary<string, string>
    {
        ["master"] = "master", ["gaming"] = "game", ["chat"] = "chatRender", ["media"] = "media", ["aux"] = "aux", ["microphone"] = "chatCapture",
    };

    private static string? ChannelOf(string device) => Devices.FirstOrDefault(kv => kv.Value == device).Key;

    protected override string Id => "com.pcc.sonar";
    protected override string Name => "SteelSeries Sonar";
    protected override string Description => "Sonar mixer: master, Gaming, Chat, Media, Aux and Microphone volume and mute, and EQ presets per channel.";
    protected override string Icon => "headset_mic";
    protected override string[] RequestedPermissions => new[] { P.AudioControl, P.AudioRead };

    private static readonly ParameterSpec Channel = new() { Name = "channel", Kind = ParameterKind.Enum, Required = true, EnumValues = Channels };

    // ---- Windows-device fallback (Sonar API unavailable)

    public IReadOnlyDictionary<string, AudioEndpoint> FindChannels() => FindChannels(mixer);

    /// <summary>Sonar channel → its virtual Windows device (output devices, plus the microphone input).</summary>
    public static IReadOnlyDictionary<string, AudioEndpoint> FindChannels(IAudioMixer mixer)
    {
        var result = new Dictionary<string, AudioEndpoint>();
        if (!mixer.IsSupported) return result;
        foreach (var ep in mixer.GetEndpoints(AudioFlow.Output).Concat(mixer.GetEndpoints(AudioFlow.Input)))
        {
            if (!ep.Name.Contains("Sonar", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var ch in Channels.Where(c => c != "master"))
                if (ep.Name.Contains(ch, StringComparison.OrdinalIgnoreCase) && (ch == "microphone") == (ep.Flow == AudioFlow.Input))
                    result.TryAdd(ch, ep);
        }
        return result;
    }

    /// <summary>
    /// Live level (0–1) of each Sonar channel, read from the meters of its Windows device. Master has no device of
    /// its own: it is the loudest of the output channels.
    /// </summary>
    public static IReadOnlyDictionary<string, float> Levels(IAudioMixer mixer, IReadOnlyDictionary<string, AudioEndpoint> channels)
    {
        var peaks = mixer.GetPeakLevels(channels.Values.Select(e => e.Id).ToList());
        var levels = new Dictionary<string, float>();
        foreach (var (ch, ep) in channels)
            if (peaks.TryGetValue(ep.Id, out var p)) levels[ch] = p;
        var outputs = levels.Where(kv => kv.Key != "microphone").Select(kv => kv.Value).ToList();
        if (outputs.Count > 0) levels["master"] = outputs.Max();
        return levels;
    }

    private AudioEndpoint Require(string channel) =>
        channel == "master" ? throw new InvalidOperationException("The master volume needs SteelSeries GG running with Sonar enabled.")
        : FindChannels().TryGetValue(channel, out var ep) ? ep
        : throw new InvalidOperationException($"Sonar '{channel}' device not found. Is SteelSeries GG running with Sonar enabled?");

    private async Task<(int Volume, bool Muted)?> ReadChannelAsync(string channel, CancellationToken ct)
    {
        if (api is not null && await api.GetStateAsync(ct) is { } s && s.Channels.TryGetValue(Devices[channel], out var st))
            return ((int)Math.Round(st.Volume * 100), st.Muted);
        return FindChannels().TryGetValue(channel, out var ep) ? (ep.Volume, ep.Muted) : null;
    }

    private async Task SetChannelVolumeAsync(string channel, int level, CancellationToken ct)
    {
        if (api is null || !await api.SetVolumeAsync(Devices[channel], level / 100.0, ct))
            mixer.SetEndpointVolume(Require(channel).Id, level);
    }

    private async Task SetChannelMuteAsync(string channel, bool mute, CancellationToken ct)
    {
        if (api is null || !await api.SetMuteAsync(Devices[channel], mute, ct))
            mixer.SetEndpointMute(Require(channel).Id, mute);
    }

    // ---- actions

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "sonar.status", Title = "Sonar mixer", Category = "audio", ReadOnly = true,
            Description = "Sonar mode, volume (0-100) and mute of each channel, and the selected EQ preset of each channel.",
            RequiredPermissions = new[] { P.AudioRead }, AiToolName = "get_sonar_status",
        }, async (_, ct) =>
        {
            if (api is not null && await api.GetStateAsync(ct) is { } s)
            {
                var channels = new JsonObject();
                foreach (var ch in Channels)
                    channels[ch] = s.Channels.TryGetValue(Devices[ch], out var st)
                        ? new JsonObject { ["volume"] = (int)Math.Round(st.Volume * 100), ["muted"] = st.Muted }
                        : new JsonObject { ["unavailable"] = "not reported by Sonar" };
                var presets = new JsonObject();
                foreach (var (device, p) in s.Selected)
                    if (ChannelOf(device) is { } ch) presets[ch] = p.Name;
                return ActionResult.Ok($"Sonar ({s.Mode} mode)", new JsonObject { ["source"] = "sonar", ["mode"] = s.Mode, ["channels"] = channels, ["presets"] = presets });
            }

            var found = FindChannels();
            if (found.Count == 0) return ActionResult.Fail("SteelSeries Sonar not found. Start SteelSeries GG and enable Sonar.");
            var data = new JsonObject();
            foreach (var ch in Channels)
                data[ch] = found.TryGetValue(ch, out var ep)
                    ? new JsonObject { ["device"] = ep.Name, ["volume"] = ep.Volume, ["muted"] = ep.Muted, ["default"] = ep.IsDefault }
                    : new JsonObject { ["unavailable"] = ch == "master" ? "needs SteelSeries GG" : "device not found" };
            return ActionResult.Ok($"{found.Count} Sonar channel(s) via Windows devices", new JsonObject { ["source"] = "windows", ["channels"] = data, ["presets"] = new JsonObject() });
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "sonar.set_volume", Title = "Sonar channel volume", Category = "audio",
            Description = "Sets the volume of a Sonar channel (master, gaming, chat, media, aux, microphone).",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_sonar_channel_volume",
            Parameters = new[] { Channel, new ParameterSpec { Name = "level", Kind = ParameterKind.Integer, Required = true, Min = 0, Max = 100 } },
        }, async (ctx, ct) =>
        {
            var channel = ctx.RequireString("channel");
            var level = ctx.GetInt("level")!.Value;
            var before = (await ReadChannelAsync(channel, ct))?.Volume;
            await SetChannelVolumeAsync(channel, level, ct);
            var done = ActionResult.Ok($"Sonar {channel}: {level}%");
            return before is not { } was ? done : done.WithUndo(async token =>
            {
                await SetChannelVolumeAsync(channel, was, token);
                return ActionResult.Ok($"Sonar {channel} di nuovo al {was}%");
            });
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "sonar.mute", Title = "Mute Sonar channel", Category = "audio",
            Description = "Mutes or unmutes a Sonar channel.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "mute_sonar_channel",
            Parameters = new[] { Channel, new ParameterSpec { Name = "mute", Kind = ParameterKind.Boolean, Default = true } },
        }, async (ctx, ct) =>
        {
            var channel = ctx.RequireString("channel");
            var mute = ctx.GetBool("mute", true);
            var before = (await ReadChannelAsync(channel, ct))?.Muted;
            await SetChannelMuteAsync(channel, mute, ct);
            var done = ActionResult.Ok($"Sonar {channel} {(mute ? "muted" : "unmuted")}");
            return before is not { } was ? done : done.WithUndo(async token =>
            {
                await SetChannelMuteAsync(channel, was, token);
                return ActionResult.Ok($"Sonar {channel} di nuovo {(was ? "muto" : "attivo")}");
            });
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "sonar.balance", Title = "Gaming/Chat balance", Category = "audio",
            Description = "Balances Gaming vs Chat by setting both channel volumes: -100 = only game, +100 = only chat, 0 = equal.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_sonar_balance",
            Parameters = new[] { new ParameterSpec { Name = "balance", Kind = ParameterKind.Integer, Required = true, Min = -100, Max = 100 } },
        }, async (ctx, ct) =>
        {
            var (g, c) = Balance(ctx.GetInt("balance")!.Value);
            var viaApi = api is not null && await api.SetVolumeAsync("game", g / 100.0, ct) && await api.SetVolumeAsync("chatRender", c / 100.0, ct);
            if (!viaApi)
            {
                mixer.SetEndpointVolume(Require("gaming").Id, g);
                mixer.SetEndpointVolume(Require("chat").Id, c);
            }
            return ActionResult.Ok($"Gaming {g}% / Chat {c}%");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "sonar.list_presets", Title = "Sonar EQ presets", Category = "audio", ReadOnly = true,
            Description = "Lists Sonar's EQ presets, optionally for one channel, marking the selected ones.",
            RequiredPermissions = new[] { P.AudioRead }, AiToolName = "list_sonar_presets",
            Parameters = new[] { new ParameterSpec { Name = "channel", Kind = ParameterKind.Enum, EnumValues = Channels.Where(c => c != "master").ToArray() } },
        }, async (ctx, ct) =>
        {
            if (api is null || await api.GetPresetsAsync(ct) is not { } all) return ActionResult.Fail("Sonar presets need SteelSeries GG running with Sonar enabled.");
            var selected = (await api.GetStateAsync(ct))?.Selected.Values.Select(p => p.Id).ToHashSet() ?? new HashSet<string>();
            var channel = ctx.GetString("channel");
            var list = all.Where(p => ChannelOf(p.Device) is { } ch && (channel is null || ch == channel))
                .Select(p => (JsonNode)new JsonObject { ["name"] = p.Name, ["channel"] = ChannelOf(p.Device), ["selected"] = selected.Contains(p.Id) })
                .ToArray();
            return ActionResult.Ok($"{list.Length} preset(s)", new JsonArray(list));
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "sonar.select_preset", Title = "Select Sonar EQ preset", Category = "audio",
            Description = "Selects a Sonar EQ preset by name for a channel (e.g. gaming: 'FPS Footsteps').",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "select_sonar_preset",
            Parameters = new[]
            {
                new ParameterSpec { Name = "channel", Kind = ParameterKind.Enum, Required = true, EnumValues = Channels.Where(c => c != "master").ToArray() },
                Builtin.Str("preset", "Preset name", maxLength: 120),
            },
        }, async (ctx, ct) =>
        {
            if (api is null || await api.GetPresetsAsync(ct) is not { } all) return ActionResult.Fail("Sonar presets need SteelSeries GG running with Sonar enabled.");
            var channel = ctx.RequireString("channel");
            var name = ctx.RequireString("preset");
            var device = Devices[channel];
            var preset = all.FirstOrDefault(p => p.Device == device && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (preset is null) return ActionResult.Fail($"No {channel} preset named '{name}'.");
            return await api.SelectPresetAsync(preset.Id, ct) ? ActionResult.Ok($"{channel}: {preset.Name}") : ActionResult.Fail("Sonar did not accept the preset.");
        });
    }

    public static (int Gaming, int Chat) Balance(int balance) =>
        (balance <= 0 ? 100 : 100 - balance, balance >= 0 ? 100 : 100 + balance);
}
