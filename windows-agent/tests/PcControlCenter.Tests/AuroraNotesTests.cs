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

        var file = Directory.GetFiles(_dir, "*.md").Single(f => f.Contains("compleanno"));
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
}
