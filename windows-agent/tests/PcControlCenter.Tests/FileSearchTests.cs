using System.IO.Compression;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.FileSearch;
using PcControlCenter.Core.Storage;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Phase 5: file search — authorised folders only, local index (names and text), confirmed changes, undo. Only invented files.</summary>
public class FileSearchTests
{
    /// <summary>A fake "Documenti" with a few invented files, plus folders that must never be indexed.</summary>
    private static string MakeDocs()
    {
        var root = Directory.CreateTempSubdirectory("pcc-docs-").FullName;
        var docs = Directory.CreateDirectory(Path.Combine(root, "Documenti")).FullName;
        Directory.CreateDirectory(Path.Combine(docs, "Casa"));
        File.WriteAllText(Path.Combine(docs, "Casa", "Bolletta_luce_dic.txt"), "Fornitura energia elettrica. Periodo di fatturazione: dicembre. Totale 64,20 euro.");
        File.WriteAllText(Path.Combine(docs, "Casa", "spese-casa.csv"), "voce;importo\nacqua;20\ngas;80\n");
        File.WriteAllText(Path.Combine(docs, "appunti.md"), "# Idee\nComprare un saldatore nuovo per il laboratorio");
        Docx(Path.Combine(docs, "Contratto affitto.docx"), "Il conduttore si impegna a pagare il canone mensile entro il giorno cinque.");
        Directory.CreateDirectory(Path.Combine(docs, "node_modules", "pkg"));
        File.WriteAllText(Path.Combine(docs, "node_modules", "pkg", "bolletta.js"), "bolletta");
        Directory.CreateDirectory(Path.Combine(docs, ".git"));
        File.WriteAllText(Path.Combine(docs, ".git", "bolletta.txt"), "bolletta");
        File.WriteAllText(Path.Combine(root, "fuori-bolletta.txt"), "bolletta fuori dalla cartella autorizzata");
        return docs;
    }

