using PcControlCenter.Core.Jarvis;
using Xunit;

namespace PcControlCenter.Tests;

public sealed class AuroraConversationTitleTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aurora-titles").FullName;
    private DateTime _now = new(2026, 12, 20, 18, 30, 0);
    private AuroraNotes Open() => new(() => _dir, () => _now);
    public void Dispose() => Directory.Delete(_dir, true);

    private static Task Learn(AuroraNotes notes, ScriptedLlm llm, string reply)
    {
        llm.Say(reply);
        return new AuroraLearner(notes, llm).LearnAsync(new[] { new ChatExchange("aiutami con il mio progetto", "Ecco.") });
    }

    [Fact]
    public async Task A_conversation_is_named_after_its_topic_and_the_same_topic_stays_in_one_note()
    {
        var notes = Open();
        var llm = new ScriptedLlm();
        await Learn(notes, llm, """{"fatti":[],"riassunto":"Progettato il circuito.","argomento":"«Progetto circuito Arduino»."}""");
        _now = _now.AddDays(1);
        await Learn(notes, llm, """{"fatti":[],"riassunto":"Aggiunto il servo.","argomento":"progetto circuito arduino"}""");

        var note = Assert.Single(notes.All());
        Assert.Equal("Progetto circuito Arduino", note.Title);
        Assert.Contains("20/12 18:30 Progettato il circuito.", note.Text);
        Assert.Contains("21/12 18:30 Aggiunto il servo.", note.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Conversazione")]
    [InlineData("La mia password")]
    public async Task Without_a_usable_title_the_date_is_kept(string topic)
    {
        var notes = Open();
        await Learn(notes, new ScriptedLlm(), $$"""{"fatti":[],"riassunto":"Fatto qualcosa.","argomento":"{{topic}}"}""");
        Assert.Equal("Conversazioni del 20/12/2026", Assert.Single(notes.All()).Title);
    }

    [Fact]
    public async Task A_conversation_and_a_note_with_the_same_title_never_overwrite_each_other()
    {
        var notes = Open();
        notes.Save("Serra", "Appunto scritto a mano.", area: "progetti");
        notes.AddConversationSummary("Parlato della serra.", "Serra");
        notes.AddConversationSummary("Scelto il sensore.", "Sensore");
        notes.Save("Sensore", "Usa un DHT22.", area: "progetti", learned: true);

        Assert.Equal("Appunto scritto a mano.", notes.Find("Serra")!.Text);
        Assert.Equal("Usa un DHT22.", notes.Find("Sensore")!.Text);
        Assert.Equal(new[] { "Sensore", "Serra (conversazione)" },
            notes.All().Where(n => n.Area == AuroraNotes.Conversations).Select(n => n.Title).Order());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Sync_renames_the_conversations_still_named_by_date()
    {
        var notes = Open();
        notes.AddConversationSummary("Progettato un circuito Arduino.");
        notes.AddConversationSummary("Studiato gli integrali.");
        _now = _now.AddDays(2);
        notes.AddConversationSummary("Finito il circuito Arduino.");
        notes.AddConversationSummary("Qualcosa di poco chiaro.");

        var llm = new ScriptedLlm();
        llm.Call(("sync_memory", "{}"));
        llm.Say("""{"titoli":[{"n":1,"titolo":"Circuito Arduino"},{"n":2,"titolo":"Integrali"},{"n":3,"titolo":"Circuito Arduino"},{"n":4,"titolo":""}]}""");
        llm.Say("Fatto.");
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes, LearnFromChats = () => false };
        await jarvis.AskAsync("sincronizza la memoria");

        Assert.Equal(new[] { "Circuito Arduino", "Conversazioni del 22/12/2026", "Integrali" }, notes.All().Select(n => n.Title).Order());
        Assert.Equal("- 20/12 18:30 Progettato un circuito Arduino.\n- 22/12 18:30 Finito il circuito Arduino.", notes.Find("Circuito Arduino")!.Text);
        Assert.Equal("- 18:30 Qualcosa di poco chiaro.", notes.Find("Conversazioni del 22/12/2026")!.Text);
        Assert.Contains("Circuito Arduino", llm.Calls.Last().Last(m => m["role"]!.ToString() == "tool")["content"]!.ToString());
        Assert.Equal(3, Open().All().Count);   // and on disk the old files are gone
    }

    [Fact]
    public void Every_renamed_note_can_be_opened_from_the_app()
    {
        var notes = Open();
        notes.AddConversationSummary("Provato il circuito.");
        var summary = Assert.Single(notes.DatedSummaries());
        notes.Retitle(new[] { (summary, (string?)"Circuito... e C# / l'università?") });

        foreach (var fresh in new[] { notes, Open() })
        {
            var note = Assert.Single(fresh.All());
            Assert.NotNull(fresh.ById(fresh.IdOf(note)));
        }
        Assert.Null(notes.ById("../fuori.md"));
    }

    [Fact]
    public async Task If_the_AI_gives_no_titles_nothing_is_lost()
    {
        var notes = Open();
        notes.AddConversationSummary("Progettato un circuito Arduino.");
        var llm = new ScriptedLlm();
        llm.Say("non lo so");
        Assert.Empty(await new AuroraLearner(notes, llm).RetitleAsync());
        Assert.Equal("Conversazioni del 20/12/2026", Assert.Single(Open().All()).Title);
    }
}
