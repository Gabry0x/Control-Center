using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>Aurora's look for the Obsidian graph: written in ".obsidian" without undoing the user's choices.</summary>
public class ObsidianStyleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aurora-obsidian-" + Guid.NewGuid().ToString("N"));
    private string Vault => Path.Combine(_dir, ".obsidian");
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private void Write(string name, string text) { Directory.CreateDirectory(Vault); File.WriteAllText(Path.Combine(Vault, name), text); }
    private JsonNode Read(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Vault, name)))!;
    private bool Apply(bool open = false) => ObsidianStyle.Apply(_dir, () => open);

    [Fact]
    public void Nothing_happens_without_a_vault_or_while_obsidian_is_open()
    {
        Directory.CreateDirectory(_dir);
        Assert.False(Apply());
        Assert.False(Directory.Exists(Vault));
        Directory.CreateDirectory(Vault);
        Assert.False(Apply(open: true));
        Assert.Empty(Directory.GetFileSystemEntries(Vault));
    }

    [Fact]
    public void A_new_vault_gets_colours_forces_and_the_snippet()
    {
        Directory.CreateDirectory(Vault);
        Assert.True(Apply());

        Assert.Equal(7, Read("graph.json")["colorGroups"]!.AsArray().Count);
        Assert.Equal(140, (double)Read("graph.json")["linkDistance"]!);
        Assert.Equal("aurora", (string)Read("appearance.json")["enabledCssSnippets"]![0]!);
        Assert.Equal("obsidian", (string)Read("appearance.json")["theme"]!);
        Assert.Contains(".graph-view.color-fill", File.ReadAllText(Path.Combine(Vault, "snippets", "aurora.css")));
        Assert.DoesNotContain(Directory.GetFiles(Vault), f => f.Contains(ObsidianStyle.BackupSuffix));
    }

    [Fact]
    public void What_the_user_chose_is_kept_and_the_files_are_backed_up()
    {
        var graph = """{"linkDistance":300,"repelStrength":10,"search":"tag:#x","colorGroups":[{"query":"file:profilo","color":{"a":1,"rgb":1}}],"showArrow":true}""";
        var look = """{"theme":"moonstone","accentColor":"#ff0000","enabledCssSnippets":["mio"],"baseFontSize":18}""";
        Write("graph.json", graph);
        Write("appearance.json", look);

        Assert.True(Apply());

        var g = Read("graph.json");
        Assert.Equal(300, (double)g["linkDistance"]!);
        Assert.Equal(12, (double)g["repelStrength"]!); // was Obsidian's default
        Assert.Equal("tag:#x", (string)g["search"]!);
        Assert.True((bool)g["showArrow"]!);
        Assert.Equal(1, (int)g["colorGroups"]![0]!["color"]!["rgb"]!);
        Assert.Equal(7, g["colorGroups"]!.AsArray().Count);
        var a = Read("appearance.json");
        Assert.Equal("moonstone", (string)a["theme"]!);
        Assert.Equal("#ff0000", (string)a["accentColor"]!);
        Assert.Equal(new[] { "mio", "aurora" }, a["enabledCssSnippets"]!.AsArray().Select(x => (string)x!));
        Assert.Equal(18, (int)a["baseFontSize"]!);
        Assert.Equal(graph, File.ReadAllText(Path.Combine(Vault, "graph.prima-di-aurora.json")));
        Assert.Equal(look, File.ReadAllText(Path.Combine(Vault, "appearance.prima-di-aurora.json")));
    }

    [Fact]
    public void It_is_done_once_so_later_changes_stay()
    {
        Directory.CreateDirectory(Vault);
        Assert.True(Apply());
        Write("appearance.json", "{}");
        Assert.False(Apply());
        Assert.Equal("{}", File.ReadAllText(Path.Combine(Vault, "appearance.json")));
    }

    [Fact]
    public void A_file_that_cannot_be_read_leaves_everything_as_it_is()
    {
        Write("appearance.json", "{ rotto");
        Assert.False(Apply());
        Assert.Equal("{ rotto", File.ReadAllText(Path.Combine(Vault, "appearance.json")));
        Assert.Single(Directory.GetFileSystemEntries(Vault));
    }
}
