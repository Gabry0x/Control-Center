namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Smart home: Magic Home, TP-Link Tapo, Broadlink and Smart Life/Tuya on the local network. Devices are named in
/// the app (Casa smart); actions take a device name, id or room ("tutte le luci" for every light).
/// </summary>
public sealed class SmartHomePlugin(SmartHomeService service) : BuiltinPlugin
{
    protected override string Id => "com.pcc.smarthome";
    protected override string Name => "Casa smart";
    protected override string Description => "Luci, prese e telecomandi IR/RF (Magic Home, TP-Link Tapo, Broadlink in rete locale; Smart Life/Tuya in rete locale o via account) e tutti i dispositivi e scenari dell'account Smart Life.";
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
            var query = ctx.RequireString("device");
            bool? on = ctx.Parameters["on"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
            IReadOnlyList<SmartDevice> found;
            try { found = service.Resolve(query); }
            catch (SmartHomeException) when (on is not null && service.SmartLifeLinked)
            {
                // Not a local device: it may be in the Smart Life account (off the LAN, or never synced).
                var name = await service.SmartLifePowerAsync(null, query, on.Value, ct);
                return ActionResult.Ok($"{name}: {(on.Value ? "acceso" : "spento")} (via Smart Life)");
            }
            var targets = found.Where(d => d.Kind != DeviceKinds.Remote).ToList();
            if (targets.Count == 0) return ActionResult.Fail("I telecomandi non si accendono: usa i loro tasti");
            if (on is null && targets.Count > 1) on = false; // a group without a target state: switch everything off
            if (on is null)
            {
                // Toggle: the current state comes from the LAN or, for Smart Life, from the account.
                var st = await service.StateAsync(targets[0], ct);
                if (!st.Online) return ActionResult.Fail($"{targets[0].Name}: {st.Error}");
                on = st.On != true;
            }
            var target = on.Value;
            // Smart Life devices that don't answer on the LAN (other network, new IP, local key changed…) get the same
            // command through the account.
            var errors = await service.ControlAsync(targets, (drv, d, t) => drv.SetPowerAsync(d, target, t),
                (thing, spec) => SmartLifeLights.Power(thing, spec, target), ct);
            return Report(targets, errors, $"{Names(targets)}: {(target ? "acceso" : "spento")}");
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
            var errors = await service.ControlAsync(targets, (drv, d, t) => drv.SetBrightnessAsync(d, level, t),
                (thing, spec) => SmartLifeLights.Brightness(thing, spec, level), ct);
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
            var errors = await service.ControlAsync(targets, (drv, d, t) => drv.SetColorAsync(d, rgb, t),
                (thing, spec) => SmartLifeLights.Color(thing, spec, rgb), ct);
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
            var errors = await service.ControlAsync(targets, (drv, d, t) => drv.SetColorTempAsync(d, k, t),
                (thing, spec) => SmartLifeLights.ColorTemp(thing, spec, k), ct);
            return Report(targets, errors, $"{Names(targets)}: {k} K");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.smartlife_status", Title = "Stato Smart Life", Category = "smarthome", ReadOnly = true,
            Description = "Tutti i dispositivi dell'account Smart Life (anche termostati, sensori, tapparelle, condizionatori e quelli fuori dalla rete locale) con i valori attuali leggibili: temperatura, umidità, acceso/spento, modalità. Con un solo dispositivo dice anche cosa si può impostare.",
            RequiredPermissions = new[] { P.SmartHomeRead }, AiToolName = "read_smart_life",
            Parameters = new[] { Builtin.Str("device", "Nome (o parte del nome) del dispositivo; vuoto = tutti", required: false, maxLength: 80) },
        }, async (ctx, ct) =>
        {
            var list = await service.SmartLifeOverviewAsync(ctx.GetString("device"), ct);
            return ActionResult.Ok($"{list.Count} dispositivo/i Smart Life", list);
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.smartlife_set", Title = "Imposta Smart Life", Category = "smarthome",
            Description = "Imposta un valore di un dispositivo Smart Life per codice (vedi 'settable' di read_smart_life), in unità leggibili: es. temp_set 21.5, mode manual, switch true.",
            RequiredPermissions = new[] { P.SmartHomeControl }, AiToolName = "set_smart_life_value",
            Parameters = new[]
            {
                Builtin.Str("device", "Nome del dispositivo Smart Life", maxLength: 80),
                Builtin.Str("code", "Codice del valore, es. temp_set, mode, switch", maxLength: 60),
                Builtin.Str("value", "Valore: numero (21.5), true/false o una delle opzioni", maxLength: 120),
            },
        }, async (ctx, ct) => ActionResult.Ok(await service.SmartLifeSetAsync(ctx.RequireString("device"), ctx.RequireString("code"),
            System.Text.Json.Nodes.JsonValue.Create(ctx.RequireString("value")), ct)));

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.smartlife_scenes", Title = "Scenari Smart Life", Category = "smarthome", ReadOnly = true,
            Description = "Scenari 'Tocca per eseguire' dell'app Smart Life.",
            RequiredPermissions = new[] { P.SmartHomeRead }, AiToolName = "list_smart_life_scenes",
            Parameters = Array.Empty<ParameterSpec>(),
        }, async (ctx, ct) =>
        {
            var scenes = await service.SmartLifeScenesAsync(ct);
            return ActionResult.Ok(scenes.Count == 0 ? "Nessuno scenario" : string.Join(", ", scenes.Select(x => x.Name)),
                new System.Text.Json.Nodes.JsonArray(scenes.Select(x => (System.Text.Json.Nodes.JsonNode)x.Name).ToArray()));
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "smarthome.smartlife_scene", Title = "Avvia scenario Smart Life", Category = "smarthome",
            Description = "Avvia uno scenario 'Tocca per eseguire' di Smart Life per nome, es. 'Buonanotte'.",
            RequiredPermissions = new[] { P.SmartHomeControl }, AiToolName = "run_smart_life_scene",
            Parameters = new[] { Builtin.Str("scene", "Nome dello scenario", maxLength: 80) },
        }, async (ctx, ct) => ActionResult.Ok($"Scenario {await service.RunSmartLifeSceneAsync(ctx.RequireString("scene"), ct)} avviato"));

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
