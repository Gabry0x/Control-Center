using System.Net.Http.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Agent.Api;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Security;

namespace PcControlCenter.Agent.Services;

/// <summary>The server's own actions and its console commands.</summary>
public static class ServerSetup
{
    /// <summary>"Accendi il PC", "fammi vedere" and "aggiorna il server": available to Aurora only on the server.</summary>
    public static void RegisterActions(ActionEngine engine, MainPc pc, LiveView view, Func<string> viewBase, Func<CancellationToken, Task> openBrowser,
        ServerUpdate update)
    {
        engine.Register(new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "server.update", Title = "Aggiorna il server", Category = "system", PluginId = CorePlugin.Id, AiToolName = "update_server",
            Description = "Updates the Aurora server (the user's home Linux server you run on) to the latest published version. " +
                          "Use it when the user asks to update the server or yourself. It restarts you for a few minutes.",
        }, (_, ct) => update.StartAsync(ct)));

        engine.Register(new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "pc.wake", Title = "Accendi il PC", Category = "system", PluginId = CorePlugin.Id, AiToolName = "wake_pc",
            Description = "Turns on the user's main PC (Wake-on-LAN) when it is off. Use it when the user asks to switch on the PC.",
        }, (_, ct) => pc.WakeAsync(ct)));

        engine.Register(new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "browser.show", Title = "Mostra il browser sul PC", Category = "web", PluginId = CorePlugin.Id, AiToolName = "show_browser_on_pc",
            Description = "Shows on the main PC, live, the browser Aurora is using on the server, with the pages and carts as they are. " +
                          "Use it when the user asks to see the pages, to sign in to a site in Aurora's browser, or has to finish a payment or a captcha.",
        }, async (_, ct) =>
        {
            if (!view.Available) return ActionResult.Fail("La vista dal vivo non è installata su questo server");
            try { await openBrowser(ct); }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
            return await ShowOnPcAsync(pc, view, viewBase, ct);
        }));
    }

    /// <summary>The server's screen, live, in the main PC's browser; when the PC is off, the address for another device.</summary>
    public static async Task<ActionResult> ShowOnPcAsync(MainPc pc, LiveView view, Func<string> viewBase, CancellationToken ct)
    {
        if (!view.Available) return ActionResult.Fail("La vista dal vivo non è installata su questo server");
        var url = viewBase() + view.NewLink();
        var action = new ActionDefinition { Type = "web.open", Parameters = new JsonObject { ["url"] = url } };
        var opened = await pc.ExecuteAsync(action, ActionSource.User, confirmed: true, ct);
        return opened.IsSuccess
            ? ActionResult.Ok("Ho aperto sul PC il browser del server, dal vivo (la prima volta il browser del PC avvisa del certificato: è quello del tuo server)")
            : ActionResult.Ok("Il PC non è raggiungibile: dai all'utente l'indirizzo in url, da aprire con un dispositivo di casa (vale due ore)",
                new JsonObject { ["url"] = url });
    }

    public static bool IsCommand(string[] args) => args.Length > 0 && args[0] is "link" or "pair" or "callback" or "import" or "password";

    /// <summary>
    /// link: pairs the server with the main PC. pair: shows the QR code for a phone or tablet. callback: finishes a
    /// sign-in (ChatGPT, Google) whose browser page ended on a 127.0.0.1 address on another computer.
    /// </summary>
    public static async Task<int> RunCommandAsync(string[] args, AgentOptions options, TextWriter output)
    {
        try
        {
            switch (args[0])
            {
                case "link":
                {
                    var host = Value(args, "--host");
                    var code = Value(args, "--code");
                    if (host is null || code is null) { output.WriteLine("Uso: link --host <indirizzo del PC> --code <codice> [--port 5287] [--fingerprint <impronta>]"); return 2; }
                    var port = int.TryParse(Value(args, "--port"), out var p) ? p : 5287;
                    using var pc = new MainPc(options.DataDirectory);
                    var linked = await pc.LinkAsync(host, port, code, Value(args, "--fingerprint"), CancellationToken.None);
                    output.WriteLine($"Collegato a {linked.Name} ({linked.Host}). Impronta del certificato: {linked.Fingerprint}");
                    output.WriteLine(linked.Mac is null ? "Scheda di rete non ancora letta: ci pensa il server." : $"Scheda di rete per l'accensione: {linked.Mac}");
                    return 0;
                }
                case "import":
                {
                    var code = Value(args, "--code");
                    using var pc = new MainPc(options.DataDirectory);
                    if (code is null || pc.Settings is null) { output.WriteLine("Prima collega il PC (link), poi: import --code <codice di copia>"); return 2; }
                    var files = await pc.ImportAsync(code, CancellationToken.None);
                    output.WriteLine($"Copiati dal PC: {string.Join(", ", files)}");
                    output.WriteLine("Riavvia Aurora per usarli: sudo docker compose restart agent");
                    return 0;
                }
                case "password":
                {
                    output.Write("Nuova password della pagina del server (almeno 8 caratteri): ");
                    var first = ReadSecret();
                    output.WriteLine();
                    output.Write("Ripetila: ");
                    var second = ReadSecret();
                    output.WriteLine();
                    if (first != second) { output.WriteLine("Le due password non coincidono."); return 1; }
                    new WebDoor(options.DataDirectory).SetPassword(first);
                    output.WriteLine("Password salvata.");
                    return 0;
                }
                case "pair":
                {
                    var token = await File.ReadAllTextAsync(ServerMode.LocalTokenPath(options.DataDirectory));
                    using var handler = new SocketsHttpHandler { SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true } }; // loopback
                    using var http = new HttpClient(handler);
                    using var request = new HttpRequestMessage(HttpMethod.Get, $"{(options.UseHttps ? "https" : "http")}://127.0.0.1:{options.Port}/local/pairing");
                    request.Headers.Add(ServerMode.LocalTokenHeader, token.Trim());
                    using var response = await http.SendAsync(request);
                    response.EnsureSuccessStatusCode();
                    var uri = (await response.Content.ReadFromJsonAsync<JsonObject>())!["uri"]!.GetValue<string>();
                    using var qr = new QRCoder.QRCodeGenerator().CreateQrCode(uri, QRCoder.QRCodeGenerator.ECCLevel.L);
                    output.WriteLine(new QRCoder.AsciiQRCode(qr).GetGraphic(1));
                    output.WriteLine("Inquadra il QR con l'app (vale 10 minuti, un solo dispositivo). In alternativa:");
                    output.WriteLine(uri);
                    return 0;
                }
                default:
                {
                    // Only this server's own sign-in listeners on the loopback interface are ever called.
                    if (args.Length < 2 || !Uri.TryCreate(args[1], UriKind.Absolute, out var url) || url.Scheme != "http" || !url.IsLoopback)
                    {
                        output.WriteLine("Uso: callback \"http://localhost:…\" (l'indirizzo rimasto nel browser dopo l'accesso)");
                        return 2;
                    }
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                    using var response = await http.GetAsync(url);
                    output.WriteLine(response.IsSuccessStatusCode ? "Accesso completato." : "Accesso non riuscito: ripeti il collegamento dall'app.");
                    return response.IsSuccessStatusCode ? 0 : 1;
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
            output.WriteLine("Non riuscito: " + e.Message);
            return 1;
        }
    }

    /// <summary>Typed without showing it on the screen (and never on the command line, which is remembered).</summary>
    private static string ReadSecret()
    {
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var text = new System.Text.StringBuilder();
        while (Console.ReadKey(intercept: true) is var key && key.Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
            else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
        }
        return text.ToString();
    }

    private static string? Value(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
