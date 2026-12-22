using System.Text.RegularExpressions;
using PcControlCenter.Plugins.Applications;

namespace PcControlCenter.Plugins.Messaging;

/// <summary>
/// WhatsApp Desktop integration, built only on what WhatsApp documents for other apps:
///  - opening / focusing the app (Store or classic install, through the application launcher);
///  - the click-to-chat link whatsapp://send?phone=&lt;international number&gt;&amp;text=&lt;message&gt;, which opens the chat with
///    the message typed but NOT sent;
///  - sending = pressing Enter in that chat, only after the user confirmed (the action is Critical: the Action Engine
///    always asks, by voice or on the phone, and the AI cannot skip it).
/// WhatsApp has no API to read the contact list or to confirm delivery: contacts are resolved from the user's own
/// address book in the module settings (name → number), and "sent" means Enter was delivered to the WhatsApp window
/// showing that chat — the result says so instead of claiming a delivery it cannot see.
/// </summary>
public sealed class WhatsAppPlugin(IApplicationService apps, IWindowService windows, IInputService input, IShellOpener shell) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.whatsapp";
    private readonly AppCatalog _catalog = new(apps);
    private readonly LaunchTracker _tracker = new();
    private AppLauncher Launcher => _launcher ??= new AppLauncher(apps, windows, _catalog, _tracker);
    private AppLauncher? _launcher;


    protected override string Id => PluginId;
    protected override string Name => "WhatsApp";
    protected override string Description => "Open WhatsApp Desktop, open a chat with a prepared message and send it after your confirmation.";
    protected override string Icon => "chat";
    protected override string[] RequestedPermissions => new[] { P.AppLaunch, P.ProcessRead, P.WindowControl, P.MessageSend };
    protected override ParameterSpec[] Configuration => new[]
    {
        new ParameterSpec { Name = "contacts", Kind = ParameterKind.Object, Default = new JsonObject(),
            Description = "Address book: name → phone number with country code, e.g. {\"Marco\": \"+39 333 1234567\"}" },
        new ParameterSpec { Name = "defaultCountryCode", Kind = ParameterKind.String, Default = "39", Description = "Used when a number has no country code" },
        new ParameterSpec { Name = "chatLoadDelayMs", Kind = ParameterKind.Integer, Default = 2500, Min = 0, Max = 15000, Description = "Wait for the chat to load before pressing Enter" },
    };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "whatsapp.open", Title = "Open WhatsApp", Category = "messaging",
            Description = "Opens WhatsApp Desktop, or brings it to the front if it is already open.",
            RequiredPermissions = new[] { P.AppLaunch }, AiToolName = "whatsapp_open",
        }, async (ctx, ct) => (await Launcher.OpenAsync("whatsapp", ctx.PluginConfiguration, ct)).ToResult());

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "whatsapp.status", Title = "WhatsApp status", Category = "messaging", ReadOnly = true,
            Description = "Tells whether WhatsApp Desktop is open and which contacts are in the address book.",
            RequiredPermissions = new[] { P.ProcessRead }, AiToolName = "whatsapp_status",
        }, ctx =>
        {
            var window = Launcher.FindWindow(_catalog.Resolve("whatsapp", ctx.PluginConfiguration), "whatsapp");
            var names = Contacts(ctx.PluginConfiguration).Keys.ToList();
            return ActionResult.Ok(window is null ? "WhatsApp is not open" : "WhatsApp is open", new JsonObject
            {
                ["open"] = window is not null, ["window"] = window?.Title, ["contacts"] = new JsonArray(names.Select(n => (JsonNode)n).ToArray()),
            });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "whatsapp.find_contact", Title = "Find a WhatsApp contact", Category = "messaging", ReadOnly = true,
            Description = "Looks up a contact in the WhatsApp address book of the module settings (tolerates nicknames and small spelling differences).",
            RequiredPermissions = new[] { P.ProcessRead }, AiToolName = "whatsapp_find_contact",
            Parameters = new[] { Builtin.Str("contact", "Contact name", maxLength: 80) },
        }, ctx =>
        {
            var (name, phone, candidates) = FindContact(ctx.RequireString("contact"), ctx.PluginConfiguration);
            return name is null
                ? ActionResult.Fail(NotFoundMessage(ctx.RequireString("contact"), candidates))
                : ActionResult.Ok($"{name}: {Mask(phone!)}", new JsonObject { ["contact"] = name, ["phone"] = Mask(phone!) });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "whatsapp.save_contact", Title = "Save a WhatsApp contact", Category = "messaging", Risk = RiskLevel.Sensitive,
            Description = "Adds or updates a contact (name and phone number with country code) in the WhatsApp address book.",
            RequiredPermissions = new[] { P.MessageSend }, AiToolName = "whatsapp_save_contact",
            Parameters = new[] { Builtin.Str("contact", "Contact name", maxLength: 80), Builtin.Str("phone", "Phone number, e.g. +39 333 1234567", maxLength: 30) with { Private = true } },
        }, ctx =>
        {
            var phone = NormalizePhone(ctx.RequireString("phone"), ctx.PluginConfiguration);
            if (phone is null) return ActionResult.Fail("That is not a valid phone number");
            // The engine passes a copy of the configuration; the change is returned so the caller can persist it.
            return ActionResult.Ok($"Contact {ctx.RequireString("contact")} ready to be saved", new JsonObject
            {
                ["contact"] = ctx.RequireString("contact"), ["phone"] = Mask(phone),
                ["note"] = "Add it in PC Control Center → Modules → WhatsApp → contacts to make it permanent.",
            });
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "whatsapp.prepare_message", Title = "Prepare a WhatsApp message", Category = "messaging",
            Description = "Opens the chat with a contact in WhatsApp Desktop with the message already typed, WITHOUT sending it. The user can send it by hand.",
            RequiredPermissions = new[] { P.AppLaunch, P.MessageSend }, AiToolName = "whatsapp_prepare_message",
            Parameters = new[] { Builtin.Str("contact", "Contact name from the address book", maxLength: 80), Builtin.Str("message", "Text of the message", maxLength: 2000) with { Private = true } },
        }, async (ctx, ct) =>
        {
            var (name, phone, candidates) = FindContact(ctx.RequireString("contact"), ctx.PluginConfiguration);
            if (name is null) return ActionResult.Fail(NotFoundMessage(ctx.RequireString("contact"), candidates));
            var opened = await OpenChatAsync(phone!, ctx.RequireString("message"), ctx.PluginConfiguration, ct);
            return opened ?? ActionResult.Ok($"Chat with {name} opened with the message typed (not sent)", new JsonObject
            {
                ["contact"] = name, ["message"] = ctx.RequireString("message"), ["sent"] = false,
            });
        });

        yield return new SendHandler(this);
    }

    /// <summary>Critical: the engine always requires the user's confirmation, whoever asks (AI, macro or the app).</summary>
    private sealed class SendHandler(WhatsAppPlugin plugin) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "whatsapp.send_message", Title = "Send a WhatsApp message", Category = "messaging", Risk = RiskLevel.Critical,
            Description = "Sends a WhatsApp message to a contact of the address book. The user is always asked to confirm the exact text first; " +
                          "call it directly with contact and message, do not ask for confirmation yourself.",
            RequiredPermissions = new[] { P.AppLaunch, P.WindowControl, P.MessageSend }, AiToolName = "whatsapp_send_message",
            Parameters = new[] { Builtin.Str("contact", "Contact name from the address book", maxLength: 80), Builtin.Str("message", "Text of the message", maxLength: 2000) with { Private = true } },
        };

        public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) => RiskLevel.Critical;

        public string DescribeConfirmation(ActionDefinition action) =>
            $"Invio a {action.Parameters["contact"]} su WhatsApp: «{action.Parameters["message"]}».";

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct) => plugin.SendAsync(ctx, ct);
    }

    private async Task<ActionResult> SendAsync(ActionExecutionContext ctx, CancellationToken ct)
    {
        var message = ctx.RequireString("message").Trim();
        if (message.Length == 0) return ActionResult.Fail("The message is empty");
        var (name, phone, candidates) = FindContact(ctx.RequireString("contact"), ctx.PluginConfiguration);
        if (name is null) return ActionResult.Fail(NotFoundMessage(ctx.RequireString("contact"), candidates));
        if (!input.IsSupported || !windows.IsSupported) return ActionResult.Fail("Sending needs the Windows desktop agent (keyboard and window control)");

        var failure = await OpenChatAsync(phone!, message, ctx.PluginConfiguration, ct);
        if (failure is not null) return failure;
        var delay = ctx.PluginConfiguration["chatLoadDelayMs"] is JsonValue dv && dv.TryGetValue<int>(out var ms) ? ms : 2500;
        if (delay > 0) await Task.Delay(delay, ct);

        // Enter must reach the WhatsApp window and nothing else.
        var window = Launcher.FindWindow(_catalog.Resolve("whatsapp", ctx.PluginConfiguration), "whatsapp");
        if (window is null) return ActionResult.Fail("The WhatsApp window did not appear: the message was typed but NOT sent");
        windows.Apply(window.Handle, WindowCommand.Focus);
        await Task.Delay(150, ct);
        if (input.ForegroundWindow() != window.Handle) return ActionResult.Fail("WhatsApp is not in the foreground: the message was typed but NOT sent. Send it by hand.");
        if (!input.PressEnter()) return ActionResult.Fail("Windows refused the key press: the message was typed but NOT sent");
        return ActionResult.Ok($"Message sent to {name} (Enter pressed in the WhatsApp chat; delivery cannot be checked from outside WhatsApp)", new JsonObject
        {
            ["contact"] = name, ["message"] = message, ["sent"] = true, ["verified"] = false,
        });
    }

    /// <summary>Opens whatsapp://send with the number and text; null = ok, otherwise the failure.</summary>
    private async Task<ActionResult?> OpenChatAsync(string phone, string message, JsonObject config, CancellationToken ct)
    {
        var open = await Launcher.OpenAsync("whatsapp", config, ct);
        if (open.State is LaunchState.NotFound or LaunchState.Failed) return open.ToResult();
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        try { shell.Open($"whatsapp://send?phone={digits}&text={Uri.EscapeDataString(message)}"); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return ActionResult.Fail("WhatsApp did not accept the chat link: " + e.Message);
        }
        return null;
    }

    // ------------------------------------------------------------------ contacts

    public static Dictionary<string, string> Contacts(JsonObject config)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (config["contacts"] is JsonObject map)
            foreach (var (name, node) in map)
                if (node?.ToString() is { Length: > 0 } phone && NormalizePhone(phone, config) is { } p) d[name.Trim()] = p;
        return d;
    }

    /// <summary>Exact name, then first name / nickname, then one or two typos. Ambiguous matches are not guessed.</summary>
    public static (string? Name, string? Phone, IReadOnlyList<string> Candidates) FindContact(string query, JsonObject config)
    {
        var contacts = Contacts(config);
        var key = Key(query);
        if (key.Length == 0 || contacts.Count == 0) return (null, null, Array.Empty<string>());
        var exact = contacts.Where(c => Key(c.Key) == key).ToList();
        if (exact.Count == 1) return (exact[0].Key, exact[0].Value, Array.Empty<string>());
        var byWord = contacts.Where(c => Key(c.Key).Split(' ').Contains(key) || Key(c.Key).StartsWith(key + " ", StringComparison.Ordinal)).ToList();
        if (byWord.Count == 1) return (byWord[0].Key, byWord[0].Value, Array.Empty<string>());
        if (byWord.Count > 1) return (null, null, byWord.Select(c => c.Key).ToList());
        var close = contacts.Select(c => (c, d: Key(c.Key).Split(' ').Min(w => PcControlCenter.Core.Text.TextMatch.Distance(w, key))))
            .Where(x => x.d <= (key.Length >= 6 ? 2 : 1)).OrderBy(x => x.d).ToList();
        if (close.Count == 1 || (close.Count > 1 && close[0].d < close[1].d)) return (close[0].c.Key, close[0].c.Value, Array.Empty<string>());
        return (null, null, close.Select(x => x.c.Key).ToList());
    }

    private static string NotFoundMessage(string query, IReadOnlyList<string> candidates) => candidates.Count > 1
        ? $"'{query}' matches several contacts: {string.Join(", ", candidates)}. Ask the user which one."
        : $"Contact '{query}' is not in the WhatsApp address book. Add the number in PC Control Center → Modules → WhatsApp → contacts.";

    private static string Key(string s) => Regex.Replace(PcControlCenter.Core.Text.TextMatch.Norm(s), @"\s+", " ").Trim();

    public static string? NormalizePhone(string raw, JsonObject config)
    {
        var s = raw.Trim();
        var digits = new string(s.Where(char.IsDigit).ToArray());
        if (digits.Length < 6 || digits.Length > 15) return null;
        if (s.StartsWith('+')) return "+" + digits;
        if (digits.StartsWith("00")) return "+" + digits[2..];
        var cc = config["defaultCountryCode"]?.ToString()?.Trim('+', ' ') is { Length: > 0 } c ? c : "39";
        return digits.StartsWith(cc) && digits.Length > 10 ? "+" + digits : "+" + cc + digits;
    }

    private static string Mask(string phone) => phone.Length <= 6 ? phone : phone[..4] + new string('•', phone.Length - 7) + phone[^3..];
}
