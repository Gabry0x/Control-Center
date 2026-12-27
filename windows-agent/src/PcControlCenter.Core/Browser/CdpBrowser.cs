using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Browser;

/// <summary>
/// Drives the Chrome (or Edge) already installed, over its DevTools protocol, with a profile of Aurora's own: nothing is
/// installed and nothing stays in memory once the window is closed. The window is visible, so the user sees what happens.
/// </summary>
public sealed class CdpBrowserLauncher(string profileDirectory, Func<string?>? executable = null) : IBrowserLauncher
{
    /// <summary>True when the address may be loaded (public internet only).</summary>
    public Func<Uri, CancellationToken, Task<bool>> IsAllowed { get; init; } = (_, _) => Task.FromResult(false);
    public IReadOnlyList<string> ExtraArguments { get; init; } = Array.Empty<string>();
    /// <summary>
    /// Close a window left open after this long without Aurora or the user using it, to free its memory (the server).
    /// Null = it stays until the user closes it (the PC).
    /// </summary>
    public TimeSpan? CloseAfterIdle { get; init; }
    /// <summary>True while somebody is looking at the window (the server's live view).</summary>
    public Func<bool>? InUse { get; init; }
    private CancellationTokenSource? _idle;

    private void StartIdleClose(CdpSession session) => StartIdleClose(() => session.Alive, session.ShutdownAsync);

