using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Platform;
using PcControlCenter.Plugins.Notifications;

namespace PcControlCenter.Tests;

/// <summary>The user's own phrases ("buonanotte Aurora" → spegni il PC) and "mandamelo sul telefono".</summary>
public class AuroraPhrasesTests
{
    private static AuroraPhrase Goodnight(int delay = 30, string? reply = null) => new()
    {
        Id = "notte", Phrases = new() { "buonanotte", "notte notte" }, Action = AuroraPhrases.Shutdown, DelaySeconds = delay, Reply = reply,
    };

    [Theory]
    [InlineData("buonanotte Aurora")]
    [InlineData("Aurora, buonanotte!")]
    [InlineData("ehi Aurora buonanotte")]
    [InlineData("Buonanotte")]
    [InlineData("l'Aurora buonanotte")]
    [InlineData("notte notte, Aurora")]
    public void The_phrase_matches_with_the_name_before_after_or_not_at_all(string heard)
    {
        var store = AuroraPhrases.InMemory();
        store.Replace(new[] { Goodnight() });
        Assert.Equal("notte", store.Match(heard)?.Id);
    }

    [Theory]
    [InlineData("buonanotte a tutti")]
    [InlineData("Aurora, come si dice buonanotte in inglese?")]
    [InlineData("Aurora")]
    [InlineData("")]
    public void Other_sentences_never_fire_it(string heard)
    {
        var store = AuroraPhrases.InMemory();
        store.Replace(new[] { Goodnight() });
        Assert.Null(store.Match(heard));
    }

