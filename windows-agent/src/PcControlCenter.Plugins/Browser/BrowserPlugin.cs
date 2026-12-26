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
    Action<BrowserProgress>? progress = null) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.browser";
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

    private readonly SemaphoreSlim _one = new(1, 1);

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "browser.task", Title = "Use the browser", Category = "browser", Timeout = TimeSpan.FromMinutes(15),
            Description = "Does a task on web sites in a browser: open a site and look, fill in a form, book, fill a cart. " +
                          "Also searching a shop or a site like Amazon. task = the whole request with every detail the user gave. Not for simple questions (research_web).",
            RequiredPermissions = new[] { P.BrowserUse }, AiToolName = "use_browser",
            Parameters = new[] { Builtin.Str("task", "What to do, with all the user's details", maxLength: 1000) with { Private = true } },
        }, async (ctx, ct) =>
        {
            if (llm() is not { } model || confirm is null) return ActionResult.Fail("Per usare il browser serve Aurora con l'AI configurata");
            if (!await _one.WaitAsync(0, ct)) return ActionResult.Fail("Sto già usando il browser");
            try
            {
                var outcome = await new BrowserAgent(model, browser, confirm, progress).RunAsync(ctx.RequireString("task"), ct);
                return ActionResult.Ok(outcome.Done ? "Compito nel browser finito" : "Compito nel browser fermato", new JsonObject
                {
                    ["steps"] = outcome.Steps, ["done"] = outcome.Done, ["userOnly"] = outcome.Answer,
                });
            }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
            catch (LlmException e) { return ActionResult.Fail(e.UserMessage ?? "Il modello AI non ha risposto"); }
            finally { _one.Release(); }
        });
    }
}