    private void StartIdleClose(Func<bool> alive, Func<Task> close)
    {
        if (CloseAfterIdle is not { } idle) return;
        _idle?.Cancel();
        var cancel = _idle = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                var since = Environment.TickCount64;
                var step = TimeSpan.FromMilliseconds(Math.Clamp(idle.TotalMilliseconds / 10, 20, 15_000));
                while (alive() && Environment.TickCount64 - since < idle.TotalMilliseconds)
                {
                    await Task.Delay(step, cancel.Token);
                    if (InUse?.Invoke() == true) since = Environment.TickCount64;
                }
                cancel.Token.ThrowIfCancellationRequested();
                await close();
            }
            catch (OperationCanceledException) { }
        });
    }

    private string? Executable => (executable ?? FindInstalled)();
    public bool IsAvailable => Executable is not null;

    public static string? FindInstalled()
    {
        var roots = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData }
            .Select(Environment.GetFolderPath).Where(d => d.Length > 0).ToList();
        // Chrome first (the user's choice), Edge when Chrome is not installed.
        var candidates = roots.Select(d => Path.Combine(d, "Google", "Chrome", "Application", "chrome.exe"))
            .Concat(roots.Select(d => Path.Combine(d, "Microsoft", "Edge", "Application", "msedge.exe"))).ToList();
        if (!OperatingSystem.IsWindows()) candidates.AddRange(new[] { "/usr/bin/google-chrome", "/usr/bin/chromium", "/usr/bin/chromium-browser", "/usr/bin/microsoft-edge" });
        return candidates.FirstOrDefault(File.Exists);
    }

    private CdpSession? _live;
    private Process? _process;
    /// <summary>The window of "accedi a mano": an ordinary browser, which this code does not drive.</summary>
    private Process? _manual;
    private bool ManualOpen => _manual is { HasExited: false };

    /// <summary>
    /// Opens Aurora's profile in an ordinary window, with nothing controlling it, for the user to sign in: Google and
    /// others refuse a sign-in in a browser driven by a program. What is signed in there stays for Aurora's tasks.
    /// </summary>
    public async Task SignInAsync(Uri? site, CancellationToken ct)
    {
        await _starting.WaitAsync(ct);
        try
        {
            var exe = Executable ?? throw new InvalidOperationException("Chrome o Edge non trovato");
            if (_live is { Alive: true, Busy: true }) throw new InvalidOperationException("Sto usando il browser: aspetta che finisca e richiedimelo.");
            // Two browsers cannot share a profile: the driven one saves and closes first.
            if (!ManualOpen)
            {
                await ShutdownAsync();
                await ExitedAsync(_process, ct);
            }
            Directory.CreateDirectory(profileDirectory);
            KeepSignedIn();
            var start = new ProcessStartInfo { UseShellExecute = false, FileName = exe };
            foreach (var a in new[] { "--user-data-dir=" + profileDirectory, "--no-first-run", "--no-default-browser-check",
                         "--disable-sync", "--disable-background-mode" }.Concat(ExtraArguments))
                start.ArgumentList.Add(a);
            if (site is not null) start.ArgumentList.Add(site.AbsoluteUri);
            var process = Process.Start(start) ?? throw new InvalidOperationException("Il browser non si è avviato");
            // With the window already open, the new process only hands it the address and ends.
            if (ManualOpen) return;
            _manual = process;
            if (CloseAfterIdle is not null) StartIdleClose(() => ManualOpen, () => CloseManualAsync(CancellationToken.None));
        }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("Il browser non si è avviato"); }
        finally { _starting.Release(); }
    }

    /// <summary>Asks the sign-in window to close, so that it saves what was signed in.</summary>
    private async Task CloseManualAsync(CancellationToken ct)
    {
        if (_manual is not { HasExited: false } manual) return;
        if (OperatingSystem.IsWindows()) manual.CloseMainWindow();
        else { using var term = Process.Start("kill", new[] { "-TERM", manual.Id.ToString() }); }
        await ExitedAsync(manual, ct);
    }

    private static async Task ExitedAsync(Process? process, CancellationToken ct)
    {
        if (process is null) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    /// <summary>
    /// The browser is driven through a pair of private pipes handed to it when it starts: there is no network port, so
    /// no other device and no other program can connect to it and read or use the accounts signed in there.
    /// </summary>
    public async Task<IBrowserSession> LaunchAsync(CancellationToken ct)
    {
        // One browser per profile, also when a task and "show me" start it together.
        await _starting.WaitAsync(ct);
        try { return await StartAsync(ct); }
        finally { _starting.Release(); }
    }

    private readonly SemaphoreSlim _starting = new(1, 1);

    /// <summary>Opens the window for the user (to sign in to sites), if it is not already there.</summary>
    public async Task ShowAsync(CancellationToken ct)
    {
        if (_live is { Alive: true } || ManualOpen) return;
        var session = await LaunchAsync(ct);
        session.KeepOpen = true;
        await session.DisposeAsync();
    }

    /// <summary>Closes the browser cleanly (it saves its sign-ins).</summary>
    public async Task ShutdownAsync()
    {
        _idle?.Cancel();
        await CloseManualAsync(CancellationToken.None);
        if (_live is { } session) await session.ShutdownAsync();
    }

    /// <summary>
    /// When the browser is closed to save memory, sites that only give a "session" sign-in must stay signed in: the
    /// browser is told to carry on where it left off.
    /// </summary>
    private void KeepSignedIn()
    {
        var path = Path.Combine(profileDirectory, "Default", "Preferences");
        try
        {
            var prefs = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject() : new JsonObject();
            if (prefs["session"] is not JsonObject session) prefs["session"] = session = new JsonObject();
            session["restore_on_startup"] = 1;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, prefs.ToJsonString());
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { }
    }

    private async Task<IBrowserSession> StartAsync(CancellationToken ct)
    {
        _idle?.Cancel();
        if (ManualOpen)
        {
            // On the server nobody may be able to close it: a new task means the sign-in is over. On the PC it is the
            // user's window, and they close it.
            if (CloseAfterIdle is null)
                throw new InvalidOperationException("Hai aperta la finestra di accesso di Aurora: quando hai finito chiudila e richiedimelo.");
            await CloseManualAsync(ct);
        }
        // A window left open for the user by an earlier task is used again.
        if (_live is { Alive: true } running)
        {
            running.Reused = true;
            await running.BeginAsync(ct);
            return running;
        }
        var exe = Executable ?? throw new InvalidOperationException("Chrome o Edge non trovato");
        Directory.CreateDirectory(profileDirectory);
        if (CloseAfterIdle is not null) KeepSignedIn();
        var toBrowser = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var fromBrowser = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        var reads = toBrowser.GetClientHandleAsString();
        var writes = fromBrowser.GetClientHandleAsString();
        var arguments = new List<string> { "--remote-debugging-pipe", "--user-data-dir=" + profileDirectory, "--no-first-run",
            "--no-default-browser-check", "--disable-sync", "--disable-background-mode" };
        arguments.AddRange(ExtraArguments);
        var start = new ProcessStartInfo { UseShellExecute = false };
        if (OperatingSystem.IsWindows())
        {
            start.FileName = exe;
            arguments.Add($"--remote-debugging-io-pipes={reads},{writes}");
        }
        else
        {
            // Elsewhere the browser expects the pipes as file descriptors 3 and 4.
            start.FileName = "/bin/bash";
            foreach (var a in new[] { "-c", "exec {r}<&$1 {w}>&$2; exec 3<&$r 4>&$w; shift 2; exec \"$@\"", "bash", reads, writes, exe })
                start.ArgumentList.Add(a);
        }
        arguments.Add("about:blank");
        foreach (var a in arguments) start.ArgumentList.Add(a);
        var session = new CdpSession(toBrowser, fromBrowser, IsAllowed);
        session.LeftOpen = () => StartIdleClose(session);
        try
        {
            _process = Process.Start(start);
            toBrowser.DisposeLocalCopyOfClientHandle();
            fromBrowser.DisposeLocalCopyOfClientHandle();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            session.Listen();
            await session.BeginAsync(timeout.Token);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            session.Close();
            throw new InvalidOperationException("Il browser non si è avviato. Se una finestra di Aurora è rimasta aperta, chiudila.");
        }
        return _live = session;
    }
}

