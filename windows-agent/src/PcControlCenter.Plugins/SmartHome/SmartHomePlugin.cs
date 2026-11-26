namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Smart home: Magic Home, TP-Link Tapo, Broadlink and Smart Life/Tuya on the local network. Devices are named in
/// the app (Casa smart); actions take a device name, id or room ("tutte le luci" for every light).
/// </summary>
public sealed class SmartHomePlugin(SmartHomeService service) : BuiltinPlugin
{
    protected override string Id => "com.pcc.smarthome";
    protected override string Name => "Casa smart";
    protected override string Description => "Luci, prese e telecomandi IR/RF in rete locale: Magic Home, TP-Link Tapo, Broadlink, Smart Life/Tuya.";
    protected override string Icon => "lightbulb";
    protected override string[] RequestedPermissions => new[] { P.SmartHomeRead, P.SmartHomeControl };

    public SmartHomeService Service => service;

    private static ParameterSpec Device(string description = "Nome, id o stanza del dispositivo ('tutte le luci' per tutte)") =>
        Builtin.Str("device", description, maxLength: 80);

    private ActionResult Report(IReadOnlyList<SmartDevice> targets, IReadOnlyList<string> errors, string done) =>
        errors.Count == 0 ? ActionResult.Ok(done)
        : errors.Count == targets.Count ? ActionResult.Fail(string.Join("; ", errors))
        : ActionResult.Ok($"{done} (errori: {string.Join("; ", errors)})");

