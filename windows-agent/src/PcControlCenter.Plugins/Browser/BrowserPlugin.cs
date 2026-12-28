using System.Net;
using PcControlCenter.Core.Browser;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.Web;

namespace PcControlCenter.Plugins.Browser;

/// <summary>
/// "Browser": Aurora carries out a task on web sites in a window of its own (see <see cref="BrowserAgent"/>). The answer
/// goes to the user only: it comes from web pages, so the chat's model, which can use mail and files, never reads it.
/// </summary>
public sealed class BrowserPlugin(IBrowserLauncher browser, Func<ILlmClient?> llm, Func<BrowserQuestion, CancellationToken, Task<bool>>? confirm,
    Action<BrowserProgress>? progress = null, Func<CancellationToken, Task<ActionResult>>? signInOpened = null, Func<Uri, CancellationToken, Task<bool>>? openOnPc = null,
    Action<Uri>? openHere = null) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.browser";
    /// <summary>The end of the offer: a "sì" right after it opens the page (see the assistant).</summary>
    public const string Offer = JarvisAssistant.BrowserOffer;
    protected override string Id => PluginId;
    protected override string Name => "Browser";
    protected override string Description => "Aurora reads sites and fills in forms in its own browser window; every send needs your yes.";
    protected override string Icon => "travel_explore";
    protected override string[] RequestedPermissions => new[] { P.BrowserUse };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    /// <summary>Public internet addresses only: never this PC, the router or anything else on the home network.</summary>
    public static async Task<bool> IsPublicAsync(Uri url, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(url.Host.Trim('[', ']'), out var literal) ? new[] { literal } : await Dns.GetHostAddressesAsync(url.Host, ct);
        return addresses.Length > 0 && !addresses.Any(HttpPageReader.IsPrivate);
    }

    private static async Task<bool> IsPublicOrUnknownAsync(Uri url, CancellationToken ct)
    {
        // A name that does not resolve just shows the browser's error page.
        try { return await IsPublicAsync(url, ct); }
        catch (System.Net.Sockets.SocketException) { return true; }
    }

    /// <summary>Where the last task ended, for "mandamelo sul PC" said afterwards.</summary>
    private (Uri Url, DateTime At)? _last;

    /// <summary>Only on the server: its browser is not on the PC, so "sul PC" means opening the page there.</summary>
    private async Task<string> SendToPcAsync(Uri url, CancellationToken ct) => await openOnPc!(url, ct)
        ? "Te l'ho aperta sul PC."
        : "Il PC non è raggiungibile, quindi non l'ho potuta aprire lì. L'indirizzo è " + url.AbsoluteUri;

    /// <summary>The page of a task the site did not let Aurora see, waiting for the user's "sì".</summary>
    private (Uri Url, DateTime At)? _offered;

    private readonly SemaphoreSlim _one = new(1, 1);

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "browser.sign_in", Title = "Sign in by hand", Category = "browser",
            Description = "Opens Aurora's browser profile as an ordinary window for the user to sign in to a site themselves " +
                          "(also with Google). Use it whenever the user wants or needs to sign in or log in.",
            RequiredPermissions = new[] { P.BrowserUse }, AiToolName = "sign_in_browser",
            Parameters = new[] { Builtin.Str("site", "The site's address, if known (https://…)", required: false, maxLength: 200) },
        }, async (ctx, ct) =>
        {
            Uri? site = null;
            if (ctx.GetString("site") is { Length: > 0 } address)
            {
                if (!address.Contains("://")) address = "https://" + address;
                if (!Uri.TryCreate(address, UriKind.Absolute, out site) || site.Scheme is not ("http" or "https") || site.UserInfo.Length > 0
                    || !await IsPublicOrUnknownAsync(site, ct))
                    return ActionResult.Fail("Posso aprire solo siti pubblici");
            }
            try { await browser.SignInAsync(site, ct); }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
            if (signInOpened is not null) return await signInOpened(ct);
            return ActionResult.Ok("Ho aperto la finestra di accesso di Aurora: fai tu l'accesso, poi chiudila. Dopo posso usare quel sito con il tuo account.");
        });

        if (openOnPc is not null)
            yield return new DelegateActionHandler(new ActionTypeDescriptor
            {
                Type = "browser.open_on_pc", Title = "Open the page on the PC", Category = "browser",
                Description = "Opens on the user's PC the page your browser ended on. Use it when the user asks to send or open " +
                              "what you found on the PC. Your browser runs on the server: its window is not on their PC.",
                RequiredPermissions = new[] { P.BrowserUse }, AiToolName = "open_page_on_pc",
            }, async (_, ct) =>
            {
                if (_last is not { } last || DateTime.UtcNow - last.At > TimeSpan.FromMinutes(30))
                    return ActionResult.Fail("Non ho una pagina recente da aprire");
                return ActionResult.Ok(await SendToPcAsync(last.Url, ct));
            });

        if (openOnPc is not null || openHere is not null)
            yield return new DelegateActionHandler(new ActionTypeDescriptor
            {
                Type = "browser.open_in_mine", Title = "Open the search in my browser", Category = "browser",
                Description = "Opens in the user's own browser on their computer the search your browser could not see. " +
                              "Only when the user accepts that offer.",
                RequiredPermissions = new[] { P.BrowserUse }, AiToolName = "open_in_my_browser",
            }, async (_, ct) =>
            {
                if (_offered is not { } offered || DateTime.UtcNow - offered.At > TimeSpan.FromMinutes(30))
                    return ActionResult.Fail("Non ho una ricerca da aprire");
                _offered = null;
                if (openOnPc is not null) return ActionResult.Ok(await SendToPcAsync(offered.Url, ct));
                openHere!(offered.Url);
                return ActionResult.Ok("Te l'ho aperta nel tuo browser.");
            });

        if (openOnPc is not null || openHere is not null)
            yield return new DelegateActionHandler(new ActionTypeDescriptor
            {
                Type = "browser.search_mine", Title = "Search in my browser", Category = "browser",
                Description = "Opens a search in the user's OWN browser on their computer, only when they ask for their browser " +
                              "(\"nel mio browser\", \"nel Chrome del PC\"). You cannot read or click there.",
                RequiredPermissions = new[] { P.BrowserUse }, AiToolName = "search_in_my_browser",
                Parameters = new[]
                {
                    Builtin.Str("words", "Only what to search for (e.g. cavo usb); empty to just open the site", required: false, maxLength: 200),
                    Builtin.Str("site", "The shop or site if the user named one (e.g. amazon, temu, example.com)", required: false, maxLength: 100),
                },
            }, async (ctx, ct) =>
            {
                var site = ctx.GetString("site");
                var url = ShopSearch.InUsersBrowser(site, ctx.GetString("words"));
                if (!await IsPublicOrUnknownAsync(url, ct)) return ActionResult.Fail("Posso aprire solo siti pubblici");
                if (openOnPc is not null)
                    return await openOnPc(url, ct)
                        ? ActionResult.Ok("Ti ho aperto la ricerca nel browser del tuo PC.")
                        : ActionResult.Fail("Il PC non è raggiungibile: accendilo (o chiedimi di accenderlo) e richiedimelo");
                openHere!(url);
                return ActionResult.Ok("Ti ho aperto la ricerca nel tuo browser.");
            });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "browser.task", Title = "Use the browser", Category = "browser", Timeout = TimeSpan.FromMinutes(15),
            Description = "Does a task on web sites in a browser: open a site and look, fill in a form, book, fill a cart. " +
                          "Also searching a shop or a site like Amazon. task = the whole request with every detail the user gave. Not for simple questions (research_web).",
            RequiredPermissions = new[] { P.BrowserUse }, AiToolName = "use_browser",
            Parameters = openOnPc is null
                ? new[] { Builtin.Str("task", "What to do, with all the user's details", maxLength: 1000) with { Private = true } }
                : new[]
                {
                    Builtin.Str("task", "What to do, with all the user's details", maxLength: 1000) with { Private = true },
                    new ParameterSpec { Name = "open_on_pc", Kind = ParameterKind.Boolean, Required = false, Description = "true when the user wants the result sent or opened on their PC" },
                },
        }, async (ctx, ct) =>
        {
            if (llm() is not { } model || confirm is null) return ActionResult.Fail("Per usare il browser serve Aurora con l'AI configurata");
            if (!await _one.WaitAsync(0, ct)) return ActionResult.Fail("Sto già usando il browser");
            try
            {
                var outcome = await new BrowserAgent(model, browser, confirm, progress).RunAsync(ctx.RequireString("task"), ct);
                var answer = outcome.Answer;
                if (Uri.TryCreate(outcome.Url, UriKind.Absolute, out var end) && end.Scheme is "http" or "https")
                {
                    _last = (end, DateTime.UtcNow);
                    if (openOnPc is not null && (ctx.GetBool("open_on_pc") || IntentRouter.WantsOnPc(ctx.RequireString("task"))))
                        answer += "\n\n" + await SendToPcAsync(end, ct);
                    else if (outcome.Blocked && (openOnPc is not null || openHere is not null))
                    {
                        _offered = (ShopSearch.For(end, outcome.Search), DateTime.UtcNow);
                        answer += "\n\nNel tuo browser la vedi tu, ma io lì non posso leggere né cliccare. " + Offer;
                    }
                }
                return ActionResult.Ok(outcome.Done ? "Compito nel browser finito" : "Compito nel browser fermato", new JsonObject
                {
                    ["steps"] = outcome.Steps, ["done"] = outcome.Done, ["userOnly"] = answer,
                });
            }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
            catch (LlmException e) { return ActionResult.Fail(e.UserMessage ?? "Il modello AI non ha risposto"); }
            finally { _one.Release(); }
        });
    }
}