internal sealed class CdpSession(Stream input, Stream output, Func<Uri, CancellationToken, Task<bool>> isAllowed) : IBrowserSession
{
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly ConcurrentDictionary<string, bool> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly CancellationTokenSource _closed = new();
    private int _nextId;
    private string _target = "", _session = "";
    private long _postUntil;

    public bool KeepOpen { get; set; }
    /// <summary>A task is using it right now.</summary>
    public bool Busy { get; private set; }
    /// <summary>The window was already open (left to the user): only the tab of this task is closed.</summary>
    public bool Reused { get; set; }
    public void AllowFormPost(TimeSpan? window = null) =>
        Volatile.Write(ref _postUntil, Environment.TickCount64 + (long)(window ?? TimeSpan.FromSeconds(8)).TotalMilliseconds);

    public bool Alive => !_closed.IsCancellationRequested;
    /// <summary>A task ended and left the window to the user.</summary>
    public Action? LeftOpen { get; set; }

    /// <summary>Closes the whole browser; what it saved (sign-ins, carts) stays in its profile.</summary>
    public async Task ShutdownAsync()
    {
        if (!Alive) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        // Only an empty tab is left, so the next start does not load the old pages again.
        try
        {
            await SendAsync("Target.createTarget", new JsonObject { ["url"] = "about:blank" }, timeout.Token, root: true);
            var targets = (await SendAsync("Target.getTargets", null, timeout.Token, root: true))["targetInfos"]!.AsArray();
            var pages = targets.Where(t => t!["type"]!.ToString() == "page").ToList();
            foreach (var page in pages.Where(t => t!["url"]!.ToString() != "about:blank"))
                await SendAsync("Target.closeTarget", new JsonObject { ["targetId"] = page!["targetId"]!.ToString() }, timeout.Token, root: true);
        }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException) { }
        await Quietly(SendAsync("Browser.close", null, timeout.Token, root: true));
        // Wait for it to be gone, so its files are saved before anything starts it again.
        try { await Task.Delay(TimeSpan.FromSeconds(5), _closed.Token); }
        catch (OperationCanceledException) { }
        Close();
    }

    /// <summary>Reads what the browser says, on a thread of its own (these pipes only block).</summary>
    public void Listen() => new Thread(Receive) { IsBackground = true, Name = "aurora-browser" }.Start();

    /// <summary>A tab for one task, with all the checks on.</summary>
    public async Task BeginAsync(CancellationToken ct)
    {
        KeepOpen = false;
        Busy = true;
        _hosts.Clear();
        var created = await SendAsync("Target.createTarget", new JsonObject { ["url"] = "about:blank" }, ct, root: true);
        _target = created["targetId"]!.ToString();
        var attached = await SendAsync("Target.attachToTarget", new JsonObject { ["targetId"] = _target, ["flatten"] = true }, ct, root: true);
        _session = attached["sessionId"]!.ToString();
        await SendAsync("Page.enable", null, ct);
        // Every request is checked: no local network, and no form leaves without the user's yes.
        await SendAsync("Fetch.enable", new JsonObject { ["patterns"] = new JsonArray(new JsonObject { ["urlPattern"] = "*" }) }, ct);
        await SendAsync("Browser.setDownloadBehavior", new JsonObject { ["behavior"] = "deny" }, ct, root: true);
        // Popups would be windows nobody checks: links and forms stay in this one.
        await SendAsync("Page.addScriptToEvaluateOnNewDocument", new JsonObject
        {
            ["source"] = "window.open = u => { if (u) location.href = u; return null; };",
        }, ct);
        await SendAsync("Target.setDiscoverTargets", new JsonObject { ["discover"] = true }, ct, root: true);
    }

    private async Task<JsonObject> SendAsync(string method, JsonObject? args, CancellationToken ct, bool root = false)
    {
        var id = Interlocked.Increment(ref _nextId);
        var waiter = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = waiter;
        var message = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = args ?? new JsonObject() };
        if (!root) message["sessionId"] = _session;
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString() + "\0");
        await _send.WaitAsync(ct);
        try
        {
            input.Write(bytes);
            input.Flush();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { throw new InvalidOperationException("La finestra del browser è stata chiusa"); }
        finally { _send.Release(); }
        try
        {
            var reply = await waiter.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
            if (reply["error"] is JsonObject error) throw new InvalidOperationException(error["message"]?.ToString() ?? "errore del browser");
            return reply["result"] as JsonObject ?? new JsonObject();
        }
        catch (TimeoutException) { throw new InvalidOperationException("Il browser non risponde"); }
        finally { _pending.TryRemove(id, out _); }
    }

    private void Receive()
    {
        var buffer = new byte[64 * 1024];
        var message = new MemoryStream();
        try
        {
            int read;
            while ((read = output.Read(buffer, 0, buffer.Length)) > 0)
            {
                // Each message ends with a zero byte.
                var from = 0;
                for (var end = Array.IndexOf(buffer, (byte)0, from, read - from); end >= 0; end = Array.IndexOf(buffer, (byte)0, from, read - from))
                {
                    message.Write(buffer, from, end - from);
                    try { Handle(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)); }
                    catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException) { }
                    message.SetLength(0);
                    from = end + 1;
                }
                message.Write(buffer, from, read - from);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or System.Text.Json.JsonException) { }
        Close();
    }

    private void Handle(string text)
    {
        if (JsonNode.Parse(text) is not JsonObject json) return;
        if (json["id"] is { } id) { if (_pending.TryGetValue((int)id, out var w)) w.TrySetResult(json); return; }
        if (json["params"] is not JsonObject p) return;
        if (json["method"]?.ToString() == "Fetch.requestPaused") _ = Task.Run(() => CheckRequestAsync(p));
        else if (json["method"]?.ToString() == "Target.targetCreated" && p["targetInfo"] is JsonObject t
                 && t["type"]?.ToString() == "page" && t["openerId"]?.ToString() == _target)
            _ = Task.Run(() => Quietly(SendAsync("Target.closeTarget", new JsonObject { ["targetId"] = t["targetId"]!.ToString() }, _closed.Token, root: true)));
    }

    /// <summary>The browser is gone (or never came): whatever waits for it stops, and the pipes are closed.</summary>
    public void Close()
    {
        _closed.Cancel();
        foreach (var w in _pending.Values) w.TrySetException(new InvalidOperationException("La finestra del browser è stata chiusa"));
        try { input.Dispose(); output.Dispose(); }
        catch (IOException) { }
    }

    private async Task CheckRequestAsync(JsonObject p)
    {
        var id = p["requestId"]!.ToString();
        var request = p["request"] as JsonObject;
        var allowed = false;
        try
        {
            if (Uri.TryCreate(request?["url"]?.ToString(), UriKind.Absolute, out var url))
            {
                if (url.Scheme is "data" or "blob" or "about") allowed = true;
                else if (url.Scheme is "http" or "https")
                {
                    if (!_hosts.TryGetValue(url.Authority, out allowed)) _hosts[url.Authority] = allowed = await isAllowed(url, _closed.Token);
                }
                var method = request?["method"]?.ToString();
                if (allowed && p["resourceType"]?.ToString() == "Document" && method is not ("GET" or "HEAD")
                    && Environment.TickCount64 > Volatile.Read(ref _postUntil))
                    allowed = false;
            }
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or OperationCanceledException or ArgumentException) { allowed = false; }
        await Quietly(allowed
            ? SendAsync("Fetch.continueRequest", new JsonObject { ["requestId"] = id }, _closed.Token)
            : SendAsync("Fetch.failRequest", new JsonObject { ["requestId"] = id, ["errorReason"] = "BlockedByClient" }, _closed.Token));
    }

    private static async Task Quietly(Task task)
    {
        try { await task; }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException or IOException) { }
    }

    public async Task OpenAsync(Uri url, CancellationToken ct)
    {
        var result = await SendAsync("Page.navigate", new JsonObject { ["url"] = url.AbsoluteUri }, ct);
        if (result["errorText"]?.ToString() is { Length: > 0 } error)
            throw new InvalidOperationException(error.Contains("BLOCKED") ? "indirizzo non permesso" : error);
        await SettleAsync(ct);
    }

    /// <summary>Waits for the page to finish loading (at most about 10 s: some never do).</summary>
    private async Task SettleAsync(CancellationToken ct)
    {
        await Task.Delay(400, ct);
        for (var i = 0; i < 48; i++)
        {
            try { if ((await EvaluateAsync("document.readyState", ct))?.ToString() == "complete") break; }
            catch (InvalidOperationException) when (Alive) { } // navigating
            await Task.Delay(200, ct);
        }
        await Task.Delay(300, ct);
    }

    private async Task<JsonNode?> EvaluateAsync(string expression, CancellationToken ct)
    {
        var r = await SendAsync("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["returnByValue"] = true }, ct);
        if (r["exceptionDetails"] is not null) throw new InvalidOperationException("la pagina non lo permette");
        return r["result"]?["value"];
    }

    public async Task<PageSnapshot> SnapshotAsync(CancellationToken ct)
    {
        JsonNode? value = null;
        for (var attempt = 0; ; attempt++)
        {
            try { value = await EvaluateAsync(PageScripts.Snapshot, ct); break; }
            catch (InvalidOperationException) when (attempt < 5 && Alive) { await Task.Delay(400, ct); }
        }
        var o = JsonNode.Parse(value!.ToString())!.AsObject();
        static string S(JsonNode? n) => n?.ToString() ?? "";
        var elements = o["elements"]!.AsArray().Select(n => new PageElement((int)n!["id"]!, S(n["kind"]), S(n["name"]), S(n["value"]), S(n["type"]), S(n["href"]),
            (bool?)n["submit"] ?? false, (bool?)n["search"] ?? false, S(n["autocomplete"]),
            (n["options"] as JsonArray)?.Select(S).ToList())).ToList();
        return new PageSnapshot(S(o["url"]), S(o["title"]), S(o["text"]), elements);
    }

    private async Task ActAsync(string script, int id, string? text, CancellationToken ct)
    {
        var call = $"({script})({id}, {System.Text.Json.JsonSerializer.Serialize(text ?? "")})";
        if ((await EvaluateAsync(call, ct))?.ToString() != "ok") throw new InvalidOperationException("l'elemento non c'è più");
    }

    public async Task ClickAsync(int id, CancellationToken ct) { await ActAsync(PageScripts.Click, id, null, ct); await SettleAsync(ct); }
    public async Task TypeAsync(int id, string text, CancellationToken ct) { await ActAsync(PageScripts.Type, id, text, ct); await Task.Delay(200, ct); }
    public async Task ChooseAsync(int id, string option, CancellationToken ct) { await ActAsync(PageScripts.Choose, id, option, ct); await SettleAsync(ct); }

    public async Task EnterAsync(int id, CancellationToken ct)
    {
        await ActAsync(PageScripts.Focus, id, null, ct);
        foreach (var type in new[] { "keyDown", "keyUp" })
        {
            var key = new JsonObject { ["type"] = type, ["key"] = "Enter", ["code"] = "Enter", ["windowsVirtualKeyCode"] = 13 };
            if (type == "keyDown") key["text"] = "\r";
            await SendAsync("Input.dispatchKeyEvent", key, ct);
        }
        await SettleAsync(ct);
    }

    public async Task BackAsync(CancellationToken ct)
    {
        await EvaluateAsync("history.back()", ct);
        await SettleAsync(ct);
    }

    public async Task<byte[]?> ScreenshotAsync(int highlight, CancellationToken ct)
    {
        try
        {
            if (highlight >= 0) await ActAsync(PageScripts.Highlight, highlight, null, ct);
            var r = await SendAsync("Page.captureScreenshot", new JsonObject { ["format"] = "jpeg", ["quality"] = 45 }, ct);
            if (highlight >= 0) await ActAsync(PageScripts.Unhighlight, highlight, null, ct);
            var bytes = Convert.FromBase64String(r["data"]!.ToString());
            return bytes.Length <= 600_000 ? bytes : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    public async ValueTask DisposeAsync()
    {
        Busy = false;
        if (!Alive) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        if (KeepOpen)
        {
            // The window is the user's from here on: no checks on what they send, download or open in it.
            _target = "";
            await Quietly(SendAsync("Fetch.disable", null, timeout.Token));
            await Quietly(SendAsync("Browser.setDownloadBehavior", new JsonObject { ["behavior"] = "default" }, timeout.Token, root: true));
            await Quietly(SendAsync("Target.detachFromTarget", new JsonObject { ["sessionId"] = _session }, timeout.Token, root: true));
            LeftOpen?.Invoke();
        }
        else if (Reused) await Quietly(SendAsync("Target.closeTarget", new JsonObject { ["targetId"] = _target }, timeout.Token, root: true));
        else
        {
            await Quietly(SendAsync("Browser.close", null, timeout.Token, root: true));
            Close();
        }
    }
}
