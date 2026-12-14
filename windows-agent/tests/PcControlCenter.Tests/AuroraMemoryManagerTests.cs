using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>
/// The memory shared by every model: the Drive-synced folder is the only real copy, with a local index, an offline queue,
/// conflict copies and daily backups.
/// </summary>
public class AuroraMemoryManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aurora-mm-" + Guid.NewGuid().ToString("N"));
    private string Drive => Path.Combine(_root, "drive", "Aurora");
    private string Local => Path.Combine(_root, "local");
    private bool _online = true;
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    private AuroraNotes Open() => new(() => Drive, localDir: Local, available: _ => _online);
    private static JarvisAssistant Assistant(AuroraNotes notes, ILlmClient llm) =>
        new(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes, LearnFromChats = () => false };
    private static string SystemOf(ScriptedLlm llm) => llm.Calls.Last()[0]["content"]!.ToString();

    [Fact]
    public async Task What_one_model_saves_another_model_reads_even_after_a_restart()
    {
        var gemini = new ScriptedLlm();
        gemini.Call(("save_note", """{"title":"Server ItaliaRevenge","text":"Paper 1.21.4, plugin crate: ExcellentCrates.","area":"progetti"}""")).Say("Segnato.");
        await Assistant(Open(), gemini).AskAsync("ricordati che il server ItaliaRevenge è su Paper 1.21.4 con ExcellentCrates");

        // Another model, another process (a restart): same memory, nothing passed between them.
        var backup = new ScriptedLlm();
        backup.Say("È su Paper 1.21.4.");
        await Assistant(Open(), backup).AskAsync("che versione ha il server di ItaliaRevenge?");
        Assert.Contains("Paper 1.21.4", SystemOf(backup));
        Assert.True(File.Exists(Path.Combine(Drive, "progetti", "server-italiarevenge.md")));
    }

    [Fact]
    public async Task The_area_folders_appear_at_once_and_the_log_says_what_was_learned()
    {
        Directory.CreateDirectory(Drive);
        File.WriteAllText(Path.Combine(Drive, "profilo.md"), "# Profilo\n**Nome:** Test");
        var notes = Open();
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes };

        llm.Say("Bella scelta!");
        await jarvis.AskAsync("da oggi mi alleno in palestra ogni martedì alle 19");
        foreach (var area in AuroraNotes.Areas) Assert.True(Directory.Exists(Path.Combine(Drive, area)), area);
        Assert.Single(notes.All());                                                            // folders only: no empty notes

        llm.Say("""{"fatti":[{"area":"routine","titolo":"Palestra","testo":"Palestra ogni martedì alle 19.","stato":"definitiva"}]}""");
        await jarvis.LearnNowAsync();
        var log = File.ReadAllText(Path.Combine(Drive, "sistema", "registro.md"));
        Assert.Contains("sottocartelle", log);
        Assert.Contains("salvati routine/Palestra", log);

        llm.Say("Ok.");
        await jarvis.AskAsync("mi piace la pizza");
        await jarvis.LearnNowAsync();                                                          // the script has nothing left: the call fails
        Assert.Contains("apprendimento non riuscito", File.ReadAllText(Path.Combine(Drive, "sistema", "registro.md")));
    }

    [Fact]
    public void Unchanged_files_are_not_read_again_and_external_changes_are_seen()
    {
        var first = Open();
        first.Save("Uno", "primo", area: "personale");
        first.Save("Due", "secondo", area: "routine");

        var restarted = Open();                                   // index kept on disk
        Assert.Equal(2, restarted.Count);
        Assert.Equal(0, restarted.Store.FilesRead);               // nothing downloaded again

        File.WriteAllText(Path.Combine(Drive, "routine", "due.md"), "# Due\n\nmodificato dal telefono");
        File.SetLastWriteTimeUtc(Path.Combine(Drive, "routine", "due.md"), DateTime.UtcNow.AddMinutes(1));
        restarted.Sync();
        Assert.Equal("modificato dal telefono", restarted.Find("Due")!.Text);
        Assert.Equal(1, restarted.Store.FilesRead);               // only the changed file
    }

    [Fact]
    public void A_note_changed_elsewhere_is_never_overwritten_both_versions_are_kept()
    {
        var notes = Open();
        notes.Save("Crate", "Chiave comune: 3 premi.", area: "progetti");
        var file = Path.Combine(Drive, "progetti", "crate.md");
        File.WriteAllText(file, "# Crate\n\nModifica fatta dall'altro PC.");   // before Aurora reads it again

        var written = notes.Save("Crate", "Chiave comune: 5 premi.");
        Assert.Contains("Modifica fatta dall'altro PC.", File.ReadAllText(file));           // the other version is intact
        Assert.Contains("(conflitto", written.File);
        Assert.Contains("5 premi", File.ReadAllText(written.File));                         // Aurora's version too
        Assert.Contains("conflitto su", File.ReadAllText(Path.Combine(Drive, "sistema", "registro.md")));
        Assert.Single(notes.SyncStatus().Conflicts);
        Assert.Single(Directory.GetFiles(Path.Combine(Drive, "backup"), "aurora-*.zip"));   // daily backup before writing
    }

    [Fact]
    public void Offline_the_memory_keeps_working_and_the_changes_are_written_when_drive_is_back()
    {
        var notes = Open();
        notes.Save("Palestra", "Martedì alle 19.", area: "routine");

        _online = false;
        var offline = Open();                                      // e.g. restarted while Drive is not mounted
        Assert.Equal("Martedì alle 19.", offline.Search("palestra")[0].Note.Text);   // answers from the local copy
        offline.Save("Palestra", "Martedì e giovedì alle 19.");
        offline.Save("Esame", "Fisica giovedì.", area: "universita", status: "provvisoria");
        var status = offline.SyncStatus();
        Assert.False(status.Online);
        Assert.Equal(2, status.Pending);
        Assert.False(File.Exists(Path.Combine(Drive, "universita", "esame.md")));
        Assert.Contains("giovedì", offline.Find("Palestra")!.Text);

        _online = true;
        status = offline.Sync();
        Assert.True(status.Online);
        Assert.Equal(0, status.Pending);
        Assert.Contains("Martedì e giovedì", File.ReadAllText(Path.Combine(Drive, "routine", "palestra.md")));
        Assert.True(File.Exists(Path.Combine(Drive, "universita", "esame.md")));
        Assert.Empty(status.Conflicts);
    }

    [Fact]
    public async Task Only_the_relevant_memory_reaches_the_model_within_a_small_budget()
    {
        var notes = Open();
        notes.Save("ItaliaRevenge crate", "Plugin ExcellentCrates. Decisione: chiave rara solo dal voto. Problema: duplicazione chiavi risolto con 1.4.2.", area: "progetti");
        notes.Save("Esame di Analisi", "Appello il 20 gennaio, aula B3.", area: "universita");
        notes.Save("Fidanzata", "Si chiama Giulia, compleanno 3 maggio.", area: "personale");
        for (var i = 0; i < 40; i++) notes.Save($"Appunto {i}", string.Join(" ", Enumerable.Repeat($"testo lungo numero {i} su argomenti vari", 20)), area: "personale");

        var llm = new ScriptedLlm();
        llm.Say("Ok.");
        await Assistant(notes, llm).AskAsync("modifica il sistema delle crate di ItaliaRevenge");
        var system = SystemOf(llm);
        Assert.Contains("ExcellentCrates", system);
        Assert.Contains("duplicazione chiavi", system);            // the project note is sent longer
        Assert.DoesNotContain("Analisi", system);
        Assert.DoesNotContain("Giulia", system);
        Assert.DoesNotContain("Appunto", system);

        var everything = string.Join("\n", notes.All().Select(n => n.Title + ": " + n.Text)).Length;
        var withoutMemory = new ScriptedLlm();
        withoutMemory.Say("Ok.");
        await Assistant(new AuroraNotes(() => Path.Combine(_root, "empty")), withoutMemory).AskAsync("modifica il sistema delle crate di ItaliaRevenge");
        var memoryChars = system.Length - SystemOf(withoutMemory).Length;
        Assert.InRange(memoryChars, 1, 2000 + 200);                 // within the memory budget
        Assert.True(memoryChars * 20 < everything, $"memory {memoryChars} chars vs all notes {everything}");
    }

    [Fact]
    public async Task After_a_restart_Aurora_can_pick_up_where_the_last_conversation_ended()
    {
        var notes = Open();
        var llm = new ScriptedLlm();
        llm.Say("""{"fatti":[],"riassunto":"Stavamo scrivendo la config delle crate di ItaliaRevenge: mancano i premi della chiave rara."}""");
        await new AuroraLearner(notes, llm).LearnAsync(new[] { new ChatExchange("aiutami con le crate del mio server", "Ecco una prima config…") });
        Assert.Equal(AuroraNotes.Conversations, notes.LastConversation()!.Area);

        var other = new ScriptedLlm();
        other.Say("Mancano i premi della chiave rara.");
        await Assistant(Open(), other).AskAsync("riprendiamo da dove eravamo rimasti");
        Assert.Contains("mancano i premi della chiave rara", SystemOf(other));
    }
}
