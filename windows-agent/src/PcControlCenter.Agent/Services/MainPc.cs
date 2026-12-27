using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Agent.Services;

/// <summary>The main PC as the server knows it (mainpc.json); its token is kept apart, encrypted.</summary>
public sealed record MainPcSettings(string Host, int Port, string Fingerprint, string Name, string? Mac = null);

/// <summary>
/// "Testa e mani": on the always-on server, the main PC is a second agent the server is paired with, like a phone would
/// be. Aurora stays on the server; what only the PC can do (audio, Sonar, Spotify, apps, windows, files, local models…)
/// is passed to it. When the PC is off those actions say so, and it can be woken with a Wake-on-LAN packet.
/// </summary>
public sealed class MainPc : IDisposable
{
    public const string OffMessage = "Il PC principale è spento o non raggiungibile: questa cosa si può fare solo con il PC acceso.";

    /// <summary>Modules that stay on the server, so they work with the PC off.</summary>
    private static readonly HashSet<string> ServerModules = new(StringComparer.Ordinal)
    {
        CorePlugin.Id, "com.pcc.web", "com.pcc.browser", "com.pcc.google", "com.pcc.reminders", "com.pcc.projects",
        "com.pcc.fridge", "com.pcc.smarthome", "com.pcc.planning",
    };

    /// <summary>Actions of a server module that open something in front of the user, so they belong to the PC.</summary>
    private static readonly HashSet<string> PcActionTypes = new(StringComparer.Ordinal) { "web.open", "web.search_browser" };

    private readonly string _dir;
    private readonly HttpMessageHandler? _testHandler;
    private readonly object _lock = new();
    private DateTime _loadedStamp = DateTime.MinValue;
    private MainPcSettings? _settings;
    private string? _token;
    private HttpClient? _http;
    private (bool Online, DateTime At) _probe;

    public MainPc(string dataDirectory, HttpMessageHandler? handler = null)
    {
        _dir = dataDirectory;
        _testHandler = handler;
        Catalog = LoadCatalog();
    }

    private string SettingsPath => Path.Combine(_dir, "mainpc.json");
    private string TokenPath => Path.Combine(_dir, "mainpc.bin");
    private string CatalogPath => Path.Combine(_dir, "mainpc-actions.json");

    /// <summary>Asks the user (on the phone) before an action the PC wants confirmed; wired to Aurora's confirmations.</summary>
    public Func<string, CancellationToken, Task<bool>>? Confirm { get; set; }

    /// <summary>The PC's actions, remembered so Aurora knows them also while the PC is off.</summary>
    public IReadOnlyList<ActionTypeDescriptor> Catalog { get; private set; }

    public static bool IsPcAction(ActionTypeDescriptor d) => PcActionTypes.Contains(d.Type) || !ServerModules.Contains(d.PluginId);

    /// <summary>The paired PC, or null. Re-read when the link command (another process) rewrites it.</summary>
    public MainPcSettings? Settings
    {
        get
        {
            lock (_lock)
            {
                var stamp = File.Exists(SettingsPath) ? File.GetLastWriteTimeUtc(SettingsPath) : DateTime.MinValue;
                if (stamp == _loadedStamp) return _settings;
                _loadedStamp = stamp;
                _http?.Dispose();
                _http = null;
                _probe = default;
                _settings = null;
                _token = null;
                if (stamp == DateTime.MinValue) return null;
                try
                {
                    _settings = JsonSerializer.Deserialize<MainPcSettings>(File.ReadAllText(SettingsPath), JsonOptions.Default);
                    _token = Encoding.UTF8.GetString(SecretProtector.ReadProtected(TokenPath));
                }
                catch (Exception e) when (e is IOException or JsonException or CryptographicException) { _settings = null; }
                return _settings;
            }
        }
    }

