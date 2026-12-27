using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Versioning;

namespace PcControlCenter.Agent.Services;

/// <summary>What the updater knows right now; served to the app by <c>GET /api/v1/update</c>.</summary>
public sealed record UpdateStatus(
    string CurrentVersion,
    string? LatestVersion,
    string? ReleaseUrl,
    string? ReleaseNotes,
    bool AgentUpdateReady,
    string? ApkVersion,
    long? ApkSize,
    DateTimeOffset? LastCheck,
    string? LastError,
    bool Checking);

/// <summary>
/// Automatic updates from the GitHub releases of the project. The repository is public, so the agent reads them
/// anonymously and never sends a GitHub credential.
/// It downloads the agent installer and the Android APK into <c>updates\</c>; the APK is then served to the paired app
/// over the existing connection, so the phone needs no GitHub access. Installing the agent update shows the Windows
/// administrator prompt (UAC); the installer closes the running agent and starts the new one.
/// </summary>
public sealed class UpdateService(AgentOptions options, ILogger<UpdateService> log) : BackgroundService
{
    private const string AgentAssetPrefix = "PcControlCenter-Agent-Setup-";
    private const string ApkAssetPrefix = "PcControlCenter-";
    private readonly string _dir = Path.Combine(options.DataDirectory, "updates");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile UpdateStatus _status = new(CurrentVersionText, null, null, null, false, null, null, null, null, false);

    public static string CurrentVersionText =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    public UpdateStatus Status => _status;
    public string? AgentInstallerPath { get; private set; }
    public string? ApkPath { get; private set; }

