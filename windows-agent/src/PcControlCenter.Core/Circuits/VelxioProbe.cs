using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Circuits;

/// <summary>The simulator's own circuit check refused to start the design (too much current, a short…).</summary>
public sealed class CircuitRejectedException(string message) : Exception(message);

/// <summary>Runs a project in the simulator and says what it showed (tests: fake).</summary>
public interface ICircuitProbe
{
    Task<IReadOnlyList<Observation>> ObserveAsync(string vlxFile, CircuitDesign design, CancellationToken ct);
}

/// <summary>
/// Opens Velxio in a hidden Edge (or Chrome) through the DevTools protocol, imports the project, starts it and reads
/// LEDs, servos, voltmeters and the serial monitor from the page, also with the buttons held down.
/// </summary>
public sealed class VelxioProbe(string url = VelxioSimulator.Url, string? browser = null, params string[] browserArgs) : ICircuitProbe
{
    /// <summary>Where the simulator is, asked at each run; null = the address given to the constructor.</summary>
    public Func<string>? Address { get; init; }

    public TimeSpan Wait { get; init; } = TimeSpan.FromMinutes(10);

    private static string? Installed() => new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
        .Select(Environment.GetFolderPath).Where(d => d.Length > 0)
        .SelectMany(d => new[] { Path.Combine(d, "Microsoft", "Edge", "Application", "msedge.exe"), Path.Combine(d, "Google", "Chrome", "Application", "chrome.exe") })
        .FirstOrDefault(File.Exists);