    public void Save(MainPcSettings settings, string? token = null)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(_dir);
            if (token is not null) SecretProtector.WriteProtected(TokenPath, Encoding.UTF8.GetBytes(token));
            var before = _loadedStamp;
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions.Indented));
            // Two writes within the file system's time resolution must still be noticed.
            if (File.GetLastWriteTimeUtc(SettingsPath) == before) File.SetLastWriteTimeUtc(SettingsPath, before.AddMilliseconds(10));
            _loadedStamp = DateTime.MaxValue;
        }
    }

    /// <summary>
    /// Pairs the server with the PC using the code the PC shows. The PC's certificate is pinned: the given fingerprint,
    /// or the one seen at this first connection.
    /// </summary>
    public async Task<MainPcSettings> LinkAsync(string host, int port, string code, string? fingerprint, CancellationToken ct)
    {
        string? seen = null;
        using var http = CreateClient(() => fingerprint, f => seen = f);
        using var response = await http.PostAsJsonAsync($"https://{host}:{port}/api/v1/pair", new { code, deviceName = "Aurora server" }, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(response.StatusCode == HttpStatusCode.Unauthorized
                ? "Codice sbagliato o scaduto: prendine uno nuovo dall'icona sul PC"
                : response.StatusCode == HttpStatusCode.Forbidden
                    ? "Il PC rifiuta la richiesta: con l'indirizzo Tailscale attiva sul PC 'Access from outside home' (icona vicino all'orologio)"
                    : $"Il PC ha risposto {(int)response.StatusCode}");
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>(ct))!;
        var token = body["token"]!.GetValue<string>();
        var name = body["agent"]?["name"]?.GetValue<string>() ?? host;
        var settings = new MainPcSettings(host, port, (fingerprint ?? seen ?? "").ToUpperInvariant(), name, MacOf(host));
        Save(settings, token);
        await LearnMacAsync(ct);
        return Settings ?? settings;
    }

    private HttpClient CreateClient(Func<string?> expected, Action<string>? saw = null)
    {
        var handler = _testHandler ?? new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(2),
            SslOptions = { RemoteCertificateValidationCallback = Pin(expected, saw) },
        };
        return new HttpClient(handler, disposeHandler: _testHandler is null) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    /// <summary>Accepts only the pinned certificate (the PC's is self-signed); with none yet, remembers what it sees.</summary>
    private static RemoteCertificateValidationCallback Pin(Func<string?> expected, Action<string>? saw) => (_, cert, _, _) =>
    {
        if (cert is null) return false;
        var actual = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));
        saw?.Invoke(actual);
        var pinned = expected();
        return string.IsNullOrEmpty(pinned) || pinned.Equals(actual, StringComparison.OrdinalIgnoreCase);
    };

    private (HttpClient Http, MainPcSettings Pc, string Token)? Connection()
    {
        var pc = Settings;
        if (pc is null) return null;
        lock (_lock)
        {
            if (_token is null)
            {
                // Just saved by this process: read it back.
                try { _token = Encoding.UTF8.GetString(SecretProtector.ReadProtected(TokenPath)); }
                catch (Exception e) when (e is IOException or CryptographicException) { return null; }
            }
            _http ??= CreateClient(() => Settings?.Fingerprint);
            return (_http, pc, _token);
        }
    }

    /// <summary>A request to the PC's API, with the server's token. Throws when the PC cannot be reached.</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string pathAndQuery, HttpContent? content, CancellationToken ct,
        Action<HttpRequestMessage>? prepare = null)
    {
        var c = Connection() ?? throw new HttpRequestException("No main PC linked");
        var request = new HttpRequestMessage(method, $"https://{c.Pc.Host}:{c.Pc.Port}{pathAndQuery}") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.Token);
        prepare?.Invoke(request);
        return await c.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    public async Task<WebSocket> ConnectSocketAsync(string pathAndQuery, CancellationToken ct)
    {
        var c = Connection() ?? throw new WebSocketException("No main PC linked");
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + c.Token);
        socket.Options.RemoteCertificateValidationCallback = Pin(() => c.Pc.Fingerprint, null);
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await socket.ConnectAsync(new Uri($"wss://{c.Pc.Host}:{c.Pc.Port}{pathAndQuery}"), limit.Token);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public async Task<bool> IsOnlineAsync(CancellationToken ct)
    {
        if (Settings is null) return false;
        if (DateTime.UtcNow - _probe.At < TimeSpan.FromSeconds(5)) return _probe.Online;
        var online = false;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(2.5));
            using var response = await SendAsync(HttpMethod.Get, "/api/v1/info", null, limit.Token);
            online = response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { }
        _probe = (online, DateTime.UtcNow);
        return online;
    }

    /// <summary>Copies the PC's AI keys, sign-ins and settings here; needs the copy code shown by the PC's tray.</summary>
    public async Task<IReadOnlyList<string>> ImportAsync(string code, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/v1/transfer", JsonContent.Create(new { code }, options: JsonOptions.Default), ct);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Codice di copia sbagliato o scaduto (o accesso Tailscale spento sul PC): prendine uno nuovo dall'icona sul PC");
        if (response.StatusCode == HttpStatusCode.NotFound) throw new InvalidOperationException("L'agent sul PC è vecchio: aggiornalo");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Il PC ha risposto {(int)response.StatusCode}");
        var bundle = await response.Content.ReadFromJsonAsync<TransferBundle>(JsonOptions.Default, ct) ?? throw new InvalidOperationException("Risposta del PC non valida");
        var written = TransferData.Write(_dir, bundle);
        // Arrived: the PC can now let go of what only one machine may hold.
        using var done = await SendAsync(HttpMethod.Post, "/api/v1/transfer/complete", null, ct);
        return written;
    }

    // ---- Actions ---------------------------------------------------------------------------

    /// <summary>Reads the PC's action types; false when the PC cannot be reached.</summary>
    public async Task<bool> RefreshCatalogAsync(CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await SendAsync(HttpMethod.Get, "/api/v1/actions/types", null, limit.Token);
            if (!response.IsSuccessStatusCode) return false;
            var json = await response.Content.ReadAsStringAsync(limit.Token);
            var all = JsonSerializer.Deserialize<List<ActionTypeDescriptor>>(json, JsonOptions.Default);
            if (all is null) return false;
            Catalog = all.Where(IsPcAction).ToList();
            await File.WriteAllTextAsync(CatalogPath, JsonSerializer.Serialize(Catalog, JsonOptions.Default), ct);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private IReadOnlyList<ActionTypeDescriptor> LoadCatalog()
    {
        try
        {
            return File.Exists(CatalogPath)
                ? JsonSerializer.Deserialize<List<ActionTypeDescriptor>>(File.ReadAllText(CatalogPath), JsonOptions.Default) ?? new()
                : new();
        }
        catch (Exception e) when (e is IOException or JsonException) { return Array.Empty<ActionTypeDescriptor>(); }
    }

    /// <summary>Handlers that run the PC's actions on the PC.</summary>
    public IReadOnlyList<IActionHandler> Handlers() => Catalog.Select(d => (IActionHandler)new DelegateActionHandler(
        // Slow PC work (a local model reading a document) must not be cut by the server's usual limit.
        d with { Timeout = TimeSpan.FromMinutes(15) },
        (context, ct) => ExecuteAsync(context.Action, context.Source, context.Confirmed, ct))).ToList();

    public async Task<ActionResult> ExecuteAsync(ActionDefinition action, ActionSource source, bool confirmed, CancellationToken ct)
    {
        if (!await IsOnlineAsync(ct)) return ActionResult.Fail(OffMessage);
        try
        {
            var result = await PostAsync(null);
            if (result.Status != ActionStatus.ConfirmationRequired || result.ConfirmationToken is null) return result;
            // The server's own confirmation already covers it; otherwise the user is asked on the phone.
            if (!confirmed && (Confirm is null || !await Confirm(result.Message, ct)))
                return ActionResult.Denied("Non confermato");
            return await PostAsync(result.ConfirmationToken);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            _probe = default;
            return ActionResult.Fail(OffMessage);
        }

        async Task<ActionResult> PostAsync(string? confirmationToken)
        {
            var body = JsonContent.Create(new { action, source, confirmationToken }, options: JsonOptions.Default);
            using var response = await SendAsync(HttpMethod.Post, "/api/v1/actions/execute", body, ct);
            if (!response.IsSuccessStatusCode) return ActionResult.Fail($"Il PC ha risposto {(int)response.StatusCode}");
            return await response.Content.ReadFromJsonAsync<ActionResult>(JsonOptions.Default, ct)
                ?? ActionResult.Fail("Risposta del PC non valida");
        }
    }

    // ---- Wake-on-LAN -----------------------------------------------------------------------

    /// <summary>
    /// The address to wake: what the PC says of its wired card (works also when linked by its Tailscale address), else
    /// what the home network's ARP table shows.
    /// </summary>
    public async Task LearnMacAsync(CancellationToken ct)
    {
        if (Settings is not { } pc) return;
        string? mac = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await SendAsync(HttpMethod.Get, "/api/v1/network/wake", null, limit.Token);
            if (response.IsSuccessStatusCode)
                mac = (await response.Content.ReadFromJsonAsync<JsonObject>(limit.Token))?["macs"]?.AsArray().FirstOrDefault()?.GetValue<string>();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException && !ct.IsCancellationRequested) { }
        mac ??= MacOf(pc.Host);
        if (mac is not null && mac != pc.Mac) Save(pc with { Mac = mac });
    }

    /// <summary>
    /// Where the magic packet goes: everyone on each home network the server is on. The PC's own address does not help,
    /// it may be a Tailscale one, and Wake-on-LAN does not travel through Tailscale.
    /// </summary>
    public static IReadOnlyList<IPAddress> Broadcasts(IEnumerable<(IPAddress Address, IPAddress Mask)> cards) => cards
        .Where(c => c.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(c.Address) && DiscoveryResponder.IsPrivate(c.Address))
        .Select(c =>
        {
            var address = c.Address.GetAddressBytes();
            var mask = c.Mask.GetAddressBytes();
            return new IPAddress(address.Select((b, i) => (byte)(b | ~mask[i])).ToArray());
        })
        .Prepend(IPAddress.Broadcast).Distinct().ToList();

    private static IEnumerable<(IPAddress, IPAddress)> HomeCards() => System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                    && !new[] { "docker", "br-", "veth", "tailscale" }.Any(p => n.Name.StartsWith(p, StringComparison.Ordinal)))
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
        .Select(a => (a.Address, a.IPv4Mask));

    /// <summary>The PC's network card address from the server's ARP table (same home network), or null.</summary>
    public static string? MacOf(string host, string arpFile = "/proc/net/arp")
    {
        try
        {
            if (!File.Exists(arpFile)) return null;
            var ip = IPAddress.TryParse(host, out var parsed)
                ? parsed.ToString()
                : Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();
            foreach (var line in File.ReadLines(arpFile).Skip(1))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 3 && parts[0] == ip && parts[3] != "00:00:00:00:00:00") return parts[3].ToUpperInvariant();
            }
        }
        catch (Exception e) when (e is IOException or SocketException or UnauthorizedAccessException) { }
        return null;
    }

    public static byte[] MagicPacket(string mac)
    {
        var address = mac.Split(':', '-').Select(p => Convert.ToByte(p, 16)).ToArray();
        if (address.Length != 6) throw new FormatException("Indirizzo MAC non valido");
        return Enumerable.Repeat((byte)0xFF, 6).Concat(Enumerable.Repeat(address, 16).SelectMany(a => a)).ToArray();
    }

    public async Task<ActionResult> WakeAsync(CancellationToken ct)
    {
        var pc = Settings;
        if (pc is null) return ActionResult.Fail("Nessun PC principale collegato al server");
        if (await IsOnlineAsync(ct)) return ActionResult.Ok("Il PC è già acceso");
        if (pc.Mac is null) return ActionResult.Fail("Non conosco ancora l'indirizzo della scheda di rete del PC: accendilo una volta con il server attivo");
        using var udp = new UdpClient { EnableBroadcast = true };
        var packet = MagicPacket(pc.Mac);
        var targets = Broadcasts(HomeCards());
        foreach (var target in targets)
        {
            try { await udp.SendAsync(packet, new IPEndPoint(target, 9), ct); }
            catch (SocketException) { }
        }
        return ActionResult.Ok("Ho mandato il segnale di accensione: il PC dovrebbe essere pronto tra un minuto circa");
    }

    public void Dispose()
    {
        lock (_lock) { _http?.Dispose(); _http = null; }
    }
}

