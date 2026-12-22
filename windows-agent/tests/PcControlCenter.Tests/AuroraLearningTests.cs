using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>Memory areas, temporary notes and learning from the conversations.</summary>
public class AuroraLearningTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aurora-learn-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Notes_live_in_area_folders_and_temporary_ones_are_archived_when_they_expire()
    {
        var today = new DateTime(2026, 12, 14, 10, 0, 0);
        var now = today;
        var notes = new AuroraNotes(() => _dir, () => now);
        notes.Save("Esame di Analisi 2", "Venerdì 18 dicembre alle 9, aula B3.", area: "Università", status: "provvisoria", expires: new DateTime(2026, 12, 18));
        notes.Save("Linguaggio preferito", "Kotlin per le app, C# per il PC.", area: "preferenze");
        File.WriteAllText(Path.Combine(_dir, "vecchia.md"), "# Vecchia nota\n\nScritta con la 2.8.8, senza intestazioni.");

        Assert.True(File.Exists(Path.Combine(_dir, "universita", "Esame di Analisi 2.md")));
        var raw = File.ReadAllText(Path.Combine(_dir, "universita", "Esame di Analisi 2.md"));
        Assert.Contains("stato: provvisoria", raw);
        Assert.Contains("scade: 2026-12-18", raw);

        var fresh = new AuroraNotes(() => _dir, () => now);
        var old = fresh.Find("vecchia nota")!;
        Assert.Equal(AuroraNotes.General, old.Area);                  // notes of 2.8.8 still work
        Assert.Equal(AuroraNotes.Definitive, old.Status);
        Assert.Equal("Scritta con la 2.8.8, senza intestazioni.", old.Text);
        Assert.Equal("universita", fresh.Search("quando ho l'esame?")[0].Note.Area);
        Assert.Equal("universita", AuroraNotes.GuessArea("quando ho l'esame di analisi?"));

        now = new DateTime(2026, 12, 19, 8, 0, 0);
        var later = new AuroraNotes(() => _dir, () => now);
        Assert.Null(later.Find("Esame di Analisi 2"));                // expired: out of the searches…
        Assert.True(File.Exists(Path.Combine(_dir, "archivio", "universita", "Esame di Analisi 2.md"))); // …but not deleted
        Assert.NotNull(later.Find("Linguaggio preferito"));
    }

    [Fact]
    public async Task Aurora_learns_lasting_facts_updates_them_and_never_touches_the_users_notes_or_secrets()
    {
        var notes = new AuroraNotes(() => _dir);
        notes.Save("Musica", "Ascolta soprattutto rock anni 80.", area: "preferenze");          // written by the user
        var llm = new ScriptedLlm();
        llm.Say("""
            ```json
            {"fatti":[
              {"area":"universita","titolo":"Corso di studi","testo":"Studia ingegneria informatica al secondo anno.","stato":"definitiva"},
              {"area":"routine","titolo":"Esame di fisica","testo":"Esame di fisica giovedì.","stato":"provvisoria","giorni":4},
              {"area":"preferenze","titolo":"Musica preferita","testo":"Preferisce il jazz.","stato":"definitiva"},
              {"area":"personale","titolo":"Password Wi-Fi","testo":"La password è pippo123","stato":"definitiva"}
            ]}
            ```
            """);
        var learner = new AuroraLearner(notes, llm);
        var saved = await learner.LearnAsync(new[]
        {
            new ChatExchange("alza il volume", "Fatto."),
            new ChatExchange("studio ingegneria informatica, giovedì ho l'esame di fisica", "In bocca al lupo!"),
        });

        Assert.Equal(new[] { "Corso di studi", "Esame di fisica" }, saved.Select(n => n.Title));
        Assert.True(saved.All(n => n.Learned));
        Assert.Equal(AuroraNotes.Temporary, notes.Find("Esame di fisica")!.Status);
        Assert.Equal("Ascolta soprattutto rock anni 80.", notes.Find("Musica")!.Text);           // the user's note wins
        Assert.Null(notes.Find("Password Wi-Fi"));                                                 // secrets are dropped
        Assert.Contains("fonte: imparato da Aurora", File.ReadAllText(notes.Find("Corso di studi")!.File));
        var prompt = llm.Calls.Last()[1]["content"]!.ToString();
        Assert.Contains("Utente: studio ingegneria informatica", prompt);

        // The same subject later: the learned note is updated, not duplicated.
        llm.Say("""{"fatti":[{"area":"universita","titolo":"Corso di studi in ingegneria","testo":"Studia ingegneria informatica, ora al terzo anno.","stato":"definitiva"}]}""");
        await learner.LearnAsync(new[] { new ChatExchange("ormai sono al terzo anno di ingegneria", "Complimenti!") });
        var corso = Assert.Single(notes.All(), n => n.Area == "universita");
        Assert.Equal("Corso di studi", corso.Title);
        Assert.Contains("terzo anno", corso.Text);
    }

    [Fact]
    public async Task Only_commands_cost_no_learning_call_and_the_assistant_learns_after_a_conversation()
    {
        var notes = new AuroraNotes(() => _dir);
        var llm = new ScriptedLlm();
        var learner = new AuroraLearner(notes, llm);
        Assert.Empty(await learner.LearnAsync(new[] { new ChatExchange("alza il volume", "Fatto."), new ChatExchange("apri chrome", "Aperto.") }));
        Assert.Empty(llm.Calls);                                                                   // nothing about the user: no AI call

        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes };
        llm.Say("Bella scelta!");
        await jarvis.AskAsync("da oggi mi alleno in palestra ogni martedì alle 19");
        llm.Say("""{"fatti":[{"area":"routine","titolo":"Palestra","testo":"Palestra ogni martedì alle 19.","stato":"definitiva"}]}""");
        var learned = await jarvis.LearnNowAsync();
        Assert.Equal("routine", Assert.Single(learned).Area);

        llm.Say("Martedì alle 19.");
        await jarvis.AskAsync("quando vado in palestra?");
        Assert.Contains("Palestra: Palestra ogni martedì alle 19.", llm.Calls.Last()[0]["content"]!.ToString());
    }

    [Fact]
    public async Task Temporary_notes_are_marked_in_the_prompt_and_the_user_can_list_what_was_learned()
    {
        var notes = new AuroraNotes(() => _dir);
        notes.Save("Esame di fisica", "Giovedì alle 9.", area: "universita", status: "provvisoria", expires: DateTime.Today.AddDays(3), learned: true);
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false, Notes = notes };

        llm.Say("Giovedì.");
        await jarvis.AskAsync("quando ho l'esame di fisica?");
        Assert.Contains($"Esame di fisica (provvisoria fino al {DateTime.Today.AddDays(3):dd/MM})", llm.Calls.Last()[0]["content"]!.ToString());

        llm.Call(("list_notes", "{}")).Say("So che giovedì hai fisica.");
        await jarvis.AskAsync("cosa sai di me?");
        var result = llm.Calls.Last().Last(m => m["role"]!.ToString() == "tool")["content"]!.ToString();
        Assert.Contains("\"learned\":true", result);
        Assert.Contains("\"area\":\"universita\"", result);
    }
}

