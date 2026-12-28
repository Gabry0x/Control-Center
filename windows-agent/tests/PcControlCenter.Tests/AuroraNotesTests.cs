using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>Aurora's long-term memory: Markdown notes in a folder (possibly synced by Google Drive), keyword search.</summary>
public class AuroraNotesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aurora-notes-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Notes_are_readable_markdown_files_and_found_by_keywords()
    {
        var notes = new AuroraNotes(() => _dir);
        notes.Save("Compleanno di Marco", "Marco compie gli anni il 12 marzo. Gli piacciono i Lego Technic.");
        notes.Save("Progetto stazione meteo", "ESP32 con sensore BME280, dati su Home Assistant ogni 5 minuti.");
        notes.Save("Auto", "Tagliando della Panda a maggio.");

        var file = Directory.GetFiles(_dir, "*.md").Single(f => f.Contains("Compleanno"));
        Assert.StartsWith("# Compleanno di Marco", File.ReadAllText(file));

        var hits = notes.Search("quando è il compleanno di marco?");
        Assert.Equal("Compleanno di Marco", hits[0].Note.Title);
        Assert.Equal("Progetto stazione meteo", notes.Search("che sensore usa la stazione meteo")[0].Note.Title);
        Assert.Empty(notes.Search("ricetta della carbonara", minScore: 1.0));
    }

    [Fact]
    public void Same_title_updates_and_hand_edits_are_picked_up()
    {
        var notes = new AuroraNotes(() => _dir);
        notes.Save("Wi-Fi ospiti", "Rete Casa-Ospiti");
        notes.Save("wi-fi ospiti", "Rete Ospiti-2026");
        Assert.Single(Directory.GetFiles(_dir, "*.md"));
        Assert.Contains("Ospiti-2026", notes.All().Single().Text);

        File.WriteAllText(Path.Combine(_dir, "palestra.md"), "Palestra il martedì e il giovedì alle 19."); // written by hand, no title line
        var fresh = new AuroraNotes(() => _dir);
        Assert.Equal("palestra", fresh.Search("quando vado in palestra")[0].Note.Title);
        Assert.True(fresh.Delete("palestra"));
        Assert.Equal(1, fresh.Count);
    }

    [Fact]
    public void Files_are_named_after_the_title_so_obsidian_links_open_them()
    {
        var notes = new AuroraNotes(() => _dir);
        notes.Save("Server ItaliaRevenge", "Paper 1.21.4. Vedi [[Crate|le crate]] e [[progetti/Voti#premi]].");
        notes.Save("Esame: Analisi 2/B?", "Il 12 gennaio.");

        Assert.True(File.Exists(Path.Combine(_dir, "Server ItaliaRevenge.md")));
        Assert.True(File.Exists(Path.Combine(_dir, "Esame - Analisi 2-B.md")));
        Assert.Equal(new[] { "Crate", "Voti" }, AuroraNotes.LinkTitles(notes.Find("Server ItaliaRevenge")!.Text));
        Assert.Equal("nota CON.md", AuroraNotes.FileName("CON"));
    }

    [Fact]
    public void Old_file_names_are_updated_and_the_others_are_left_alone()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "esame-di-analisi.md"), "# Esame di Analisi\nstato: definitiva\n\nIl 12 gennaio.\n");
        File.WriteAllText(Path.Combine(_dir, "profilo.md"), "# Profilo\n\nNome: Ada\n");
        File.WriteAllText(Path.Combine(_dir, "appunti-miei.md"), "Scritto a mano, senza titolo.");
        File.WriteAllText(Path.Combine(_dir, "file-scelto-da-me.md"), "# Un altro titolo\n\nTesto.");

        var notes = new AuroraNotes(() => _dir);
        Assert.Equal(4, notes.Count);

        var names = Directory.GetFiles(_dir, "*.md").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "Esame di Analisi.md", "appunti-miei.md", "file-scelto-da-me.md", "profilo.md" }, names);
        Assert.Equal("Esame di Analisi.md", notes.IdOf(notes.Find("esame di analisi")!));
        Assert.Equal(4, new AuroraNotes(() => _dir).Count);
    }

    [Fact]
    public void Obsidian_properties_are_not_text_and_survive_a_change_by_aurora()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "Palestra.md");
        File.WriteAllText(file, "---\ntags:\n  - sport\n---\n# Palestra\n\nIl martedì.\n");

        var notes = new AuroraNotes(() => _dir);
        Assert.Equal("Il martedì.", notes.Find("Palestra")!.Text);
        notes.Save("Palestra", "Il giovedì.");

        var raw = File.ReadAllText(file);
        Assert.StartsWith("---\ntags:\n  - sport\n---\n# Palestra\n", raw);
        Assert.Contains("Il giovedì.", raw);
    }

    [Fact]
    public async Task Preferences_are_a_note_the_user_can_read_and_edit()
    {
        var notes = new AuroraNotes(() => _dir);
        var memory = new JarvisMemory();
        memory.Set("editor", "VS Code"); // saved by an older version, where the user could not see it
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, memory, new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes };

        llm.Call(("remember_preference", """{"key":"browser","value":"Chrome"}""")).Say("Segnato.");
        await jarvis.AskAsync("ricorda che uso Chrome");

        var note = notes.Find(JarvisAssistant.PreferencesTitle)!;
        Assert.Equal("preferenze", note.Area);
        Assert.False(note.Learned);
        Assert.Contains("- editor: VS Code", note.Text);
        Assert.Contains("- browser: Chrome", note.Text);
        Assert.Empty(memory.All());

        // Edited in the app: what the user wrote is what Aurora follows.
        notes.Edit(notes.IdOf(note), note.Title, "- browser: Firefox\nRispondi sempre in breve.", null, null, null);
        llm.Say("Ciao.");
        await jarvis.AskAsync("ciao");
        var system = llm.Calls.Last()[0]["content"]!.ToString();
        Assert.Contains("- browser: Firefox", system);
        Assert.Contains("Rispondi sempre in breve.", system);
        Assert.DoesNotContain("VS Code", system);

        llm.Call(("remember_preference", """{"key":"Browser","value":"Edge"}""")).Say("Ok.");
        await jarvis.AskAsync("ora uso Edge, ricordalo");
        Assert.Equal("Edge", jarvis.Preferences()["browser"]);
        Assert.DoesNotContain("Firefox", notes.Find(JarvisAssistant.PreferencesTitle)!.Text);

        llm.Call(("forget_preference", """{"key":"browser"}""")).Say("Fatto.");
        await jarvis.AskAsync("dimentica il browser");
        Assert.Equal("Rispondi sempre in breve.", notes.Find(JarvisAssistant.PreferencesTitle)!.Text);
    }

    [Fact]
    public async Task Aurora_saves_notes_and_gets_the_relevant_ones_in_the_prompt()
    {
        var host = new TestHost();
        var llm = new ScriptedLlm();
        var notes = new AuroraNotes(() => _dir);
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes };

        llm.Call(("save_note", """{"title":"Compleanno di Marco","text":"12 marzo"}""")).Say("Me lo segno.");
        await jarvis.AskAsync("ricordati che Marco compie gli anni il 12 marzo");
        Assert.Equal(1, notes.Count);
        Assert.Contains(llm.LastTools!, t => t!["function"]!["name"]!.ToString() == "save_note");
        Assert.DoesNotContain(llm.LastTools!, t => t!["function"]!["name"]!.ToString() == "delete_note"); // only when asked to forget

        llm.Say("Il 12 marzo.");
        await jarvis.AskAsync("quando è il compleanno di Marco?");
        Assert.Contains("Compleanno di Marco: 12 marzo", llm.Calls.Last()[0]["content"]!.ToString());

        llm.Say("Ok.");
        await jarvis.AskAsync("alza il volume del pc");
        Assert.DoesNotContain("Compleanno", llm.Calls.Last()[0]["content"]!.ToString());   // unrelated: no notes sent
    }

    [Fact]
    public async Task The_profile_is_sent_only_when_the_request_is_about_the_user()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "profilo.md"), """
            # Profilo

            Nome: Luca
            Studio: ingegneria informatica
            Mi piace: elettronica, ESP32, montagna
            """.Replace("            ", ""));
        var notes = new AuroraNotes(() => _dir);
        Assert.Equal("Profilo", notes.Profile()!.Title);

        var host = new TestHost();
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes };

        llm.Say("Ok.");
        await jarvis.AskAsync("alza il volume del pc");
        var system = llm.Calls.Last()[0]["content"]!.ToString();
        Assert.DoesNotContain("Nome: Luca", system);                          // not needed for a PC command
        Assert.Contains("search_notes(\"profilo\")", system);                // but the model knows where to find it

        llm.Say("Ok.");
        await jarvis.AskAsync("cosa mi consigli di fare questo weekend?");
        system = llm.Calls.Last()[0]["content"]!.ToString();
        Assert.Contains("Chi è l'utente", system);
        Assert.Contains("Nome: Luca · Studio: ingegneria informatica", system);

        llm.Say("Ok.");
        await jarvis.AskAsync("trovami un progetto con l'ESP32");               // matches the profile's own words
        Assert.Contains("Nome: Luca", llm.Calls.Last()[0]["content"]!.ToString());
        Assert.DoesNotContain("Dai tuoi appunti", llm.Calls.Last()[0]["content"]!.ToString()); // not repeated as a note
    }

    [Fact]
    public async Task The_personality_is_a_file_the_user_can_edit()
    {
        var notes = new AuroraNotes(() => _dir);
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes };
        var path = AuroraPersonality.PathIn(_dir);

        llm.Say("Ok.");
        await jarvis.AskAsync("ciao");
        Assert.True(File.Exists(path));
        var system = llm.Calls.Last()[0]["content"]!.ToString();
        Assert.Contains("mai servile", system);
        Assert.DoesNotContain("<!--", system);
        Assert.Equal(0, notes.Count);   // not one of the notes

        File.WriteAllText(path, "<!-- appunto mio -->\nParla come un pirata.");
        llm.Say("Ok.");
        await jarvis.AskAsync("ciao di nuovo");
        system = llm.Calls.Last()[0]["content"]!.ToString();
        Assert.Contains("Parla come un pirata.", system);
        Assert.DoesNotContain("mai servile", system);
        Assert.DoesNotContain("appunto mio", system);
        Assert.Contains("Regole:", system);   // the safety rules are not in the file

        File.WriteAllText(path, new string('a', AuroraPersonality.MaxChars + 500));
        Assert.Equal(AuroraPersonality.MaxChars, AuroraPersonality.Read(_dir).Length);
    }
}