    public async Task<IReadOnlyList<Observation>> ObserveAsync(string vlxFile, CircuitDesign design, CancellationToken ct)
    {
        var exe = browser ?? Installed() ?? throw new InvalidOperationException("Per controllare la simulazione serve Edge o Chrome");
        var profile = Directory.CreateTempSubdirectory("pcc-velxio-").FullName;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Wait);
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "--headless=new", "--remote-debugging-port=0", "--user-data-dir=" + profile, "--no-first-run",
                     "--disable-component-update", "--disable-background-networking", "--mute-audio",
                     "--window-size=1500,900" }.Concat(browserArgs).Append("about:blank"))
            psi.ArgumentList.Add(a);
        Process? process = null;
        try
        {
            process = Process.Start(psi)!;
            using var socket = new ClientWebSocket();
            await socket.ConnectAsync(await PageAsync(profile, limit.Token), limit.Token);
            var page = new Session(socket);
            await page.SendAsync("Page.navigate", new JsonObject { ["url"] = (Address?.Invoke() ?? url) + "/editor" }, limit.Token);
            await page.EvaluateAsync("(async()=>{while(!document.querySelector('input[type=file][accept*=\".vlx\"]')||!document.querySelector('.tb-btn-run'))" +
                "await new Promise(r=>setTimeout(r,200));return 1})()", limit.Token);
            var root = (await page.SendAsync("DOM.getDocument", new JsonObject(), limit.Token))["root"]!["nodeId"]!.GetValue<int>();
            var input = await page.SendAsync("DOM.querySelector", new JsonObject { ["nodeId"] = root, ["selector"] = "input[type=file][accept*=\".vlx\"]" }, limit.Token);
            await page.SendAsync("DOM.setFileInputFiles", new JsonObject { ["nodeId"] = input["nodeId"]!.GetValue<int>(), ["files"] = new JsonArray(Path.GetFullPath(vlxFile)) }, limit.Token);
            var result = await page.EvaluateAsync(Script(design), limit.Token);
            return Read(result);
        }
        catch (Exception e) when (e is WebSocketException or JsonException or HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Non sono riuscita a controllare la simulazione nel browser");
        }
        finally
        {
            try { process?.Kill(entireProcessTree: true); process?.WaitForExit(5000); } catch (InvalidOperationException) { }
            process?.Dispose();
            try { Directory.Delete(profile, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The browser writes its port in the profile folder.</summary>
    private static async Task<Uri> PageAsync(string profile, CancellationToken ct)
    {
        var file = Path.Combine(profile, "DevToolsActivePort");
        using var http = new HttpClient();
        while (true)
        {
            try
            {
                var port = int.Parse(File.ReadLines(file).First(), System.Globalization.CultureInfo.InvariantCulture);
                var targets = JsonNode.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/json/list", ct)) as JsonArray;
                if (targets?.FirstOrDefault(t => t?["type"]?.ToString() == "page")?["webSocketDebuggerUrl"]?.ToString() is { } ws) return new Uri(ws);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or FormatException or HttpRequestException) { }
            await Task.Delay(200, ct);
        }
    }

    /// <summary>Runs in the page. Names come from the design and go in as JSON, never as code.</summary>
    private static string Script(CircuitDesign d)
    {
        var options = new JsonObject
        {
            ["board"] = d.Board is not null,
            ["parts"] = new JsonArray(d.Parts.Where(p => p.Type is "led" or "buzzer" or "servo" or "stepper-motor").Select(p => (JsonNode)p.Id).ToArray()),
            ["displays"] = new JsonArray(d.Parts.Where(p => p.Type.StartsWith("lcd", StringComparison.Ordinal)).Select(p => (JsonNode)p.Id).ToArray()),
            ["meters"] = new JsonArray(d.Parts.Where(p => p.Type is "instr-voltmeter" or "instr-ammeter").Select(p => (JsonNode)p.Id).ToArray()),
            ["presses"] = new JsonArray(new string?[] { null }.Concat(d.Checks.Select(c => c.Press)).Distinct().Select(p => (JsonNode?)p).ToArray()),
        };
        return """
            (async o => {
              const sleep = ms => new Promise(r => setTimeout(r, ms));
              const part = id => document.querySelector(`[data-component-id="${CSS.escape(id)}"]`);
              const serial = () => [...document.querySelectorAll('pre')].map(p => p.textContent).join('');
              await sleep(1500);
              if (o.board) {
                const run = document.querySelector('.tb-btn-run');
                run.click();
                const stop = () => document.querySelector('.tb-btn-stop');
                const refusal = () => [...document.querySelectorAll('h2')].find(h => h.textContent === 'Circuit verification')?.parentElement;
                for (let i = 0; i < 2400 && !(stop() && !stop().disabled); i++) {
                  if (refusal()) return { rejected: refusal().querySelector('ul')?.textContent.slice(0, 800) ?? '' };
                  await sleep(250);
                }
                if (!(stop() && !stop().disabled)) return { error: 'La simulazione non è partita' };
                document.querySelector('button.canvas-serial-btn:not(.canvas-serial-btn-active)')?.click();
              }
              await sleep(1500);
              const phases = [];
              for (const press of o.presses) {
                const button = press && part(press)?.querySelector('wokwi-pushbutton,wokwi-pushbutton-6mm');
                if (press && !button) continue;
                const from = press ? serial().length : 0;
                button?.dispatchEvent(new CustomEvent('button-press'));
                await sleep(500);
                const parts = Object.fromEntries(o.parts.map(id => [id, []]));
                for (let i = 0; i < 50; i++) {
                  for (const id of o.parts) {
                    const e = part(id)?.querySelector('wokwi-led,wokwi-buzzer,wokwi-servo,wokwi-stepper-motor');
                    if (e) parts[id].push(e.tagName === 'WOKWI-SERVO' || e.tagName === 'WOKWI-STEPPER-MOTOR' ? Number(e.angle) : (e.tagName === 'WOKWI-BUZZER' ? e.hasSignal : e.value) ? 1 : 0);
                  }
                  await sleep(100);
                }
                const meters = Object.fromEntries(o.meters.map(id => [id, part(id)?.textContent ?? '']));
                const displays = Object.fromEntries(o.displays.map(id => [id,
                  Array.from(part(id)?.querySelector('wokwi-lcd1602,wokwi-lcd2004')?.characters ?? [], c => String.fromCharCode(c)).join('')]));
                phases.push({ press, serial: serial().slice(from).slice(-4000), parts, meters, displays });
                button?.dispatchEvent(new CustomEvent('button-release'));
                await sleep(300);
              }
              return { phases };
            })(
            """ + options.ToJsonString() + ")";
    }

    private static IReadOnlyList<Observation> Read(JsonNode? result)
    {
        if (result?["rejected"]?.ToString() is { } refused) throw new CircuitRejectedException(refused);
        if (result?["error"]?.ToString() is { } error) throw new InvalidOperationException(error);
        return (result?["phases"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(o => new Observation(
            o["press"]?.ToString(), o["serial"]?.ToString() ?? "",
            (o["parts"] as JsonObject ?? new JsonObject()).ToDictionary(p => p.Key,
                p => (IReadOnlyList<double>)(p.Value as JsonArray ?? new JsonArray()).Select(v => v?.GetValue<double>() ?? 0).ToList()),
            Words(o["meters"])) { Displays = Words(o["displays"]) }).ToList();
    }

    private static Dictionary<string, string> Words(JsonNode? node) =>
        (node as JsonObject ?? new JsonObject()).ToDictionary(m => m.Key, m => m.Value?.ToString() ?? "");

    /// <summary>One DevTools connection: commands in order, events ignored.</summary>
    private sealed class Session(ClientWebSocket socket)
    {
        private int _id;

        public async Task<JsonObject> SendAsync(string method, JsonObject args, CancellationToken ct)
        {
            var id = ++_id;
            var message = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = args }.ToJsonString();
            await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, ct);
            var buffer = new byte[16 * 1024];
            while (true)
            {
                using var data = new MemoryStream();
                WebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (part.MessageType == WebSocketMessageType.Close) throw new WebSocketException("closed");
                    data.Write(buffer, 0, part.Count);
                }
                while (!part.EndOfMessage);
                var reply = JsonNode.Parse(Encoding.UTF8.GetString(data.ToArray())) as JsonObject;
                if (reply?["id"]?.GetValue<int>() != id) continue;
                return reply["result"] as JsonObject ?? throw new InvalidOperationException("Il browser ha risposto con un errore");
            }
        }

        public async Task<JsonNode?> EvaluateAsync(string expression, CancellationToken ct)
        {
            var r = await SendAsync("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["awaitPromise"] = true, ["returnByValue"] = true }, ct);
            if (r["exceptionDetails"] is not null) throw new InvalidOperationException("La pagina del simulatore non è come previsto");
            return r["result"]?["value"];
        }
    }
}
