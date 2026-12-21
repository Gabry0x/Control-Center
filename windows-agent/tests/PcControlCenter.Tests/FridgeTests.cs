using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Fridge;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.Fridge;

namespace PcControlCenter.Tests;

/// <summary>Fridge expiry dates: list, voice commands, removal, notification text, product names by barcode. Invented data only.</summary>
public class FridgeTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pcc-fridge-").FullName;

    // Monday 21 December 2026, 10:00 local (UTC+1).
    private static FakeTimeProvider Clock()
    {
        var t = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
        t.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("it", TimeSpan.FromHours(1), "it", "it"));
        return t;
    }

    private FridgeStore Store(FakeTimeProvider? time = null) => new(() => _dir, time ?? Clock());

    private static async Task<ActionResult> Run(FridgePlugin plugin, string tool, JsonObject args)
    {
        var h = plugin.CreateHandlers().Single(x => x.Descriptor.AiToolName == tool);
        return await h.ExecuteAsync(new ActionExecutionContext
        {
            Action = new ActionDefinition { Type = h.Descriptor.Type, Parameters = args }, Source = ActionSource.Ai, Dispatcher = null!, CorrelationId = "t",
        }, default);
    }

    [Fact]
    public void Foods_are_kept_in_the_memory_folder_soonest_first()
    {
        var store = Store();
        store.Add("Yogurt bianco", "2026-12-26");
        store.Add("Latte intero", "2026-12-22", barcode: "8001234567890");
        store.Add("Biscotti", "2027-03-31", "preferibilmente entro");
        Assert.True(File.Exists(Path.Combine(_dir, "frigo", "frigo.json")));

        var again = Store(); // another PC / after Drive synchronised
        var all = again.All();
        Assert.Equal(new[] { "Latte intero", "Yogurt bianco", "Biscotti" }, all.Select(e => e.Item.Name));
        Assert.Equal(1, all[0].DaysLeft);
        Assert.Equal(FridgeStore.BestBefore, all[2].Item.Kind);
        Assert.Equal("8001234567890", all[0].Item.Barcode);
        Assert.Equal("scade domani", FridgeStore.When(all[0], again.Today));
        Assert.Equal("scade sabato 26 dicembre", FridgeStore.When(all[1], again.Today));
        Assert.Equal("scade il 31 marzo 2027", FridgeStore.When(all[2], again.Today));
        Assert.Throws<ArgumentException>(() => store.Add("Latte", "28/12"));
        Assert.Throws<ArgumentException>(() => store.Add("", "2026-12-28"));
    }

    [Fact]
    public void Find_matches_plurals_articles_and_brands()
    {
        var store = Store();
        store.Add("Latte intero Granarolo", "2026-12-24");
        store.Add("Uova bio", "2026-12-30");
        store.Add("Mozzarella", "2026-12-23");
        Assert.Equal("Latte intero Granarolo", store.Find("il latte").Single().Item.Name);
        Assert.Equal("Uova bio", store.Find("le uova").Single().Item.Name);
        Assert.Equal("Uova bio", store.Find("uovo").Single().Item.Name);
        Assert.Equal("Mozzarella", store.Find("mozzarelle").Single().Item.Name);
        Assert.Empty(store.Find("prosciutto"));
    }

    [Fact]
    public async Task Aurora_lists_adds_and_removes_without_asking()
    {
        var store = Store();
        var plugin = new FridgePlugin(store);
        Assert.All(plugin.CreateHandlers(), h => Assert.Equal(RiskLevel.Safe, h.Descriptor.Risk));

        var empty = await Run(plugin, "list_fridge", new JsonObject());
        Assert.Contains("Non ho scadenze", empty.Message);

        Assert.Equal(ActionStatus.Succeeded, (await Run(plugin, "add_fridge_item", new JsonObject { ["name"] = "Mozzarella", ["expires"] = "2026-12-23" })).Status);
        await Run(plugin, "add_fridge_item", new JsonObject { ["name"] = "Latte", ["expires"] = "2026-12-22" });
        await Run(plugin, "add_fridge_item", new JsonObject { ["name"] = "Latte", ["expires"] = "2027-01-04" });
        await Run(plugin, "add_fridge_item", new JsonObject { ["name"] = "Prosciutto", ["expires"] = "2026-12-20" });
        Assert.Equal(ActionStatus.Failed, (await Run(plugin, "add_fridge_item", new JsonObject { ["name"] = "Pane", ["expires"] = "domani" })).Status);

        var list = await Run(plugin, "list_fridge", new JsonObject());
        Assert.StartsWith("Attenzione, Prosciutto è scaduto ieri.", list.Message);
        Assert.Contains("Poi scade prima Latte, domani.", list.Message);
        Assert.Equal(4, list.Data!["items"]!.AsArray().Count);
        var soon = await Run(plugin, "list_fridge", new JsonObject { ["within_days"] = 1 });
        Assert.Equal(2, soon.Data!["items"]!.AsArray().Count);

        // Two packages of milk: the one that expires first goes.
        var removed = await Run(plugin, "remove_fridge_item", new JsonObject { ["item"] = "latte" });
        Assert.Equal(ActionStatus.Succeeded, removed.Status);
        Assert.Contains("Ne resta un altro, scade il 4 gennaio 2027", removed.Message);
        Assert.Equal("2027-01-04", store.Find("latte").Single().Item.Expires);
        var missing = await Run(plugin, "remove_fridge_item", new JsonObject { ["item"] = "burro" });
        Assert.Equal(ActionStatus.Failed, missing.Status);
        Assert.Contains("nella lista del frigo", missing.Message);
    }

    [Fact]
    public void Notification_names_what_is_about_to_expire()
    {
        var store = Store();
        Assert.Null(store.Alert(2));
        store.Add("Panna", "2027-02-01");
        Assert.Null(store.Alert(2));
        store.Add("Ricotta", "2026-12-21");
        var one = store.Alert(2)!.Value;
        Assert.Equal("Frigo: Ricotta scade oggi", one.Title);
        store.Add("Yogurt", "2026-12-23");
        var two = store.Alert(2)!.Value;
        Assert.Equal("Frigo: 2 cose in scadenza", two.Title);
        Assert.Equal("Ricotta scade oggi\nYogurt scade mercoledì 23 dicembre", two.Body);
        Assert.Single(store.Alert(0)!.Value.Title.Split(':')[1..]);
    }

    [Theory]
    [InlineData("cosa scade prima?", null)]
    [InlineData("Aurora, cosa scadrà prima nel frigo?", null)]
    [InlineData("cosa c'è nel frigo", null)]
    [InlineData("cosa sta per scadere?", "3")]
    [InlineData("cosa scade oggi", "0")]
    [InlineData("dimmi le scadenze del frigo", null)]
    public void Fridge_questions_are_answered_without_the_ai(string text, string? days)
    {
        var plan = IntentRouter.Route(text);
        Assert.Equal(IntentKind.FridgeList, plan?.Kind);
        Assert.Equal("list_fridge", plan!.Steps.Single().Tool);
        Assert.Equal(days, plan.Steps[0].Args["within_days"]?.ToString());
    }

    [Theory]
    [InlineData("ho finito il latte", "latte", true)]
    [InlineData("abbiamo finito le uova", "uova", true)]
    [InlineData("il latte è finito", "latte", true)]
    [InlineData("le mozzarelle sono finite", "mozzarelle", true)]
    [InlineData("non c'è più lo yogurt", "yogurt", true)]
    [InlineData("ho buttato il prosciutto", "prosciutto", true)]
    [InlineData("togli la ricotta dal frigo", "ricotta", false)]
    [InlineData("ho finito il latte nel frigo", "latte", false)]
    public void Finished_food_is_removed_locally(string text, string item, bool aiIfMissing)
    {
        var plan = IntentRouter.Route(text);
        Assert.Equal(IntentKind.FridgeRemove, plan?.Kind);
        Assert.Equal(item, plan!.Steps.Single().Args["item"]!.ToString());
        Assert.Equal(aiIfMissing, plan.AiIfNotFound);
    }

    [Theory]
    [InlineData("ho finito il capitolo della tesi")]
    [InlineData("ho finito di lavorare")]
    [InlineData("accendi la luce del frigo")]
    public void Other_requests_are_not_mistaken_for_the_fridge(string text)
    {
        Assert.NotEqual(IntentKind.FridgeRemove, IntentRouter.Route(text)?.Kind);
        Assert.NotEqual(IntentKind.FridgeList, IntentRouter.Route(text)?.Kind);
    }

    [Theory]
    [InlineData("ho messo in frigo la mozzarella, scade il 28", "add_fridge_item")]
    [InlineData("cosa scade questa settimana nel frigo?", "list_fridge")]
    [InlineData("ho buttato via lo yogurt scaduto", "remove_fridge_item")]
    public void Fridge_tools_are_offered_for_food_requests(string request, string tool)
    {
        var host = new TestHost();
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        Assert.Contains(ToolSelector.Select(all, request, Array.Empty<string>()), t => t.Name == tool);
    }

    private sealed class FakeOff : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++;
            Assert.StartsWith(OpenFoodFactsLookup.Endpoint, r.RequestUri!.ToString());
            var body = r.RequestUri.AbsolutePath.Contains("8000000000001")
                ? """{"status":1,"product":{"product_name_it":"Latte intero","brands":"Latteria Finta, Altro","quantity":"1 l"}}"""
                : """{"status":0,"status_verbose":"product not found"}""";
            var code = r.RequestUri.AbsolutePath.Contains("8000000000001") ? HttpStatusCode.OK : HttpStatusCode.NotFound;
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Product_names_come_from_the_barcode_once()
    {
        var off = new FakeOff();
        var cache = Path.Combine(_dir, "products.json");
        var lookup = new OpenFoodFactsLookup(off, cache);
        var p = await lookup.FindAsync("8000000000001");
        Assert.Equal("Latte intero Latteria Finta", p!.Display);
        Assert.Equal("1 l", p.Quantity);
        Assert.Null(await lookup.FindAsync("8000000000002"));
        Assert.Null(await lookup.FindAsync("abc"));
        await lookup.FindAsync("8000000000001");
        await lookup.FindAsync("8000000000002");
        Assert.Equal(2, off.Calls);
        var reopened = new OpenFoodFactsLookup(off, cache);
        Assert.Equal("Latte intero", (await reopened.FindAsync("8000000000001"))!.Name);
        Assert.Equal(2, off.Calls);
    }
}
