using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Macros;
using PcControlCenter.Core.Security;
using PcControlCenter.Core.Storage;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Phase 2 foundations: local databases, versioned JSON stores, local data registry, macros on the PC.</summary>
public class FoundationTests
{
    private static string TempDir() => Directory.CreateTempSubdirectory("pcc-found-").FullName;

    // ---- LocalDatabase ------------------------------------------------------------------------

    private static readonly DbMigration[] TwoSteps =
    {
        new(1, "CREATE TABLE items (id INTEGER PRIMARY KEY, name TEXT NOT NULL);"),
        new(2, "ALTER TABLE items ADD COLUMN size INTEGER NOT NULL DEFAULT 0;"),
    };

    [Fact]
    public void Database_applies_migrations_in_order_and_only_once()
    {
        var path = Path.Combine(TempDir(), "a.db");
        using (var db = LocalDatabase.Open(path, TwoSteps.Take(1).ToList()))
        {
            Assert.Equal(1, db.Version);
            db.Execute("INSERT INTO items (name) VALUES ($n)", ("$n", "uno"));
        }
        using (var db = LocalDatabase.Open(path, TwoSteps))
        {
            Assert.Equal(2, db.Version);
            Assert.Equal(1L, db.Scalar<long>("SELECT COUNT(*) FROM items WHERE size = 0"));
        }
        using (var db = LocalDatabase.Open(path, TwoSteps)) Assert.Equal(2, db.Version); // reopening changes nothing
    }

    [Fact]
    public void A_failed_migration_leaves_the_previous_version()
    {
        var path = Path.Combine(TempDir(), "b.db");
        LocalDatabase.Open(path, TwoSteps.Take(1).ToList()).Dispose();
        var broken = new[] { TwoSteps[0], new DbMigration(2, "ALTER TABLE items ADD COLUMN x INTEGER; THIS IS NOT SQL;") };
        Assert.ThrowsAny<Exception>(() => LocalDatabase.Open(path, broken));
        using var db = LocalDatabase.Open(path, TwoSteps.Take(1).ToList());
        Assert.Equal(1, db.Version);
        Assert.Equal(0L, db.Scalar<long>("SELECT COUNT(*) FROM pragma_table_info('items') WHERE name = 'x'"));
    }

    [Fact]
    public void A_database_from_a_newer_agent_is_refused_untouched()
    {
        var path = Path.Combine(TempDir(), "c.db");
        LocalDatabase.Open(path, TwoSteps).Dispose();
        var ex = Assert.Throws<InvalidDataException>(() => LocalDatabase.Open(path, TwoSteps.Take(1).ToList()));
        Assert.Contains("newer", ex.Message);
        using var db = LocalDatabase.Open(path, TwoSteps);
        Assert.Equal(2, db.Version);
    }

    [Fact]
    public void Migrations_must_be_numbered_from_one()
    {
        Assert.Throws<ArgumentException>(() => LocalDatabase.Open(Path.Combine(TempDir(), "d.db"), new[] { new DbMigration(2, "SELECT 1;") }));
    }

    [Fact]
    public void Full_text_search_is_available_for_the_indexes()
    {
        var path = Path.Combine(TempDir(), "fts.db");
        using var db = LocalDatabase.Open(path, new[] { new DbMigration(1, "CREATE VIRTUAL TABLE chunks USING fts5(text, tokenize = 'unicode61 remove_diacritics 2');") });
        Assert.True(db.SupportsFts5());
        db.Execute("INSERT INTO chunks (text) VALUES ('Specifiche del progetto ESP32: sensore di umidità'), ('Lista della spesa')");
        Assert.Equal(1L, db.Scalar<long>("SELECT COUNT(*) FROM chunks WHERE chunks MATCH 'umidita'"));
    }

    [Fact]
    public void A_closed_database_can_be_deleted()
    {
        var path = Path.Combine(TempDir(), "e.db");
        LocalDatabase.Open(path, TwoSteps).Dispose();
        Assert.True(LocalDatabase.SizeOnDisk(path) > 0);
        LocalDatabase.DeleteFiles(path);
        Assert.Equal(0, LocalDatabase.SizeOnDisk(path));
    }

