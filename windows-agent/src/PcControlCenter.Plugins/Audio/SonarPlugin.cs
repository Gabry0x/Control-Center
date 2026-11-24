namespace PcControlCenter.Plugins.Audio;

/// <summary>
/// SteelSeries Sonar integration through the virtual audio endpoints Sonar registers in Windows
/// ("SteelSeries Sonar - Gaming", "- Chat", "- Media", "- Aux", "- Microphone"). These are standard
/// Core Audio devices, so volume and mute use documented Windows APIs. SteelSeries publishes no API for
/// ChatMix, Sonar's internal EQ or device state; those features are not implemented (see documentation/MODULES.md).
/// </summary>
public sealed class SonarPlugin(IAudioMixer mixer) : BuiltinPlugin
{
    public static readonly string[] Channels = { "gaming", "chat", "media", "aux", "microphone" };

    protected override string Id => "com.pcc.sonar";
    protected override string Name => "SteelSeries Sonar";
    protected override string Description => "Volume and mute of Sonar's Gaming, Chat, Media, Aux and Microphone channels (via their Windows audio devices).";
    protected override string Icon => "headset_mic";
    protected override string[] RequestedPermissions => new[] { P.AudioControl, P.AudioRead };

    private static readonly ParameterSpec Channel = new() { Name = "channel", Kind = ParameterKind.Enum, Required = true, EnumValues = Channels };

    public IReadOnlyDictionary<string, AudioEndpoint> FindChannels()
    {
        var result = new Dictionary<string, AudioEndpoint>();
        if (!mixer.IsSupported) return result;
        foreach (var ep in mixer.GetEndpoints(AudioFlow.Output).Concat(mixer.GetEndpoints(AudioFlow.Input)))
        {
            if (!ep.Name.Contains("Sonar", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var ch in Channels)
                if (ep.Name.Contains(ch, StringComparison.OrdinalIgnoreCase) && (ch == "microphone") == (ep.Flow == AudioFlow.Input))
                    result.TryAdd(ch, ep);
        }
        return result;
    }

    private AudioEndpoint Require(string channel) =>
        FindChannels().TryGetValue(channel, out var ep) ? ep : throw new InvalidOperationException($"Sonar '{channel}' device not found. Is SteelSeries GG running with Sonar enabled?");

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "sonar.status", Title = "Sonar channels", Category = "audio", ReadOnly = true,
            Description = "Shows which Sonar channels were found and their volume/mute.",
            RequiredPermissions = new[] { P.AudioRead }, AiToolName = "get_sonar_status",
        }, _ =>
        {
            var found = FindChannels();
            if (found.Count == 0) return ActionResult.Fail("No SteelSeries Sonar devices found. Start SteelSeries GG and enable Sonar.");
            var data = new JsonObject();
            foreach (var ch in Channels)
                data[ch] = found.TryGetValue(ch, out var ep)
                    ? new JsonObject { ["device"] = ep.Name, ["volume"] = ep.Volume, ["muted"] = ep.Muted, ["default"] = ep.IsDefault }
                    : new JsonObject { ["unavailable"] = "device not found" };
            return ActionResult.Ok($"{found.Count} Sonar channel(s)", data);
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "sonar.set_volume", Title = "Sonar channel volume", Category = "audio",
            Description = "Sets the volume of a Sonar channel (gaming, chat, media, aux, microphone).",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_sonar_channel_volume",
            Parameters = new[] { Channel, new ParameterSpec { Name = "level", Kind = ParameterKind.Integer, Required = true, Min = 0, Max = 100 } },
        }, ctx =>
        {
            var ep = Require(ctx.RequireString("channel"));
            mixer.SetEndpointVolume(ep.Id, ctx.GetInt("level")!.Value);
            return ActionResult.Ok($"Sonar {ctx.GetString("channel")}: {ctx.GetInt("level")}%");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "sonar.mute", Title = "Mute Sonar channel", Category = "audio",
            Description = "Mutes or unmutes a Sonar channel.",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "mute_sonar_channel",
            Parameters = new[] { Channel, new ParameterSpec { Name = "mute", Kind = ParameterKind.Boolean, Default = true } },
        }, ctx =>
        {
            var ep = Require(ctx.RequireString("channel"));
            mixer.SetEndpointMute(ep.Id, ctx.GetBool("mute", true));
            return ActionResult.Ok("Done");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "sonar.balance", Title = "Gaming/Chat balance", Category = "audio",
            Description = "Balances Gaming vs Chat by setting both channel volumes: -100 = only game, +100 = only chat, 0 = equal. (Emulates ChatMix through Windows volumes.)",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "set_sonar_balance",
            Parameters = new[] { new ParameterSpec { Name = "balance", Kind = ParameterKind.Integer, Required = true, Min = -100, Max = 100 } },
        }, ctx =>
        {
            var balance = ctx.GetInt("balance")!.Value;
            var gaming = Require("gaming");
            var chat = Require("chat");
            var (g, c) = Balance(balance);
            mixer.SetEndpointVolume(gaming.Id, g);
            mixer.SetEndpointVolume(chat.Id, c);
            return ActionResult.Ok($"Gaming {g}% / Chat {c}%");
        });
    }

    public static (int Gaming, int Chat) Balance(int balance) =>
        (balance <= 0 ? 100 : 100 - balance, balance >= 0 ? 100 : 100 + balance);
}
