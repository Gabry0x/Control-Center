using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>The [[links]] Aurora writes between related notes, for the Obsidian graph.</summary>
public class NoteLinksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aurora-links-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private string Raw(string name) => File.ReadAllText(Path.Combine(_dir, name));

    [Fact]
    public void Existing_notes_are_linked_without_touching_properties_text_names_or_dates()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "Server.md"), "---\ntags: [mc]\n---\n# Server\nstato: definitiva\n\nServer Minecraft con le crate.\n");
        File.WriteAllText(Path.Combine(_dir, "Voti.md"), "# Voti\r\n\r\nPremi per chi vota il Server.\r\n");
        File.WriteAllText(Path.Combine(_dir, "Dentista.md"), "Giovedì alle 10.");
        File.WriteAllText(Path.Combine(_dir, "profilo.md"), "# Profilo\n\nNome: Ada\n");
        var old = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(_dir, "Voti.md"), old);

        var notes = new AuroraNotes(() => _dir);
        Assert.Equal(4, notes.Count);

        Assert.StartsWith("---\ntags: [mc]\n---\n# Server\n", Raw("Server.md"));
        Assert.Contains("[[Server]]", Raw("Voti.md"));
        Assert.Contains($"\r\n\r\n{AuroraNotes.LinkMarker}\r\n", Raw("Voti.md"));
        Assert.Equal(old.AddSeconds(1), File.GetLastWriteTimeUtc(Path.Combine(_dir, "Voti.md")));
        Assert.DoesNotContain(AuroraNotes.LinkMarker, Raw("Dentista.md")); // nothing in common: no invented link
        Assert.Equal("Premi per chi vota il Server.", notes.Find("Voti")!.Text);
        Assert.Equal("Server", notes.Links(notes.Find("Voti")!).Links.Single().Title);
        Assert.Contains(notes.Links(notes.Find("Server")!).Backlinks, n => n.Title == "Voti");

        var before = Directory.GetFiles(_dir, "*.md").Select(f => (f, File.ReadAllText(f), File.GetLastWriteTimeUtc(f))).ToList();
        var again = new AuroraNotes(() => _dir);
        Assert.Equal(4, again.Count);
        Assert.All(before, b => Assert.Equal((b.Item2, b.Item3), (File.ReadAllText(b.f), File.GetLastWriteTimeUtc(b.f))));
    }

    [Fact]
    public void One_word_with_two_meanings_does_not_link_notes_of_different_areas()
    {
        var notes = new AuroraNotes(() => _dir);
        notes.Save("Scheda ESP32", "Relè collegati alle uscite della scheda.", "progetti");
        notes.Save("Amici", "Le uscite del sabato con Marco e Sara.", "personale");

        Assert.Empty(notes.Graph().Edges);
        Assert.DoesNotContain(AuroraNotes.LinkMarker, Raw(Path.Combine("progetti", "Scheda ESP32.md")));
    }

    [Fact]
    public void Links_follow_saves_and_deletions()
    {
        var notes = new AuroraNotes(() => _dir);
        notes.Save("Stazione meteo", "ESP32 con sensore BME280.");
        notes.Save("Serra", "Sensore di umidità su un ESP32.");
        Assert.Contains("[[Stazione meteo]]", Raw("Serra.md"));
        Assert.Contains("[[Serra]]", Raw("Stazione meteo.md"));

        // Saving again with the block still in the text does not double it.
        notes.Save("Serra", Raw("Serra.md")[Raw("Serra.md").IndexOf("Sensore", StringComparison.Ordinal)..]);
        Assert.Equal(2, Raw("Serra.md").Split(AuroraNotes.LinkMarker).Length);

        notes.Delete("Stazione meteo");
        Assert.DoesNotContain(AuroraNotes.LinkMarker, Raw("Serra.md"));
        Assert.Single(Directory.GetFiles(_dir, "*.md"));
    }

    [Fact]
    public void A_long_note_written_by_hand_is_linked_and_keeps_everything()
    {
        Directory.CreateDirectory(_dir);
        var body = string.Join("\n", Enumerable.Repeat("riga di prova lunga abbastanza", 600)) + "\nParla di Palestra. FINE";
        File.WriteAllText(Path.Combine(_dir, "Palestra.md"), "Martedì alle 19.");
        File.WriteAllText(Path.Combine(_dir, "Diario.md"), "Palestra ieri.\n" + body);

        Assert.Equal(2, new AuroraNotes(() => _dir).Count);

        Assert.Contains("FINE", Raw("Diario.md"));
        Assert.Contains("[[Palestra]]", Raw("Diario.md"));
    }
}
