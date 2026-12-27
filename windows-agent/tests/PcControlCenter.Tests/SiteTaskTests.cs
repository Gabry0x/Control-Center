using PcControlCenter.Core.Ai;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>A search on a shop goes to Aurora's browser, never to an address opened in the user's one.</summary>
public sealed class SiteTaskTests
{
    [Theory]
    [InlineData("cercami una tastiera meccanica su Amazon")]
    [InlineData("apri Amazon e cerca un mouse")]
    [InlineData("quanto costa un iPhone su eBay?")]
    [InlineData("trova un albergo a Roma su Booking")]
    [InlineData("apri Chrome e cerca una sedia su Amazon")]
    [InlineData("apri il tuo browser, devo fare l'accesso")]
    public void A_search_on_a_site_is_for_Auroras_browser(string text)
    {
        Assert.True(ToolSelector.IsSiteTask(text));
        var all = new[] { "open_url", "search_browser", "research_web", "use_browser", "set_mute" }
            .Select(n => new AiToolDefinition(n, n, n, false, default, "", new System.Text.Json.Nodes.JsonObject())).ToList();
        var offered = ToolSelector.ForSiteTask(all, all, text).Select(t => t.Name).ToList();
        Assert.Equal(new[] { "use_browser", "set_mute" }, offered);
    }

    [Theory]
    [InlineData("accedi a mano", "")]
    [InlineData("accedi a mano a Temu", "https://www.temu.com")]
    [InlineData("accedi a mano su negozio di prova", "https://duckduckgo.com/?q=negozio%20di%20prova%20accedi")]
    [InlineData("fai l'accesso a google a mano", "https://accounts.google.com")]
    [InlineData("accedi a mano su temu.com", "temu.com")]
    [InlineData("accedi alla posta", null)]
    public void Signing_in_by_hand_is_understood_without_AI(string text, string? address) =>
        Assert.Equal(address, IntentRouter.ManualSignIn(text));

    [Theory]
    [InlineData("apri Amazon")]
    [InlineData("cerca su Google dei tutorial su KiCad")]
    [InlineData("cerca la mail di Amazon")]
    [InlineData("metti la musica su Spotify")]
    public void Other_requests_keep_their_tools(string text) => Assert.False(ToolSelector.IsSiteTask(text));
}