/// <summary>Keeps what the server knows about the PC fresh: its actions, its network card address.</summary>
public sealed class MainPcMonitor(MainPc pc, ActionEngine engine, ILogger<MainPcMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var wasOnline = false;
        var refreshedAt = DateTime.MinValue;
        engine.SetRemote(pc.Handlers());
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var online = await pc.IsOnlineAsync(stoppingToken);
                    // The catalog also changes while the PC stays on (a module switched on or off).
                    if (online && (!wasOnline || DateTime.UtcNow - refreshedAt > TimeSpan.FromMinutes(5))
                        && await pc.RefreshCatalogAsync(stoppingToken))
                    {
                        refreshedAt = DateTime.UtcNow;
                        engine.SetRemote(pc.Handlers());
                        await pc.LearnMacAsync(stoppingToken);
                    }
                    if (pc.Settings is null) engine.SetRemote(Array.Empty<IActionHandler>());
                    if (online != wasOnline) log.LogInformation("Main PC {State}", online ? "is on" : "is off");
                    wasOnline = online;
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("Main PC check failed: {Message}", e.Message); }
                await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
    }
}

/// <summary>"Open this" on the server means: open it on the main PC, where the user is.</summary>
public sealed class ServerShellOpener(MainPc pc, ILogger? log = null) : IShellOpener
{
    public void Open(string target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new PlatformNotSupportedException("Sul server si possono aprire solo indirizzi web, sul PC principale");
        _ = Task.Run(async () =>
        {
            var action = new ActionDefinition { Type = "web.open", Parameters = new JsonObject { ["url"] = uri.AbsoluteUri } };
            var result = await pc.ExecuteAsync(action, ActionSource.User, confirmed: true, CancellationToken.None);
            if (result.IsSuccess) return;
            log?.LogInformation("Not opened on the main PC: {Message}", result.Message);
            // Sign-in pages are then opened by hand: shown on the console only, never in the audit log.
            Console.WriteLine($"APRI QUESTO INDIRIZZO: {uri.AbsoluteUri}");
        });
    }
}
