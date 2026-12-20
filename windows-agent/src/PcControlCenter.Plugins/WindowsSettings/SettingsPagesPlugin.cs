using PcControlCenter.Core.Text;

namespace PcControlCenter.Plugins.WindowsSettings;

/// <summary>A Windows Settings page that can be opened directly (documented <c>ms-settings:</c> URI).</summary>
public sealed record SettingsPage(string Id, string Title, string Uri, string[] Words);

/// <summary>
/// "Cerca le impostazioni Bluetooth": finds and opens a page of Windows Settings. The pages are a fixed catalog of
/// <c>ms-settings:</c> URIs available on Windows 10 and 11, so nothing from the request reaches the shell except the
/// choice of a page from this list.
/// </summary>
public sealed class SettingsPagesPlugin(IShellOpener shell) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.settings";

    protected override string Id => PluginId;
    protected override string Name => "Impostazioni di Windows";
    protected override string Description => "Find and open Windows Settings pages (Bluetooth, display, sound, Wi-Fi, updates…).";
    protected override string Icon => "settings";
    protected override string[] RequestedPermissions => new[] { P.AppLaunch };

    public static readonly IReadOnlyList<SettingsPage> Pages = new SettingsPage[]
    {
        new("bluetooth", "Bluetooth e dispositivi", "ms-settings:bluetooth", new[] { "bluetooth", "cuffie bluetooth", "associa", "accoppia" }),
        new("devices", "Dispositivi collegati", "ms-settings:connecteddevices", new[] { "dispositivi", "periferiche", "usb" }),
        new("display", "Schermo", "ms-settings:display", new[] { "schermo", "display", "monitor", "risoluzione", "scala", "luminosita", "hdr", "frequenza" }),
        new("nightlight", "Luce notturna", "ms-settings:nightlight", new[] { "luce notturna", "luce blu", "night light" }),
        new("sound", "Audio", "ms-settings:sound", new[] { "audio", "suono", "volume", "altoparlanti", "uscita audio", "microfono", "input audio" }),
        new("notifications", "Notifiche", "ms-settings:notifications", new[] { "notifiche", "non disturbare" }),
        new("power", "Alimentazione e sospensione", "ms-settings:powersleep", new[] { "alimentazione", "sospensione", "risparmio energia", "spegnimento schermo" }),
        new("battery", "Batteria", "ms-settings:batterysaver", new[] { "batteria", "risparmio batteria" }),
        new("storage", "Archiviazione", "ms-settings:storagesense", new[] { "archiviazione", "spazio", "disco", "memoria disco", "pulizia" }),
        new("multitasking", "Multitasking", "ms-settings:multitasking", new[] { "multitasking", "snap", "affianca finestre", "desktop virtuali" }),
        new("clipboard", "Appunti", "ms-settings:clipboard", new[] { "appunti", "cronologia appunti" }),
        new("about", "Informazioni sul PC", "ms-settings:about", new[] { "informazioni", "info pc", "nome pc", "specifiche", "versione windows" }),
        new("network", "Stato della rete", "ms-settings:network-status", new[] { "rete", "internet", "connessione" }),
        new("wifi", "Wi-Fi", "ms-settings:network-wifi", new[] { "wifi", "wi fi", "wireless", "reti wifi" }),
        new("ethernet", "Ethernet", "ms-settings:network-ethernet", new[] { "ethernet", "cavo di rete", "lan" }),
        new("vpn", "VPN", "ms-settings:network-vpn", new[] { "vpn" }),
        new("proxy", "Proxy", "ms-settings:network-proxy", new[] { "proxy" }),
        new("hotspot", "Hotspot mobile", "ms-settings:network-mobilehotspot", new[] { "hotspot", "condivisione connessione" }),
        new("background", "Sfondo", "ms-settings:personalization-background", new[] { "sfondo", "wallpaper", "personalizzazione" }),
        new("colors", "Colori", "ms-settings:colors", new[] { "colori", "tema scuro", "modalita scura", "colore accento" }),
        new("themes", "Temi", "ms-settings:themes", new[] { "temi", "tema" }),
        new("lockscreen", "Schermata di blocco", "ms-settings:lockscreen", new[] { "schermata di blocco", "blocco schermo" }),
        new("taskbar", "Barra delle applicazioni", "ms-settings:taskbar", new[] { "barra delle applicazioni", "taskbar" }),
        new("fonts", "Tipi di carattere", "ms-settings:fonts", new[] { "font", "caratteri" }),
        new("apps", "App installate", "ms-settings:appsfeatures", new[] { "app installate", "disinstalla", "programmi installati", "app e funzionalita" }),
        new("defaultapps", "App predefinite", "ms-settings:defaultapps", new[] { "app predefinite", "browser predefinito", "apri con" }),
        new("startupapps", "App all'avvio", "ms-settings:startupapps", new[] { "avvio", "app all avvio", "esecuzione automatica" }),
        new("accounts", "Account", "ms-settings:yourinfo", new[] { "account", "profilo" }),
        new("signin", "Opzioni di accesso", "ms-settings:signinoptions", new[] { "accesso", "pin", "password", "windows hello", "impronta" }),
        new("datetime", "Data e ora", "ms-settings:dateandtime", new[] { "data", "ora", "orario", "fuso orario" }),
        new("language", "Lingua e area geografica", "ms-settings:regionlanguage", new[] { "lingua", "area geografica", "tastiera lingua" }),
        new("mouse", "Mouse e touchpad", "ms-settings:mousetouchpad", new[] { "mouse", "touchpad", "puntatore" }),
        new("keyboard", "Tastiera", "ms-settings:keyboard", new[] { "tastiera" }),
        new("printers", "Stampanti e scanner", "ms-settings:printers", new[] { "stampante", "stampanti", "scanner" }),
        new("gamebar", "Xbox Game Bar", "ms-settings:gaming-gamebar", new[] { "game bar", "gaming", "giochi", "xbox" }),
        new("privacy", "Privacy e sicurezza", "ms-settings:privacy", new[] { "privacy", "sicurezza" }),
        new("microphone", "Privacy del microfono", "ms-settings:privacy-microphone", new[] { "permessi microfono", "accesso microfono" }),
        new("camera", "Privacy della fotocamera", "ms-settings:privacy-webcam", new[] { "fotocamera", "webcam", "permessi fotocamera" }),
        new("update", "Windows Update", "ms-settings:windowsupdate", new[] { "aggiornamenti", "windows update", "update" }),
        new("troubleshoot", "Risoluzione dei problemi", "ms-settings:troubleshoot", new[] { "risoluzione problemi", "problemi" }),
        new("recovery", "Ripristino", "ms-settings:recovery", new[] { "ripristino", "reimposta pc" }),
        new("backup", "Backup", "ms-settings:backup", new[] { "backup" }),
    };

    /// <summary>Pages matching the words, best first (id, title, or keywords; accents and case ignored).</summary>
    public static IReadOnlyList<SettingsPage> Find(string query, int max = 5)
    {
        var q = TextMatch.Norm(query);
        foreach (var filler in new[] { "impostazioni di", "impostazioni del", "impostazioni della", "impostazioni", "settings", "pagina", "apri", "cerca", "le ", "il ", "la ", "di " })
            if (q.StartsWith(filler, StringComparison.Ordinal)) q = q[filler.Length..].Trim();
        if (q.Length < 2) return Array.Empty<SettingsPage>();
        int Score(SettingsPage p)
        {
            if (p.Id == q || TextMatch.Norm(p.Title) == q) return 100;
            var best = 0;
            foreach (var w in p.Words.Select(TextMatch.Norm).Append(TextMatch.Norm(p.Title)))
            {
                if (w == q) best = Math.Max(best, 90);
                else if (q.Contains(w, StringComparison.Ordinal)) best = Math.Max(best, 60 + w.Length);
                else if (w.StartsWith(q, StringComparison.Ordinal) && q.Length >= 3) best = Math.Max(best, 50);
                else if (q.Length >= 5 && w.Length >= 5 && TextMatch.Distance(q, w) <= 1) best = Math.Max(best, 40);
            }
            return best;
        }
        return Pages.Select(p => (p, s: Score(p))).Where(x => x.s > 0).OrderByDescending(x => x.s).Take(max).Select(x => x.p).ToList();
    }

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "windows.find_settings", Title = "Find Windows settings", Category = "system", ReadOnly = true,
            Description = "Finds Windows Settings pages matching some words (e.g. bluetooth, risoluzione, app all'avvio).",
            RequiredPermissions = new[] { P.AppLaunch }, AiToolName = "find_windows_settings",
            Parameters = new[] { Builtin.Str("query", "What to look for", maxLength: 80) },
        }, ctx =>
        {
            var found = Find(ctx.RequireString("query"));
            return ActionResult.Ok(found.Count == 0 ? "No settings page matches" : $"{found.Count} page(s)",
                new JsonArray(found.Select(p => (JsonNode)new JsonObject { ["page"] = p.Id, ["title"] = p.Title }).ToArray()));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "windows.open_settings", Title = "Open Windows settings", Category = "system",
            Description = "Opens a Windows Settings page by id or words (bluetooth, display, sound, wifi, update, startupapps…).",
            RequiredPermissions = new[] { P.AppLaunch }, AiToolName = "open_windows_settings",
            Parameters = new[] { Builtin.Str("page", "Page id or words, e.g. bluetooth", maxLength: 80) },
        }, ctx =>
        {
            var query = ctx.RequireString("page");
            var page = Find(query, 1).FirstOrDefault();
            if (page is null) return ActionResult.Fail($"No Windows Settings page matches '{query}'");
            shell.Open(page.Uri);
            return ActionResult.Ok($"Opened {page.Title}", new JsonObject { ["page"] = page.Id, ["title"] = page.Title });
        });
    }
}