    /// <summary>Raised (on a background thread) when a newer agent installer has been downloaded.</summary>
    public event Action<string>? AgentUpdateReady;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DeleteOldToken();
        if (!options.AutoUpdate) return;
        LoadCached();
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); // let the agent start without competing for the network
            while (!stoppingToken.IsCancellationRequested)
            {
                await CheckAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromHours(Math.Max(1, options.UpdateCheckHours)), stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Checks the latest release and downloads what is newer. Concurrent calls wait for the running one.</summary>
    public async Task<UpdateStatus> CheckAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _status = _status with { Checking = true };
            Directory.CreateDirectory(_dir);
            using var http = CreateClient();
            using var res = await http.GetAsync($"https://api.github.com/repos/{options.UpdateRepository}/releases/latest", ct);
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException($"GitHub ha risposto {(int)res.StatusCode}");
            var release = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!;
            var tag = release["tag_name"]?.GetValue<string>() ?? "";
            if (!SemanticVersion.TryParse(tag, out var latest)) throw new InvalidOperationException($"Tag non valido: {tag}");
            var current = SemanticVersion.Parse(CurrentVersionText);
            var assets = release["assets"]?.AsArray().OfType<JsonObject>().ToList() ?? new();
            var v = latest!.ToString();

            // Agent installer: only when newer than this agent.
            var agentReady = false;
            AgentInstallerPath = null;
            if (OperatingSystem.IsWindows() && latest > current && Find(assets, AgentAssetPrefix, ".exe") is { } exe)
            {
                AgentInstallerPath = await DownloadAsync(http, exe, ct);
                agentReady = true;
            }
            // APK: always keep the latest one, the app decides whether it is newer than what it runs.
            long? apkSize = null;
            if (assets.FirstOrDefault(a => Name(a) is { } n && n.StartsWith(ApkAssetPrefix, StringComparison.Ordinal) && n.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)) is { } apk)
            {
                ApkPath = await DownloadAsync(http, apk, ct);
                apkSize = new FileInfo(ApkPath).Length;
            }
            CleanUp(keep: new[] { AgentInstallerPath, ApkPath });

            var wasReady = _status.AgentUpdateReady && _status.LatestVersion == v;
            _status = new UpdateStatus(CurrentVersionText, v, release["html_url"]?.GetValue<string>(), Trim(release["body"]?.GetValue<string>()),
                agentReady, ApkPath is null ? null : v, apkSize, DateTimeOffset.Now, null, false);
            log.LogInformation("Update check: current {Current}, latest {Latest}", current, v);
            if (agentReady && !wasReady) AgentUpdateReady?.Invoke(v);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (ct.IsCancellationRequested) throw;
            log.LogWarning("Update check failed: {Error}", ex.Message);
            _status = _status with { LastCheck = DateTimeOffset.Now, LastError = ex.Message, Checking = false };
        }
        finally
        {
            if (_status.Checking) _status = _status with { Checking = false };
            _gate.Release();
        }
        return _status;
    }

    /// <summary>Starts the downloaded agent installer silently. Windows shows the administrator prompt on the PC.</summary>
    public string InstallAgentUpdate()
    {
        if (!_status.AgentUpdateReady || AgentInstallerPath is null || !File.Exists(AgentInstallerPath))
            throw new InvalidOperationException("Nessun aggiornamento dell'agent scaricato.");
        var installer = AgentInstallerPath;
        log.LogWarning("Starting agent update {Path}", installer);
        // ShellExecute waits for the administrator prompt: never block the caller (tray thread or HTTP request) on it.
        _ = Task.Run(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = installer,
                    Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
                    UseShellExecute = true, // the installer requires administrator rights: Windows asks with UAC
                });
            }
            catch (System.ComponentModel.Win32Exception ex) { log.LogWarning("Agent update not started: {Error}", ex.Message); } // UAC refused
        });
        return _status.LatestVersion!;
    }

    /// <summary>Versions up to 4.3.2 could save a GitHub token for the then private repository: drop the leftover.</summary>
    private void DeleteOldToken()
    {
        try { File.Delete(Path.Combine(options.DataDirectory, "github-token.bin")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogWarning("Old GitHub token not deleted: {Error}", ex.Message); }
    }

    // ---- Downloads -------------------------------------------------------------------------

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PcControlCenter-Agent", CurrentVersionText));
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    private static string? Name(JsonObject asset) => asset["name"]?.GetValue<string>();

    private static JsonObject? Find(List<JsonObject> assets, string prefix, string extension) =>
        assets.FirstOrDefault(a => Name(a) is { } n && n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>Downloads a release asset (skipped when already complete) and verifies its size and SHA-256 when GitHub reports it.</summary>
    private async Task<string> DownloadAsync(HttpClient http, JsonObject asset, CancellationToken ct)
    {
        var name = Path.GetFileName(Name(asset)!);
        var size = asset["size"]?.GetValue<long>() ?? -1;
        var digest = asset["digest"]?.GetValue<string>() is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? d[7..] : null;
        var path = Path.Combine(_dir, name);
        if (File.Exists(path) && (size < 0 || new FileInfo(path).Length == size) && (digest is null || Sha256(path).Equals(digest, StringComparison.OrdinalIgnoreCase)))
            return path;

        var part = path + ".part";
        using (var req = new HttpRequestMessage(HttpMethod.Get, asset["url"]!.GetValue<string>()))
        {
            req.Headers.Accept.Clear();
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            res.EnsureSuccessStatusCode();
            await using var file = File.Create(part);
            await using var body = await res.Content.ReadAsStreamAsync(ct);
            await CopyAsync(body, file, StallLimit, ct);
        }
        if (size >= 0 && new FileInfo(part).Length != size) { File.Delete(part); throw new IOException($"Download incompleto di {name}"); }
        if (digest is not null && !Sha256(part).Equals(digest, StringComparison.OrdinalIgnoreCase)) { File.Delete(part); throw new IOException($"Checksum errato per {name}"); }
        File.Move(part, path, overwrite: true);
        log.LogInformation("Downloaded update {Name} ({Size} bytes)", name, size);
        return path;
    }

    /// <summary>A download that stops sending must fail: the client's timeout covers only the headers.</summary>
    private static readonly TimeSpan StallLimit = TimeSpan.FromMinutes(1);

    public static async Task CopyAsync(Stream from, Stream to, TimeSpan stallLimit, CancellationToken ct)
    {
        var buffer = new byte[81920];
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            while (true)
            {
                idle.CancelAfter(stallLimit);
                var read = await from.ReadAsync(buffer, idle.Token);
                if (read == 0) return;
                await to.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException("Download fermo: la connessione non manda più dati, riprova");
        }
    }

    /// <summary>For the app: starts a check and answers after <paramref name="wait"/> at most, while a download goes on.</summary>
    public async Task<UpdateStatus> CheckWithinAsync(TimeSpan wait, CancellationToken stopping)
    {
        var check = CheckAsync(stopping);
        return await Task.WhenAny(check, Task.Delay(wait, stopping)) == check ? await check : _status with { Checking = true };
    }

    private static string Sha256(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    private void CleanUp(IEnumerable<string?> keep)
    {
        var set = keep.Where(k => k is not null).Select(k => Path.GetFullPath(k!)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(_dir))
            if (!set.Contains(Path.GetFullPath(f))) try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>After a restart, reuse what was already downloaded so the app can update before the first check.</summary>
    private void LoadCached()
    {
        if (!Directory.Exists(_dir)) return;
        var current = SemanticVersion.Parse(CurrentVersionText);
        string? apkVersion = null;
        foreach (var f in Directory.EnumerateFiles(_dir))
        {
            var n = Path.GetFileName(f);
            if (n.StartsWith(AgentAssetPrefix, StringComparison.Ordinal) && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && SemanticVersion.TryParse(n[AgentAssetPrefix.Length..^4], out var av) && av! > current)
                AgentInstallerPath = f;
            else if (n.StartsWith(ApkAssetPrefix, StringComparison.Ordinal) && n.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)
                     && SemanticVersion.TryParse(n[ApkAssetPrefix.Length..^4], out var pv))
                (ApkPath, apkVersion) = (f, pv!.ToString());
        }
        _status = _status with
        {
            AgentUpdateReady = AgentInstallerPath is not null,
            LatestVersion = apkVersion,
            ApkVersion = apkVersion,
            ApkSize = ApkPath is null ? null : new FileInfo(ApkPath).Length,
        };
    }

    private static string? Trim(string? notes) => notes is null ? null : notes.Length > 4000 ? notes[..4000] + "…" : notes;
}