    // ---- VersionedJsonFile --------------------------------------------------------------------

    [Fact]
    public void Json_file_upgrades_old_documents_and_keeps_the_original()
    {
        var path = Path.Combine(TempDir(), "w.json");
        File.WriteAllText(path, """{"items":["a"]}"""); // no schemaVersion = version 1
        var file = new VersionedJsonFile(path, 2, new Dictionary<int, Func<JsonObject, JsonObject>>
        {
            [1] = d => { d["list"] = d["items"]!.DeepClone(); d.Remove("items"); return d; },
        });
        var doc = file.Load()!;
        Assert.Equal(2, (int)doc["schemaVersion"]!);
        Assert.Equal("a", doc["list"]![0]!.ToString());
        Assert.True(File.Exists(path + ".v1.bak"));
        Assert.Equal(2, (int)JsonNode.Parse(File.ReadAllText(path))!["schemaVersion"]!);
    }

    [Fact]
    public void Json_file_from_a_newer_agent_is_not_touched()
    {
        var path = Path.Combine(TempDir(), "n.json");
        const string content = """{"schemaVersion":5,"future":true}""";
        File.WriteAllText(path, content);
        Assert.Throws<InvalidDataException>(() => new VersionedJsonFile(path, 1).Load());
        Assert.Equal(content, File.ReadAllText(path));
    }