    private static string Names(IReadOnlyList<SmartDevice> d) => d.Count == 1 ? d[0].Name : $"{d.Count} dispositivi";

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.devices", Title = "Dispositivi smart", Category = "smarthome", ReadOnly = true,
            Description = "Luci, prese e telecomandi configurati, con stato attuale (acceso, luminosità 1-100, colore, temperatura in K) e tasti dei telecomandi.",
            RequiredPermissions = new[] { P.SmartHomeRead }, AiToolName = "list_smart_devices",
            Parameters = new[] { new ParameterSpec { Name = "state", Kind = ParameterKind.Boolean, Default = true, Description = "Leggi lo stato attuale dai dispositivi" } },
        }, async (ctx, ct) =>
        {
            var list = await service.ListAsync(ctx.GetBool("state", true), ct);
            return ActionResult.Ok($"{list.Count} dispositivo/i", list);
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.status", Title = "Stato dispositivo smart", Category = "smarthome", ReadOnly = true,
            Description = "Stato di un dispositivo smart.",
            RequiredPermissions = new[] { P.SmartHomeRead },
            Parameters = new[] { Device("Nome o id del dispositivo") },
        }, async (ctx, ct) =>
        {
            var d = service.ResolveOne(ctx.RequireString("device"));
            var s = await service.StateAsync(d, ct);
            return s.Online ? ActionResult.Ok(d.Name, service.ToJson(d, s)) : ActionResult.Fail($"{d.Name}: {s.Error}");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.power", Title = "Accendi/spegni", Category = "smarthome",
            Description = "Accende o spegne luci e prese. Senza 'on' inverte lo stato.",
            RequiredPermissions = new[] { P.SmartHomeControl }, AiToolName = "set_smart_device_power",
            Parameters = new[] { Device(), new ParameterSpec { Name = "on", Kind = ParameterKind.Boolean, Description = "true accende, false spegne; vuoto = inverti" } },
        }, async (ctx, ct) =>
        {
            var targets = service.Resolve(ctx.RequireString("device")).Where(d => d.Kind != DeviceKinds.Remote).ToList();
            if (targets.Count == 0) return ActionResult.Fail("I telecomandi non si accendono: usa i loro tasti");
            bool? on = ctx.Parameters["on"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
            if (on is null && targets.Count > 1) on = false; // a group without a target state: switch everything off
            var errors = await service.ForEachAsync(targets, async (drv, d) =>
                await drv.SetPowerAsync(d, on ?? await service.ToggleTargetAsync(d, ct), ct));
            return Report(targets, errors, $"{Names(targets)}: {(on is null ? "invertito" : on.Value ? "acceso" : "spento")}");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.brightness", Title = "Luminosità luce", Category = "smarthome",
            Description = "Imposta la luminosità (1-100) di una o più luci e le accende.",
            RequiredPermissions = new[] { P.SmartHomeControl }, AiToolName = "set_light_brightness",
            Parameters = new[] { Device(), new ParameterSpec { Name = "level", Kind = ParameterKind.Integer, Required = true, Min = 1, Max = 100 } },
        }, async (ctx, ct) =>
        {
            var targets = service.Resolve(ctx.RequireString("device"), DeviceKinds.Light);
            var level = ctx.GetInt("level")!.Value;
            var errors = await service.ForEachAsync(targets, (drv, d) => drv.SetBrightnessAsync(d, level, ct));
            return Report(targets, errors, $"{Names(targets)}: {level}%");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.color", Title = "Colore luce", Category = "smarthome",
            Description = "Imposta il colore di una o più luci RGB, in esadecimale (#RRGGBB). La luminosità resta quella attuale.",
            RequiredPermissions = new[] { P.SmartHomeControl }, AiToolName = "set_light_color",
            Parameters = new[] { Device(), Builtin.Str("color", "Colore #RRGGBB, es. #FF0000 per il rosso", maxLength: 9) },
        }, async (ctx, ct) =>
        {
            if (!Rgb.TryParse(ctx.RequireString("color"), out var rgb)) return ActionResult.Fail("Colore non valido: usa #RRGGBB");
            var targets = service.Resolve(ctx.RequireString("device"), DeviceKinds.Light);
            var errors = await service.ForEachAsync(targets, (drv, d) => drv.SetColorAsync(d, rgb, ct));
            return Report(targets, errors, $"{Names(targets)}: {rgb.Hex}");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.color_temp", Title = "Temperatura del bianco", Category = "smarthome",
            Description = "Imposta il bianco di una o più luci in Kelvin: 2700 caldo, 4000 neutro, 6500 freddo.",
            RequiredPermissions = new[] { P.SmartHomeControl }, AiToolName = "set_light_white_temperature",
            Parameters = new[] { Device(), new ParameterSpec { Name = "kelvin", Kind = ParameterKind.Integer, Required = true, Min = 2500, Max = 6500 } },
        }, async (ctx, ct) =>
        {
            var targets = service.Resolve(ctx.RequireString("device"), DeviceKinds.Light);
            var k = ctx.GetInt("kelvin")!.Value;
            var errors = await service.ForEachAsync(targets, (drv, d) => drv.SetColorTempAsync(d, k, ct));
            return Report(targets, errors, $"{Names(targets)}: {k} K");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.remote_send", Title = "Tasto telecomando", Category = "smarthome",
            Description = "Invia un tasto imparato da un telecomando Broadlink (IR/RF), es. 'TV' + 'Accensione'.",
            RequiredPermissions = new[] { P.SmartHomeControl }, AiToolName = "press_remote_button",
            Parameters = new[]
            {
                Device("Nome del telecomando"), Builtin.Str("button", "Nome del tasto", maxLength: 60),
                new ParameterSpec { Name = "repeat", Kind = ParameterKind.Integer, Min = 1, Max = 20, Default = 1, Description = "Quante volte premere" },
            },
        }, async (ctx, ct) =>
        {
            var d = service.ResolveOne(ctx.RequireString("device"), DeviceKinds.Remote);
            var button = ctx.RequireString("button");
            var repeat = ctx.GetInt("repeat") ?? 1;
            for (var i = 0; i < repeat; i++)
            {
                if (i > 0) await Task.Delay(300, ct);
                await service.SendButtonAsync(d, button, ct);
            }
            return ActionResult.Ok($"{d.Name}: {button}" + (repeat > 1 ? $" ×{repeat}" : ""));
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.remote_learn", Title = "Impara tasto", Category = "smarthome",
            Description = "Mette il Broadlink in ascolto e salva il tasto premuto sul telecomando originale (IR: 30 s; RF: tieni premuto, poi premi di nuovo).",
            RequiredPermissions = new[] { P.SmartHomeControl },
            Parameters = new[]
            {
                Device("Nome del telecomando Broadlink"), Builtin.Str("button", "Nome da dare al tasto", maxLength: 60),
                new ParameterSpec { Name = "signal", Kind = ParameterKind.Enum, EnumValues = new[] { "ir", "rf" }, Default = "ir" },
            },
        }, async (ctx, ct) =>
        {
            var d = service.ResolveOne(ctx.RequireString("device"), DeviceKinds.Remote);
            var b = await service.LearnAsync(d, ctx.RequireString("button"), ctx.GetString("signal") ?? "ir", ct);
            return ActionResult.Ok($"Tasto '{b.Name}' salvato su {d.Name}");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.remote_add_code", Title = "Aggiungi codice tasto", Category = "smarthome",
            Description = "Salva un tasto da un codice Broadlink già noto (base64 o esadecimale), es. esportato da un'altra app.",
            RequiredPermissions = new[] { P.SmartHomeControl },
            Parameters = new[]
            {
                Device("Nome del telecomando Broadlink"), Builtin.Str("button", "Nome del tasto", maxLength: 60),
                Builtin.Str("code", "Codice base64 o esadecimale", maxLength: 8000),
                new ParameterSpec { Name = "signal", Kind = ParameterKind.Enum, EnumValues = new[] { "ir", "rf" }, Default = "ir" },
            },
        }, (ctx, ct) =>
        {
            var d = service.ResolveOne(ctx.RequireString("device"), DeviceKinds.Remote);
            var b = service.SaveButton(d.Id, ctx.RequireString("button"), ctx.RequireString("code"), ctx.GetString("signal") ?? "ir");
            return Task.FromResult(ActionResult.Ok($"Tasto '{b.Name}' salvato su {d.Name}"));
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.remote_delete", Title = "Elimina tasto", Category = "smarthome",
            Description = "Elimina un tasto salvato di un telecomando Broadlink.",
            RequiredPermissions = new[] { P.SmartHomeControl },
            Parameters = new[] { Device("Nome del telecomando Broadlink"), Builtin.Str("button", "Nome del tasto", maxLength: 60) },
        }, (ctx, ct) =>
        {
            var d = service.ResolveOne(ctx.RequireString("device"), DeviceKinds.Remote);
            var button = ctx.RequireString("button");
            return Task.FromResult(service.DeleteButton(d.Id, button) ? ActionResult.Ok($"Tasto '{button}' eliminato") : ActionResult.Fail($"{d.Name} non ha il tasto '{button}'"));
        });
    }
}
