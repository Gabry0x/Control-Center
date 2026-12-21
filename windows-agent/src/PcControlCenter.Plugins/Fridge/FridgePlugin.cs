using PcControlCenter.Core.Fridge;

namespace PcControlCenter.Plugins.Fridge;

/// <summary>
/// "Frigo": the expiry dates of the food in the fridge. Foods are added by scanning the package in the app (barcode +
/// date read on the phone) or by voice, listed soonest first ("cosa scade prima?") and removed when the user says they
/// are finished ("ho finito il latte"). No confirmation: the list only concerns the user and a wrong removal is re-added
/// in a second. A notification on the phone warns of what is about to expire.
/// </summary>
public sealed class FridgePlugin(FridgeStore store) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.fridge";
    public const int Spoken = 5;
    public FridgeStore Store => store;

    protected override string Id => PluginId;
    protected override string Name => "Frigo";
    protected override string Description => "Expiry dates of the food in your fridge: scan a package, ask what expires first, get a notification before it does.";
    protected override string Icon => "kitchen";
    protected override string[] RequestedPermissions => new[] { P.Fridge };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "fridge.list", Title = "Fridge expiry dates", Category = "fridge", ReadOnly = true,
            Description = "Foods in the fridge with their expiry date, the one that expires first at the top. within_days limits to what expires soon.",
            RequiredPermissions = new[] { P.Fridge }, AiToolName = "list_fridge",
            Parameters = new[] { new ParameterSpec { Name = "within_days", Kind = ParameterKind.Integer, Min = 0, Max = 365, Description = "Only what expires within these days (0 = today)" } },
        }, ctx =>
        {
            var today = store.Today;
            var within = ctx.GetInt("within_days");
            var list = within is int w ? store.Expiring(w) : store.All();
            var data = new JsonArray(list.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.Item.Id, ["name"] = e.Item.Name, ["expires"] = e.Item.Expires, ["kind"] = e.Item.Kind,
                ["days_left"] = e.DaysLeft, ["when"] = FridgeStore.When(e, today),
            }).ToArray());
            return ActionResult.Ok(Summary(list, today, within is not null, store.All().Count), new JsonObject { ["items"] = data });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "fridge.add", Title = "Add food to the fridge list", Category = "fridge",
            Description = "Adds a food with its expiry date (YYYY-MM-DD). kind: scadenza (\"da consumarsi entro\", default) or tmc (\"preferibilmente entro\").",
            RequiredPermissions = new[] { P.Fridge }, AiToolName = "add_fridge_item",
            Parameters = new[]
            {
                Builtin.Str("name", "Food, short (e.g. \"latte\", \"mozzarella\")", maxLength: 80),
                Builtin.Str("expires", "Expiry date YYYY-MM-DD", maxLength: 10),
                new ParameterSpec { Name = "kind", Kind = ParameterKind.Enum, EnumValues = new[] { FridgeStore.UseBy, FridgeStore.BestBefore } },
            },
        }, ctx =>
        {
            FridgeItem item;
            try { item = store.Add(ctx.RequireString("name"), ctx.RequireString("expires"), ctx.GetString("kind")); }
            catch (ArgumentException e) { return ActionResult.Fail(e.Message); }
            var entry = store.All().First(e => e.Item.Id == item.Id);
            return ActionResult.Ok($"Segnato: {FridgeStore.Describe(entry, store.Today)}", new JsonObject { ["id"] = item.Id });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "fridge.remove", Title = "Remove finished food", Category = "fridge",
            Description = "Removes a food that is finished or thrown away (\"ho finito il latte\"). With more packages of the same food it removes the one expiring first; all=true removes every one.",
            RequiredPermissions = new[] { P.Fridge }, AiToolName = "remove_fridge_item",
            Parameters = new[]
            {
                Builtin.Str("item", "Food name words (or id)", maxLength: 80),
                new ParameterSpec { Name = "all", Kind = ParameterKind.Boolean, Description = "Every package with that name" },
            },
        }, ctx =>
        {
            var query = ctx.RequireString("item");
            var hits = store.Find(query);
            if (hits.Count == 0) return ActionResult.Fail($"Non trovo «{query}» nella lista del frigo");
            var all = ctx.GetBool("all");
            var gone = all ? hits : hits.Take(1).ToList();
            foreach (var e in gone) store.Remove(e.Item.Id);
            var left = hits.Count - gone.Count;
            var what = gone.Count == 1 ? $"Tolto {gone[0].Item.Name} dalle scadenze" : $"Tolti {gone.Count} «{gone[0].Item.Name}» dalle scadenze";
            return ActionResult.Ok(what + (left > 0 ? $". Ne resta {(left == 1 ? "un altro" : left + " altri")}, {FridgeStore.When(hits[gone.Count], store.Today)}" : ""),
                new JsonObject { ["removed"] = gone.Count, ["left"] = left });
        });
    }

    /// <summary>The spoken answer: "Scade prima il latte, domani. Poi: yogurt scade venerdì 26 dicembre; mozzarella scade il 2 gennaio."</summary>
    public static string Summary(IReadOnlyList<FridgeEntry> list, DateOnly today, bool limited, int total)
    {
        if (list.Count == 0)
            return total == 0 ? "Non ho scadenze segnate: scansiona una confezione dall'app o dimmi cosa hai messo in frigo."
                : "Niente in scadenza a breve.";
        var expired = list.Where(e => e.DaysLeft < 0).ToList();
        var parts = new List<string>();
        if (expired.Count > 0)
            parts.Add((expired.Count == 1 ? "Attenzione, " : $"Attenzione, {expired.Count} cose sono già scadute: ") + string.Join("; ", expired.Take(Spoken).Select(e => FridgeStore.Describe(e, today))) + ".");
        var next = list.Where(e => e.DaysLeft >= 0).ToList();
        if (next.Count > 0)
        {
            var first = next[0];
            parts.Add($"{(expired.Count > 0 ? "Poi s" : "S")}cade prima {first.Item.Name}, {FridgeStore.When(first, today).Replace("scade ", "")}.");
            var rest = next.Skip(1).Take(Math.Max(0, Spoken - 1)).ToList();
            if (rest.Count > 0) parts.Add("Dopo: " + string.Join("; ", rest.Select(e => FridgeStore.Describe(e, today))) + ".");
            var more = next.Count - 1 - rest.Count;
            if (more > 0) parts.Add($"E altre {more} cose più avanti.");
        }
        return string.Join(" ", parts);
    }
}