    [Fact]
    public void Invalid_lists_are_refused_with_the_reason()
    {
        var store = AuroraPhrases.InMemory();
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { Goodnight() with { Phrases = new() { "Aurora" } } }));
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { Goodnight(), Goodnight() with { Id = "altra" } })); // same phrase twice
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { Goodnight(delay: 2) }));
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { new AuroraPhrase { Id = "m", Phrases = new() { "gioco" }, Action = AuroraPhrases.Macro } }));
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { new AuroraPhrase { Id = "u", Phrases = new() { "posta" }, Action = AuroraPhrases.OpenUrl, Target = "file:///c:/x" } }));
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { new AuroraPhrase { Id = "s", Phrases = new() { "ciao bella" }, Action = AuroraPhrases.Say } }));
        Assert.Throws<ArgumentException>(() => store.Replace(new[] { Goodnight() with { Action = "format_c" } }));
        Assert.Empty(store.All);
    }

    [Fact]
    public void The_list_survives_a_restart()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pcc-phrases-").FullName, "phrases.json");
        new AuroraPhrases(path).Replace(new[] { Goodnight() });
        Assert.Equal("notte", new AuroraPhrases(path).Match("buonanotte Aurora")?.Id);
    }

    private static RemindersPlugin Reminders(Func<string, string, CancellationToken, Task<int>> send) =>
        new(new ReminderStore(Path.Combine(Directory.CreateTempSubdirectory("pcc-rem-").FullName, "rem.json")), () => true, send);

    private static (JarvisAssistant Jarvis, TestHost Host, AutoConfirm Confirm) Aurora(AuroraPhrases phrases, Func<string, string, CancellationToken, Task<int>>? send = null)
    {
        var host = new TestHost(extra: send is null ? null : new[] { Reminders(send) });
        var confirm = new AutoConfirm(false); // nobody answers on the phone: a phrase must not need it
        return (new JarvisAssistant(host.Engine, new UnreachableLlm(), new JarvisMemory(), confirm, () => "PC") { Phrases = phrases }, host, confirm);
    }

    [Fact]
    public async Task Goodnight_shuts_the_PC_down_at_once_without_AI_or_confirmation()
    {
        var phrases = AuroraPhrases.InMemory();
        phrases.Replace(new[] { Goodnight() });
        var (jarvis, host, confirm) = Aurora(phrases);

        var answer = await jarvis.AskAsync("buonanotte Aurora");

        Assert.Equal(new[] { PowerOperation.Shutdown }, host.Power.Ops);
        Assert.Empty(confirm.Asked);
        Assert.True(jarvis.LastTurnLocal);
        Assert.Contains("tra 30 secondi", answer);
        Assert.Contains("annulla", answer);
    }

    [Fact]
    public async Task Annulla_right_after_stops_the_shutdown()
    {
        var phrases = AuroraPhrases.InMemory();
        phrases.Replace(new[] { Goodnight(reply: "Sogni d'oro!") });
        var (jarvis, _, _) = Aurora(phrases);

        Assert.StartsWith("Sogni d'oro!", await jarvis.AskAsync("Aurora buonanotte"));
        Assert.Equal("Ok, non spengo più il PC.", await jarvis.AskAsync("Aurora annulla"));
        // Later "annulla" is not about the shutdown any more (here: no AI, so it fails).
        Assert.NotEqual("Ok, non spengo più il PC.", await jarvis.AskAsync("annulla"));
    }

    [Fact]
    public async Task A_phrase_can_just_answer_or_run_a_macro()
    {
        var phrases = AuroraPhrases.InMemory();
        phrases.Replace(new[]
        {
            new AuroraPhrase { Id = "ciao", Phrases = new() { "chi è il migliore" }, Action = AuroraPhrases.Say, Reply = "Tu, ovviamente." },
            new AuroraPhrase { Id = "film", Phrases = new() { "serata film" }, Action = AuroraPhrases.Macro, Target = "Serata film" },
        });
        var (jarvis, host, _) = Aurora(phrases);
        host.Macros.Replace(new[] { new PcControlCenter.Core.Macros.PcMacro { Id = "m1", Name = "Serata film", Steps = new() { new ActionDefinition { Type = "audio.mute" } } } }, "test");

        Assert.Equal("Tu, ovviamente.", await jarvis.AskAsync("Aurora chi è il migliore?"));
        Assert.Equal("Fatto: Serata film.", await jarvis.AskAsync("serata film Aurora"));
        Assert.True(host.Audio.Muted);
    }

    [Theory]
    [InlineData("mandamelo sul telefono")]
    [InlineData("Aurora, mandamelo sul cellulare")]
    [InlineData("inviami la risposta sul telefono")]
    [InlineData("mandala sul telefono come notifica")]
    public void Send_the_last_answer_is_understood(string text) => Assert.True(JarvisAssistant.IsSendLastAnswer(text));

    [Theory]
    [InlineData("mandami sul telefono la lista della spesa")]
    [InlineData("manda un messaggio a Marco")]
    [InlineData("dove è il telefono")]
    public void Other_requests_are_not_the_last_answer(string text) => Assert.False(JarvisAssistant.IsSendLastAnswer(text));

    [Fact]
    public async Task Mandamelo_sends_the_last_answer_to_the_phone()
    {
        var sent = new List<(string Title, string Text)>();
        var phrases = AuroraPhrases.InMemory();
        phrases.Replace(new[] { new AuroraPhrase { Id = "x", Phrases = new() { "il codice del wifi" }, Action = AuroraPhrases.Say, Reply = "La password è casa-1234." } });
        var (jarvis, _, _) = Aurora(phrases, (t, b, _) => { sent.Add((t, b)); return Task.FromResult(1); });

        Assert.Equal("Non ho ancora niente da mandarti: chiedimi prima qualcosa.", await jarvis.AskAsync("mandamelo sul telefono"));
        await jarvis.AskAsync("Aurora il codice del wifi");
        Assert.Equal("Fatto, te l'ho mandato sul telefono.", await jarvis.AskAsync("Aurora mandamelo sul telefono"));
        Assert.Equal(("Da Aurora", "La password è casa-1234."), sent.Single());
    }

    [Fact]
    public void A_long_text_for_the_phone_fits_one_Firebase_message()
    {
        var text = string.Concat(Enumerable.Repeat("perché è così ", 400));
        var cut = PushService.CutBytes(text, PushService.MaxNoteBytes);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(cut) <= PushService.MaxNoteBytes);
        Assert.EndsWith("…", cut);
        Assert.Equal("breve", PushService.CutBytes("breve", PushService.MaxNoteBytes));
    }

    [Fact]
    public void Send_to_phone_is_offered_to_the_AI_only_when_the_phone_is_named()
    {
        var host = new TestHost(extra: new[] { Reminders((_, _, _) => Task.FromResult(1)) });
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        Assert.Contains(ToolSelector.Select(all, "scrivimi sul telefono la lista della spesa", Array.Empty<string>()), t => t.Name == "send_to_phone");
        Assert.DoesNotContain(ToolSelector.Select(all, "che tempo fa domani?", Array.Empty<string>()), t => t.Name == "send_to_phone");
    }

    private sealed class UnreachableLlm : ILlmClient
    {
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) =>
            throw new LlmException("AI endpoint unreachable");
    }
}