/// <summary>A long profile is split by sections: the core always, the rest only when the request is about it.</summary>
public class AuroraProfileSectionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aurora-profile-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static string LongProfile()
    {
        string Filler(string topic) => string.Join("\n", Enumerable.Range(1, 6).Select(i => $"- Dettaglio {i} su {topic}, scritto per allungare il profilo come uno vero."));
        return $"""
            # Profilo

            **Nome:** Luca.

            **Come vuoi che ti chiami Aurora:** Luca, o capo quando scherza.

            **Città / zona:** Toscana, spesso a Firenze.

            **Studio o lavoro:**
            Studente di ingegneria informatica, terzo anno.
            {Filler("lo studio")}

            **Interessi e hobby:**
            - Elettronica e microcontrollori.
            - Simulatori di volo.
            {Filler("gli hobby")}

            **Musica che ascolto:**
            Jazz e colonne sonore.

            **Progetti in corso:**
            1. **Stazione meteo:** ESP32 con sensore BME280.
            2. **Server Minecraft:** plugin e crate.
            {Filler("i progetti")}

            **Orari e abitudini:**
            - Lezioni la mattina, progetti la sera.
            {Filler("gli orari")}

            **Come preferisco le risposte:**
            - Dirette e concrete.
            - Se sbaglio dimmelo e spiegami perché.
            {Filler("le risposte")}

            **Nota importante:** Aurora deve dire la sua opinione, non darmi sempre ragione.
            """.Replace("            ", "");
    }

    [Fact]
    public void A_long_profile_keeps_the_core_and_only_the_sections_the_request_is_about()
    {
        var profile = new AuroraNote("Profilo", LongProfile().Split('\n', 2)[1].Trim(), DateTime.Now, "profilo.md");
        Assert.True(profile.Text.Length > 2500);

        var music = AuroraNotes.ProfileDigest(profile, "mettimi un po' di musica adatta a me");
        Assert.Contains("Nome: Luca.", music);
        Assert.Contains("Come preferisco le risposte: Dirette e concrete.", music);
        Assert.Contains("Nota importante: Aurora deve dire la sua opinione", music);   // never cut off at the end
        Assert.Contains("Jazz", music);
        Assert.DoesNotContain("BME280", music);
        Assert.DoesNotContain("ingegneria", music);
        Assert.InRange(music.Length, 1, AuroraNotes.MaxProfileChars);

        var project = AuroraNotes.ProfileDigest(profile, "aiutami con la stazione meteo, il sensore BME280 non risponde");
        Assert.Contains("BME280", project);
        Assert.Contains("Nota importante", project);
        Assert.DoesNotContain("Jazz", project);
        Assert.InRange(project.Length, 1, AuroraNotes.MaxProfileChars);

        var study = AuroraNotes.ProfileDigest(profile, "quando devo studiare per gli esami?");
        Assert.Contains("ingegneria informatica", study);
        Assert.Contains("Lezioni la mattina", study);
    }

    [Fact]
    public async Task The_assistant_sends_the_digest_not_the_whole_profile()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "profilo.md"), LongProfile());
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC")
            { UseLocalIntents = false, Notes = new AuroraNotes(() => _dir), LearnFromChats = () => false };

        llm.Say("Jazz, allora.");
        await jarvis.AskAsync("che musica mi consigli stasera?");
        var system = llm.Calls.Last()[0]["content"]!.ToString();
        Assert.Contains("Chi è l'utente", system);
        Assert.Contains("Nota importante", system);
        Assert.Contains("Jazz", system);
        Assert.DoesNotContain("Dettaglio 6 su i progetti", system);

        llm.Say("Ok.");
        await jarvis.AskAsync("alza il volume del pc");
        Assert.DoesNotContain("Nome: Luca", llm.Calls.Last()[0]["content"]!.ToString());
    }
}