    [Fact]
    public void Corrupt_json_is_moved_aside_and_treated_as_missing()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "x.json");
        File.WriteAllText(path, "{ not json");
        Assert.Null(new VersionedJsonFile(path, 1).Load());
        Assert.False(File.Exists(path));
        Assert.Single(Directory.GetFiles(dir, "x.json.corrupt-*"));
    }

    [Fact]
    public void Json_file_keeps_one_backup_per_day_and_at_most_seven()
    {
        var dir = TempDir();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var file = new VersionedJsonFile(Path.Combine(dir, "m.json"), 1, time: time);
        for (var day = 0; day < 10; day++)
        {
            file.Save(new JsonObject { ["day"] = day });
            file.Save(new JsonObject { ["day"] = day, ["again"] = true });
            time.Advance(TimeSpan.FromDays(1));
        }
        var backups = Directory.GetFiles(Path.Combine(dir, "backup"), "m-*.json").Select(Path.GetFileName).OrderBy(f => f).ToList();
        Assert.Equal(VersionedJsonFile.BackupsKept, backups.Count);
        Assert.Equal("m-2026-12-04.json", backups[0]);
        file.Delete();
        Assert.Equal(0, file.SizeOnDisk());
    }

    // ---- Macros on the PC ---------------------------------------------------------------------

    private static PcMacro Macro(string id, string name, params ActionDefinition[] steps) => new() { Id = id, Name = name, Steps = steps.ToList() };
    private static ActionDefinition Step(string type, JsonObject? p = null) => new() { Type = type, Parameters = p ?? new JsonObject() };

    [Fact]
    public async Task A_macro_sent_by_the_app_runs_on_the_pc_through_the_engine()
    {
        var h = new TestHost();
        h.Macros.Replace(new[] { Macro("m1", "Gaming Setup", Step("application.launch", O(("application", "discord"))), Step("audio.set_volume", O(("level", 30)))) }, "Telefono");

        var r = await h.Run("macro.run", O(("macro", "gaming setup")), ActionSource.Ai);

        Assert.Equal(ActionStatus.Succeeded, r.Status);
        Assert.StartsWith("Gaming Setup:", r.Message);
        Assert.Equal(2, r.Steps!.Count);
        Assert.Contains(h.Audit.Recent(50), e => e.ActionType == "application.launch" && e.Depth == 2);
    }

    [Fact]
    public async Task A_macro_with_a_risky_step_needs_confirmation()
    {
        var h = new TestHost();
        h.Macros.Replace(new[] { Macro("m1", "Chiudi giochi", Step("application.close", O(("application", "steam")))) }, null);

        var r = await h.Run("macro.run", O(("macro", "Chiudi giochi")), ActionSource.Ai);

        Assert.Equal(ActionStatus.ConfirmationRequired, r.Status);
        Assert.Contains("Chiudi giochi", r.Message);
        var confirmed = await h.Run("macro.run", O(("macro", "Chiudi giochi")), ActionSource.Ai, r.ConfirmationToken);
        Assert.NotEqual(ActionStatus.ConfirmationRequired, confirmed.Status);
    }

    [Fact]
    public async Task A_macro_with_app_only_steps_is_refused_before_running_anything()
    {
        var h = new TestHost();
        h.Macros.Replace(new[] { Macro("m1", "Mista", Step("application.launch", O(("application", "discord"))), Step("dashboard.create_section", O(("name", "x")))) }, null);

        var r = await h.Run("macro.run", O(("macro", "Mista")));

        Assert.Equal(ActionStatus.Failed, r.Status);
        Assert.Contains("dashboard.create_section", r.Message);
        Assert.Empty(h.Apps.Launched);
    }

    [Fact]
    public async Task Unknown_or_ambiguous_macro_names_list_the_macros()
    {
        var h = new TestHost();
        var none = await h.Run("macro.run", O(("macro", "Studio")));
        Assert.Contains("open the app", none.Message);

        h.Macros.Replace(new[] { Macro("a", "Studio mattina"), Macro("b", "Studio sera") }, null);
        var ambiguous = await h.Run("macro.run", O(("macro", "studio")));
        Assert.Equal(ActionStatus.Failed, ambiguous.Status);
        Assert.Contains("Studio mattina", ambiguous.Message);
        Assert.Equal("b", h.Macros.Find("studio sera")!.Id);
        Assert.Equal("a", h.Macros.Find("a")!.Id);
    }

    [Fact]
    public async Task Macro_list_is_read_only_and_available_to_the_ai()
    {
        var h = new TestHost();
        h.Security.AiReadOnly = true;
        h.Macros.Replace(new[] { Macro("a", "Relax", Step("audio.set_volume", O(("level", 20)))) }, null);

        var r = await h.Run("macro.list", source: ActionSource.Ai);

        Assert.Equal(ActionStatus.Succeeded, r.Status);
        Assert.Equal("Relax", r.Data![0]!["name"]!.ToString());
        Assert.Equal(1, (int)r.Data![0]!["steps"]!);
    }

    [Fact]
    public void Macro_list_from_the_app_is_validated()
    {
        var store = PcMacroStore.InMemory();
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { Macro("a", "Uno"), Macro("a", "Due") }, null));
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { Macro("", "Senza id") }, null));
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { Macro("a", "Troppi", Enumerable.Range(0, 51).Select(_ => Step("audio.mute")).ToArray()) }, null));
        Assert.Empty(store.All);
    }

    [Fact]
    public void Macros_survive_a_restart_and_can_be_deleted()
    {
        var path = Path.Combine(TempDir(), "macros", "macros.json");
        new PcMacroStore(path).Replace(new[] { Macro("a", "Relax", Step("audio.set_volume", O(("level", 20)))) }, "Tablet");

        var reopened = new PcMacroStore(path);
        Assert.Equal("Relax", reopened.All.Single().Name);
        Assert.Equal("Tablet", reopened.Current.FromDevice);
        Assert.Equal(20, (int)reopened.All.Single().Steps[0].Parameters["level"]!);

        var registry = new LocalDataRegistry();
        registry.Register(reopened);
        Assert.True(registry.List().Single().SizeBytes > 0);
        Assert.True(registry.Clear("macros"));
        Assert.Empty(reopened.All);
        Assert.Empty(new PcMacroStore(path).All);
        Assert.False(registry.Clear("nothing"));
    }

    [Fact]
    public void New_permissions_all_have_a_description()
    {
        var all = typeof(Permissions).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetValue(null)!).ToList();
        foreach (var p in all) Assert.True(Permissions.Descriptions.ContainsKey(p), $"Permission '{p}' has no description");
    }
}