    private static void Docx(string path, string text)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
        w.Write($"""<?xml version="1.0"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:body></w:document>""");
    }

    private static (TestHost Host, FileSearchService S, SearchFolder Docs) Setup(bool allowChanges = false)
    {
        var host = new TestHost();
        var s = host.FileSearch!;
        var docs = s.Folders.Add(MakeDocs());
        if (allowChanges) s.SetOptions(s.Folders.Options with { AllowChanges = true });
        s.Scan(docs);
        return (host, s, docs);
    }

    [Fact]
    public void Only_folders_not_drives_or_system_places_can_be_authorised()
    {
        var store = new SearchFolderStore(Path.Combine(Directory.CreateTempSubdirectory().FullName, "f.json"));
        Assert.Throws<ArgumentException>(() => store.Add(Path.GetPathRoot(Path.GetTempPath())!));
        Assert.Throws<ArgumentException>(() => store.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.Throws<ArgumentException>(() => store.Add("relative/path"));
        var docs = MakeDocs();
        var f = store.Add(docs);
        Assert.Equal("Documenti", f.Name);
        Assert.Throws<ArgumentException>(() => store.Add(Path.Combine(docs, "Casa"))); // already inside
        Assert.Equal(f.Id, store.Add(docs + Path.DirectorySeparatorChar).Id); // same folder again
        Assert.Null(store.ResolvePlace("Documenti/../.."));
        Assert.Null(store.ResolvePlace("Altro/Casa"));
        Assert.Equal(Path.Combine(docs, "Casa", "2026"), store.ResolvePlace("Documenti › Casa › 2026")!.Value.FullPath);
        Assert.False(store.Options.AllowChanges); // changes start off
    }

    [Fact]
    public void Index_finds_by_name_and_by_text_only_inside_the_authorised_folder()
    {
        var (_, s, docs) = Setup();
        Assert.Equal(4, s.Index.Count(docs.Id)); // node_modules, .git and the file outside are not indexed
        var byName = s.Index.Search("cercami la bolletta della luce");
        var hit = Assert.Single(byName);
        Assert.Equal("Bolletta_luce_dic.txt", hit.File.Name);
        Assert.True(hit.InName);

        var byText = Assert.Single(s.Index.Search("canone mensile"));
        Assert.Equal("Contratto affitto.docx", byText.File.Name);
        Assert.True(byText.InText);
        Assert.Contains("«canone»", byText.Snippet);

        Assert.Single(s.Index.Search("fatturazione dicembre")); // text of the bill
        Assert.Single(s.Index.Search("saldat")); // prefix
        Assert.Empty(s.Index.Search("bolletta", kind: "immagini"));
        Assert.Single(s.Index.Search("spese", kind: "fogli"));
        Assert.Equal("Documenti › Casa", FileSearchService.Place(docs, hit.File));
    }

    [Fact]
    public void Rescan_follows_changes_and_reading_text_can_be_turned_off()
    {
        var (_, s, docs) = Setup();
        File.WriteAllText(Path.Combine(docs.Path, "nuovo preventivo.txt"), "preventivo caldaia");
        File.Delete(Path.Combine(docs.Path, "appunti.md"));
        s.Scan(docs);
        Assert.Single(s.Index.Search("preventivo caldaia"));
        Assert.Empty(s.Index.Search("saldatore"));
        Assert.Equal(FolderIndexState.Ready, s.Status(docs.Id).State);

        s.SetOptions(s.Folders.Options with { ReadContents = false });
        s.Scan(docs);
        Assert.Empty(s.Index.Search("canone mensile"));
        Assert.Single(s.Index.Search("contratto affitto")); // still found by name
    }

    [Fact]
    public async Task Aurora_gets_names_and_places_but_never_the_text()
    {
        var (host, _, _) = Setup();
        var r = await host.Run("files.search", O(("query", "canone mensile")), ActionSource.Ai);
        Assert.Equal(ActionStatus.Succeeded, r.Status);
        var item = Assert.Single(r.Data!.AsArray())!.AsObject();
        Assert.Equal("Contratto affitto.docx", item["name"]!.ToString());
        Assert.Equal("Documenti", item["place"]!.ToString());
        Assert.Equal("text", item["foundIn"]!.ToString());
        Assert.DoesNotContain("canone", r.Data.ToJsonString());
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), r.Data.ToJsonString());

        var open = await host.Run("files.open_found", O(("id", item["id"]!.GetValue<long>())), ActionSource.Ai);
        Assert.Equal(ActionStatus.Succeeded, open.Status);
        Assert.EndsWith("Contratto affitto.docx", Assert.Single(host.Shell.Opened));
    }

    [Fact]
    public async Task Without_authorised_folders_search_says_how_to_add_one()
    {
        var host = new TestHost();
        var r = await host.Run("files.search", O(("query", "bolletta")), ActionSource.Ai);
        Assert.Equal(ActionStatus.Failed, r.Status);
        Assert.Contains("Nessuna cartella autorizzata", r.Message);
    }

    [Fact]
    public async Task Changes_are_refused_until_the_user_turns_them_on()
    {
        var (host, s, _) = Setup();
        var id = s.Index.Search("bolletta luce")[0].File.Id;
        var ask = await host.Run("files.recycle", O(("id", id)));
        Assert.Equal(ActionStatus.ConfirmationRequired, ask.Status);
        var r = await host.Run("files.recycle", O(("id", id)), token: ask.ConfirmationToken);
        Assert.Equal(ActionStatus.Denied, r.Status);
        Assert.Contains("spente", r.Message);
        Assert.Empty(host.Recycle.Recycled);
    }

    [Fact]
    public async Task Move_always_asks_confirmation_naming_file_and_places_then_can_be_undone()
    {
        var (host, s, docs) = Setup(allowChanges: true);
        var id = s.Index.Search("bolletta luce")[0].File.Id;
        var ask = await host.Run("files.move", O(("id", id), ("to", "Documenti/Casa/2026")));
        Assert.Equal(ActionStatus.ConfirmationRequired, ask.Status);
        Assert.Contains("«Bolletta_luce_dic.txt» da Documenti › Casa a Documenti › Casa › 2026", ask.Message);
        Assert.True(File.Exists(Path.Combine(docs.Path, "Casa", "Bolletta_luce_dic.txt")));

        var done = await host.Run("files.move", O(("id", id), ("to", "Documenti/Casa/2026")), token: ask.ConfirmationToken);
        Assert.Equal(ActionStatus.Succeeded, done.Status);
        Assert.True(File.Exists(Path.Combine(docs.Path, "Casa", "2026", "Bolletta_luce_dic.txt")));
        var moved = Assert.Single(s.Index.Search("bolletta luce"));
        Assert.Equal("Documenti › Casa › 2026", FileSearchService.Place(docs, moved.File));
        Assert.DoesNotContain(host.Audit.Recent(1000), e => System.Text.Json.JsonSerializer.Serialize(e).Contains(docs.Path, StringComparison.Ordinal));

        var undoAsk = await host.Run("files.undo", new JsonObject(), ActionSource.Ai);
        Assert.Equal(ActionStatus.ConfirmationRequired, undoAsk.Status);
        var undo = await host.Run("files.undo", new JsonObject(), ActionSource.Ai, undoAsk.ConfirmationToken);
        Assert.Equal(ActionStatus.Succeeded, undo.Status);
        Assert.True(File.Exists(Path.Combine(docs.Path, "Casa", "Bolletta_luce_dic.txt")));
    }

    [Fact]
    public async Task Rename_keeps_the_extension_and_never_overwrites()
    {
        var (host, s, docs) = Setup(allowChanges: true);
        var id = s.Index.Search("bolletta luce")[0].File.Id;
        var r = await Confirmed(host, "files.rename", O(("id", id), ("name", "spese-casa")));
        Assert.Equal(ActionStatus.Succeeded, r.Status); // spese-casa.txt: different from spese-casa.csv
        Assert.True(File.Exists(Path.Combine(docs.Path, "Casa", "spese-casa.txt")));

        var csv = s.Index.Search("spese", kind: "fogli")[0].File.Id;
        var clash = await Confirmed(host, "files.rename", O(("id", csv), ("name", "spese-casa.txt")));
        Assert.Equal(ActionStatus.Failed, clash.Status);
        Assert.Contains("già un file", clash.Message);

        var bad = await Confirmed(host, "files.rename", O(("id", csv), ("name", "../fuori.csv")));
        Assert.Equal(ActionStatus.Failed, bad.Status);
    }

    [Fact]
    public async Task Copy_and_recycle_work_only_inside_authorised_folders()
    {
        var (host, s, docs) = Setup(allowChanges: true);
        var id = s.Index.Search("contratto affitto")[0].File.Id;
        var outside = await Confirmed(host, "files.copy", O(("id", id), ("to", "Altro/Cartella")));
        Assert.Equal(ActionStatus.Failed, outside.Status);

        var copy = await Confirmed(host, "files.copy", O(("id", id), ("to", "Documenti/Casa")));
        Assert.Equal(ActionStatus.Succeeded, copy.Status);
        Assert.Equal(2, s.Index.Search("contratto affitto").Count);

        var recycle = await Confirmed(host, "files.recycle", O(("id", id)));
        Assert.Equal(ActionStatus.Succeeded, recycle.Status);
        Assert.Single(host.Recycle.Recycled);
        Assert.False(File.Exists(Path.Combine(docs.Path, "Contratto affitto.docx")));
        Assert.Single(s.Index.Search("contratto affitto"));
    }

    [Fact]
    public async Task A_removed_folder_is_forgotten_and_its_files_are_out_of_reach()
    {
        var (host, s, docs) = Setup(allowChanges: true);
        var id = s.Index.Search("bolletta luce")[0].File.Id;
        var forget = await Confirmed(host, "files.forget_folder", O(("folder", "documenti")), ActionSource.Ai);
        Assert.Equal(ActionStatus.Succeeded, forget.Status);
        Assert.Null(s.Resolve(id));
        var open = await host.Run("files.open_found", O(("id", id)));
        Assert.Equal(ActionStatus.Failed, open.Status);
        Assert.True(File.Exists(Path.Combine(docs.Path, "Casa", "Bolletta_luce_dic.txt"))); // files untouched
    }

    [Fact]
    public void The_index_is_listed_with_local_data_and_can_be_deleted()
    {
        var (_, s, docs) = Setup();
        var registry = new LocalDataRegistry();
        registry.Register(s);
        Assert.Contains(registry.List(), d => d.Id == "file-index" && d.SizeBytes > 0);
        Assert.True(registry.Clear("file-index"));
        Assert.Equal(0, s.Index.Count());
        s.Scan(docs);
        Assert.Equal(4, s.Index.Count());
    }

    [Fact]
    public void Authorising_by_voice_accepts_only_known_folders()
    {
        var host = new TestHost();
        var v = host.Engine.Check(new ActionDefinition { Type = "files.authorize_folder", Parameters = O(("folder", "/etc")) }, ActionSource.Ai);
        Assert.False(v.CanRun);
    }

    [Theory]
    [InlineData("cercami la bolletta della luce", "search_files")]
    [InlineData("dove ho messo il contratto d'affitto?", "search_files")]
    [InlineData("aprimi il pdf della fattura", "open_found_file")]
    [InlineData("spostalo nella cartella Casa", "move_found_file")]
    [InlineData("rinominalo in contratto 2026", "rename_found_file")]
    [InlineData("mettilo nel cestino", "recycle_found_file")]
    [InlineData("annulla l'ultima modifica ai file", "undo_last_file_change")]
    [InlineData("autorizza la cartella documenti", "authorize_search_folder")]
    public void Aurora_is_offered_the_file_tools_from_plain_words(string request, string tool)
    {
        var host = new TestHost();
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        Assert.Contains(PcControlCenter.Core.Jarvis.ToolSelector.Select(all, request, Array.Empty<string>()), t => t.Name == tool);
    }

    [Fact]
    public void Text_is_read_from_office_and_plain_files_and_damaged_files_are_skipped()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var docx = Path.Combine(dir, "a.docx");
        Docx(docx, "Testo di prova");
        Assert.Equal("Testo di prova", TextExtractor.Extract(docx));
        var broken = Path.Combine(dir, "rotto.pdf");
        File.WriteAllText(broken, "non è un pdf");
        Assert.Null(TextExtractor.Extract(broken));
        Assert.Null(TextExtractor.Extract(Path.Combine(dir, "foto.jpg")));
    }

    private static async Task<ActionResult> Confirmed(TestHost host, string type, JsonObject p, ActionSource source = ActionSource.User)
    {
        var first = await host.Run(type, p.DeepClone().AsObject(), source);
        return first.Status == ActionStatus.ConfirmationRequired ? await host.Run(type, p, source, first.ConfirmationToken) : first;
    }
}
