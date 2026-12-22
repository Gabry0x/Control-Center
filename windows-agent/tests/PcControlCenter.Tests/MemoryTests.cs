using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Phase 7: Memoria — Aurora's notes edited, linked and reviewed by the user. Invented notes only.</summary>
public class MemoryTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pcc-memoria-").FullName;

    [Fact]
    public void Ids_are_paths_inside_the_memory_folder_and_nothing_outside()
    {
        var notes = new AuroraNotes(() => _dir);
        var n = notes.Save("Palestra", "Lunedì e venerdì alle 18", "routine");
        Assert.Equal("routine/Palestra.md", notes.IdOf(n));
        Assert.Equal("Palestra", notes.ById("routine/Palestra.md")!.Title);
        Assert.Null(notes.ById("../segreti.md"));
        Assert.Null(notes.ById(Path.Combine(_dir, "routine", "Palestra.md")));
    }

    [Fact]
    public void Editing_a_learned_note_makes_it_the_users_and_a_new_title_moves_it()
    {
        var notes = new AuroraNotes(() => _dir);
        var learned = notes.Save("Risposte brevi", "Al mattino preferisce risposte corte", "preferenze", learned: true);
        Assert.Single(notes.ToReview());

        var edited = notes.Edit(notes.IdOf(learned), "Risposte brevi la mattina", "Prima delle 10 risposte corte", null, null, null);
        Assert.False(edited.Learned);
        Assert.Equal("preferenze", edited.Area);
        Assert.Null(notes.Find("Risposte brevi"));
        Assert.Single(Directory.GetFiles(Path.Combine(_dir, "preferenze")));
        Assert.Empty(notes.ToReview());

        notes.Save("Palestra", "Alle 18", "routine");
        var clash = Assert.Throws<ArgumentException>(() => notes.Edit(notes.IdOf(edited), "palestra", "x", null, null, null));
        Assert.Contains("già una nota", clash.Message);
        Assert.Throws<ArgumentException>(() => notes.Edit("routine/sparita.md", "Nuova", "x", null, null, null));
    }

    [Fact]
    public void Confirming_turns_a_guess_into_a_lasting_note_and_keeps_its_source()
    {
        var notes = new AuroraNotes(() => _dir);
        var n = notes.Save("Relatore", "Il relatore è il prof. Esempio", "universita", AuroraNotes.ToVerify, source: "documento «Tesi.docx» (Documenti)");
        Assert.Contains(notes.ToReview(), x => x.Title == "Relatore");
        var ok = notes.Confirm(notes.IdOf(n))!;
        Assert.Equal(AuroraNotes.Definitive, ok.Status);
        Assert.Equal("documento «Tesi.docx» (Documenti)", ok.Source);
        var reread = new AuroraNotes(() => _dir).Find("Relatore")!;
        Assert.Equal("documento «Tesi.docx» (Documenti)", reread.Source);
        Assert.False(reread.Learned);
        Assert.Empty(new AuroraNotes(() => _dir).ToReview());
    }

    [Fact]
    public void Links_and_backlinks_come_from_double_brackets()
    {
        var notes = new AuroraNotes(() => _dir);
        var casa = notes.Save("Casa", "Bilocale in affitto. Vedi [[Contratto d'affitto]] e [[Trasloco]].");
        var contratto = notes.Save("Contratto d'affitto", "Canone 100 €, vedi [[casa]]");
        notes.Save("Spese", "Luce e gas, per la [[Casa]]");
        var (links, back) = notes.Links(casa);
        Assert.Equal(new[] { "Contratto d'affitto" }, links.Select(l => l.Title));
        Assert.Equal(new[] { "Contratto d'affitto", "Spese" }, back.Select(b => b.Title).OrderBy(t => t));
        Assert.Equal(new[] { "Contratto d'affitto", "Trasloco" }, AuroraNotes.LinkTitles(casa.Text));
        Assert.Single(notes.Links(contratto).Links);
        Assert.True(notes.DeleteById(notes.IdOf(casa)));
        Assert.False(notes.DeleteById(notes.IdOf(casa)));
    }

    private sealed class FakeOllama : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var o = path == "/api/tags"
                ? new JsonObject { ["models"] = new JsonArray(new JsonObject { ["name"] = "gemma3:4b" }) }
                : new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "• Canone di prova\n• Disdetta entro luglio" } };
            if (request.Content is not null) await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task A_document_summary_is_saved_in_Memoria_only_after_it_exists_and_with_Auroras_question()
    {
        var notes = new AuroraNotes(() => _dir);
        var host = new TestHost(ollama: new FakeOllama(), memory: notes);
        var docs = Directory.CreateDirectory(Path.Combine(Directory.CreateTempSubdirectory("pcc-memdoc-").FullName, "Documenti")).FullName;
        File.WriteAllText(Path.Combine(docs, "Contratto affitto.txt"), "Contratto di prova: canone e disdetta.");
        var folder = host.FileSearch!.Folders.Add(docs);
        host.FileSearch.Scan(folder);
        var id = host.FileSearch.Index.Search("contratto")[0].File.Id;

        var early = await host.Run("documents.remember", O(("id", id)));
        Assert.Equal(ActionStatus.Failed, early.Status);
        Assert.Equal(0, notes.Count);

        Assert.Equal(ActionStatus.Succeeded, (await host.Run("documents.summarize", O(("id", id)))).Status);
        var ask = await host.Run("documents.remember", O(("id", id)), ActionSource.Ai);
        Assert.Equal(ActionStatus.ConfirmationRequired, ask.Status);
        Assert.Contains("Contratto affitto (riassunto)", ask.Message);
        Assert.Contains("Drive", ask.Message);
        var saved = await host.Run("documents.remember", O(("id", id)), ActionSource.Ai, ask.ConfirmationToken);
        Assert.Equal(ActionStatus.Succeeded, saved.Status);
        var note = notes.Find("Contratto affitto (riassunto)")!;
        Assert.Contains("Disdetta entro luglio", note.Text);
        Assert.StartsWith("documento «Contratto affitto.txt»", note.Source);
        Assert.False(note.Learned);
        Assert.DoesNotContain("Disdetta", saved.Data!.ToJsonString()); // the text stays out of the result (and of Aurora's model)

        var again = await host.Run("documents.remember", O(("id", id)));
        Assert.Equal(ActionStatus.Succeeded, again.Status);
        Assert.NotNull(notes.Find("Contratto affitto (riassunto) 2")); // never replaces a note of the user
    }

    [Theory]
    [InlineData("salva il riassunto del contratto in memoria", "save_document_to_memory")]
    public void Aurora_is_offered_the_memory_tools_from_plain_words(string request, string tool)
    {
        var host = new TestHost();
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        Assert.Contains(ToolSelector.Select(all, request, Array.Empty<string>()), t => t.Name == tool);
    }
}
