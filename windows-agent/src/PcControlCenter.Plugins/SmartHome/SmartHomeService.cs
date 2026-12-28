using System.Net;
using System.Text.Json.Nodes;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>What the app sends to add or edit a device. The local key goes to the vault, never to devices.json.</summary>
public sealed record SmartDeviceInput
{
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string? Provider { get; init; }
    public string? Kind { get; init; }
    public string? Host { get; init; }
    public string? Room { get; init; }
    public string? Mac { get; init; }
    public string? Model { get; init; }
    public string? TuyaId { get; init; }
    public string? TuyaVersion { get; init; }
    /// <summary>Tuya local key: write-only.</summary>
    public string? LocalKey { get; init; }
    public int? DevType { get; init; }
    public string? Protocol { get; init; }
    public Dictionary<string, string>? Dps { get; init; }
}

public sealed record TapoAccountInput(string? Email, string? Password);
public sealed record TuyaCloudInput(string? AccessId, string? AccessSecret, string? Region);

/// <summary>
/// The devices, their drivers and the secrets. Everything runs on demand: no polling, no open connections when
/// nobody is using the smart-home controls.
/// </summary>
public sealed class SmartHomeService
{
    private readonly SmartDeviceStore _store;
    private readonly ISecretVault _vault;
    private readonly Dictionary<string, ISmartDriver> _drivers;
    private readonly Func<HttpClient> _cloudHttp;
    private readonly Func<IReadOnlyCollection<string>, CancellationToken, Task<IReadOnlyDictionary<string, string>>> _macResolver;

    public SmartHomeService(SmartDeviceStore store, ISecretVault vault, IEnumerable<ISmartDriver>? drivers = null, Func<HttpClient>? cloudHttp = null,
        Func<IReadOnlyCollection<string>, CancellationToken, Task<IReadOnlyDictionary<string, string>>>? macResolver = null)
    {
        _macResolver = macResolver ?? LanScan.ResolveAsync;
        _store = store;
        _vault = vault;
        _drivers = (drivers ?? new ISmartDriver[] { new MagicHomeDriver(), new TapoDriver(vault), new BroadlinkDriver(), new TuyaDriver(vault), new MeRgbwDriver() })
            .ToDictionary(d => d.Provider);
        _cloudHttp = cloudHttp ?? (() => new HttpClient { Timeout = TimeSpan.FromSeconds(20) });
    }

    public static SmartHomeService CreateDefault(string dataDirectory, ISecretVault vault) =>
        new(new SmartDeviceStore(Path.Combine(dataDirectory, "smarthome", "devices.json")), vault);

    public IReadOnlyList<SmartDevice> Devices => _store.All;

    private ISmartDriver Driver(SmartDevice d) =>
        _drivers.TryGetValue(d.Provider, out var drv) ? drv : throw new SmartHomeException($"Marca non supportata: {d.Provider}");

    // ---- lookup by id, name, room or "all"

    private static readonly string[] AllWords = { "all", "*", "tutto", "tutti", "tutte", "tutte le luci", "luci", "lights", "all lights" };

    public IReadOnlyList<SmartDevice> Resolve(string query, string? kind = null)
    {
        var q = query.Trim();
        var all = _store.All.Where(d => kind is null || d.Kind == kind).ToList();
        var byId = all.Where(d => d.Id == q).ToList();
        if (byId.Count > 0) return byId;
        var byName = all.Where(d => d.Name.Equals(q, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count > 0) return byName;
        var byRoom = all.Where(d => d.Room is not null && (d.Room.Equals(q, StringComparison.OrdinalIgnoreCase)
            || ("luci " + d.Room).Equals(q, StringComparison.OrdinalIgnoreCase))).ToList();
        if (byRoom.Count > 0) return byRoom;
        if (AllWords.Contains(q, StringComparer.OrdinalIgnoreCase))
            return q.Contains("luc", StringComparison.OrdinalIgnoreCase) || q.Contains("light", StringComparison.OrdinalIgnoreCase)
                ? all.Where(d => d.Kind == DeviceKinds.Light).ToList()
                : all.Where(d => d.Kind != DeviceKinds.Remote).ToList();
        var partial = all.Where(d => d.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        if (partial.Count > 0) return partial;
        throw new SmartHomeException($"Nessun dispositivo '{query}'. Dispositivi: {string.Join(", ", all.Select(d => d.Name))}");
    }

    public SmartDevice ResolveOne(string query, string? kind = null)
    {
        var list = Resolve(query, kind);
        return list.Count == 1 ? list[0] : throw new SmartHomeException($"'{query}' corrisponde a più dispositivi: {string.Join(", ", list.Select(d => d.Name))}");
    }

    // ---- state and control

    /// <summary>
    /// Live state. Smart Life devices are tried on the LAN first (quick, works without internet) and otherwise read
    /// from the Smart Life account, which answers wherever the device is connected: a LAN failure no longer means
    /// "non risponde" when the app sees the device online.
    /// </summary>
    public async Task<DeviceState> StateAsync(SmartDevice d, CancellationToken ct)
    {
        if (!ViaCloud(d)) return await LanStateAsync(d, TimeSpan.FromSeconds(6), ct).ConfigureAwait(false);
        DeviceState? lan = null;
        if (!LanDown(d))
        {
            lan = await LanStateAsync(d, LanTry, ct).ConfigureAwait(false);
            if (lan.Online) { _lanDown.TryRemove(d.Id, out _); return lan; }
            _lanDown[d.Id] = DateTimeOffset.UtcNow + LanRetry;
        }
        try
        {
            var things = await CachedThingsAsync(ct).ConfigureAwait(false);
            var thing = things.FirstOrDefault(t => t.Id == d.TuyaId);
            if (thing is null) return DeviceState.Offline("Non è più nell'account Smart Life: tocca Aggiorna");
            var spec = await WithSmartLifeAsync(cloud => SpecAsync(cloud, thing.Id, ct), ct).ConfigureAwait(false);
            return SmartLifeLights.State(thing, spec);
        }
        catch (Exception ex) when (ex is SmartHomeException or HttpRequestException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return DeviceState.Offline(lan?.Error is { } local ? $"{local}; {ex.Message}" : ex.Message);
        }
    }

    private async Task<DeviceState> LanStateAsync(SmartDevice d, TimeSpan timeout, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(d.Host)) return DeviceState.Offline("Nessun indirizzo in rete locale");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { return await Driver(d).GetStateAsync(d, cts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return DeviceState.Offline("Il dispositivo non risponde"); }
        catch (Exception ex) when (ex is SmartHomeException or IOException or System.Net.Sockets.SocketException or HttpRequestException or System.Security.Cryptography.CryptographicException or FormatException)
        { return DeviceState.Offline(ex.Message); }
    }

    // ---- Smart Life devices: LAN as a shortcut, the account as the way that always works

    /// <summary>How long the LAN gets before the account is used, and how long a device that failed skips the LAN.</summary>
    private static readonly TimeSpan LanTry = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LanRetry = TimeSpan.FromMinutes(5);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _lanDown = new();
    private readonly SemaphoreSlim _thingsLock = new(1, 1);
    private (DateTimeOffset At, IReadOnlyList<SmartLifeCloud.Thing> Things)? _things;

    private bool ViaCloud(SmartDevice d) => d.Provider == Providers.Tuya && d.TuyaId is not null && SmartLifeLinked;

    private bool LanDown(SmartDevice d) =>
        string.IsNullOrEmpty(d.Host) || _lanDown.TryGetValue(d.Id, out var until) && until > DateTimeOffset.UtcNow;

    /// <summary>The account's devices, shared by the parallel state reads of one list (a few seconds).</summary>
    private async Task<IReadOnlyList<SmartLifeCloud.Thing>> CachedThingsAsync(CancellationToken ct)
    {
        await _thingsLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_things is { } c && DateTimeOffset.UtcNow - c.At < TimeSpan.FromSeconds(4)) return c.Things;
            var list = await WithSmartLifeAsync(cloud => cloud.ThingsAsync(ct), ct).ConfigureAwait(false);
            _things = (DateTimeOffset.UtcNow, list);
            return list;
        }
        finally { _thingsLock.Release(); }
    }

    private static bool IsDeviceError(Exception ex) => ex is SmartHomeException or IOException or System.Net.Sockets.SocketException
        or HttpRequestException or OperationCanceledException or System.Security.Cryptography.CryptographicException or FormatException;

    /// <summary>
    /// Runs a command on each device in parallel. Smart Life devices get <paramref name="lan"/> for a few seconds and
    /// otherwise the same command through the account (<paramref name="viaCloud"/>). Returns per-device errors.
    /// </summary>
    public async Task<IReadOnlyList<string>> ControlAsync(IReadOnlyList<SmartDevice> devices, Func<ISmartDriver, SmartDevice, CancellationToken, Task> lan,
        Func<SmartLifeCloud.Thing, JsonObject, JsonArray> viaCloud, CancellationToken ct)
    {
        var errors = new List<string>();
        await Task.WhenAll(devices.Select(async d =>
        {
            try
            {
                if (!ViaCloud(d)) { await lan(Driver(d), d, ct).ConfigureAwait(false); return; }
                if (!LanDown(d))
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(LanTry);
                    try { await lan(Driver(d), d, cts.Token).ConfigureAwait(false); _lanDown.TryRemove(d.Id, out _); return; }
                    catch (Exception ex) when (IsDeviceError(ex) && !ct.IsCancellationRequested) { _lanDown[d.Id] = DateTimeOffset.UtcNow + LanRetry; }
                }
                await WithSmartLifeAsync(async cloud =>
                {
                    var thing = (await cloud.ThingsAsync(ct).ConfigureAwait(false)).FirstOrDefault(t => t.Id == d.TuyaId)
                                ?? throw new SmartHomeException("non è più nell'account Smart Life");
                    if (!thing.Online) throw new SmartHomeException("è offline in Smart Life: spento dall'interruttore o senza Wi-Fi");
                    var spec = await SpecAsync(cloud, thing.Id, ct).ConfigureAwait(false);
                    await cloud.SendCommandsAsync(thing.Id, viaCloud(thing, spec), ct).ConfigureAwait(false);
                    _things = null;
                    return true;
                }, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsDeviceError(ex)) { lock (errors) errors.Add($"{d.Name}: {ex.Message}"); }
        })).ConfigureAwait(false);
        return errors;
    }

    /// <summary>All devices, with live state when <paramref name="withState"/> (queried in parallel).</summary>
    public async Task<JsonArray> ListAsync(bool withState, CancellationToken ct)
    {
        var devices = _store.All;
        var states = withState
            ? await Task.WhenAll(devices.Select(d => StateAsync(d, ct))).ConfigureAwait(false)
            : devices.Select(_ => (DeviceState?)null).ToArray();
        var arr = new JsonArray();
        for (var i = 0; i < devices.Count; i++) arr.Add(ToJson(devices[i], states[i]));
        return arr;
    }

    public JsonObject ToJson(SmartDevice d, DeviceState? state)
    {
        var o = new JsonObject
        {
            ["id"] = d.Id, ["name"] = d.Name, ["provider"] = d.Provider, ["kind"] = d.Kind, ["host"] = d.Host,
            ["room"] = d.Room, ["mac"] = d.Mac, ["model"] = d.Model,
        };
        if (d.Provider == Providers.Tuya)
        {
            o["tuyaId"] = d.TuyaId;
            o["tuyaVersion"] = d.TuyaVersion ?? "3.3";
            o["hasLocalKey"] = d.TuyaId is not null && _vault.Get(SecretKeys.TuyaLocalKey(d.TuyaId)) is not null;
        }
        if (d.DevType is { } t) o["devType"] = t;
        if (d.Protocol is not null) o["protocol"] = d.Protocol;
        if (d.Kind == DeviceKinds.Remote)
            o["buttons"] = new JsonArray(d.Buttons.Select(b => (JsonNode)new JsonObject { ["name"] = b.Name, ["signal"] = b.Signal }).ToArray());
        if (state is not null) o["state"] = StateJson(state);
        return o;
    }

    public static JsonObject StateJson(DeviceState s) => new()
    {
        ["online"] = s.Online, ["on"] = s.On, ["brightness"] = s.Brightness, ["color"] = s.Color, ["colorTemp"] = s.ColorTemp,
        ["mode"] = s.Mode, ["error"] = s.Error, ["capabilities"] = new JsonArray(s.Capabilities.Select(c => (JsonNode)c).ToArray()),
    };

    /// <summary>Runs <paramref name="act"/> on each device in parallel; returns per-device errors.</summary>
    public async Task<IReadOnlyList<string>> ForEachAsync(IReadOnlyList<SmartDevice> devices, Func<ISmartDriver, SmartDevice, Task> act)
    {
        var errors = new List<string>();
        await Task.WhenAll(devices.Select(async d =>
        {
            try { await act(Driver(d), d).ConfigureAwait(false); }
            catch (Exception ex) when (ex is SmartHomeException or IOException or System.Net.Sockets.SocketException or HttpRequestException or OperationCanceledException)
            { lock (errors) errors.Add($"{d.Name}: {ex.Message}"); }
        })).ConfigureAwait(false);
        return errors;
    }

    public async Task<bool> ToggleTargetAsync(SmartDevice d, CancellationToken ct)
    {
        var s = await Driver(d).GetStateAsync(d, ct).ConfigureAwait(false);
        return s.On != true;
    }

    // ---- remotes

    private IRemoteDriver RemoteDriver(SmartDevice d) =>
        d.Kind == DeviceKinds.Remote && Driver(d) is IRemoteDriver r ? r : throw new SmartHomeException($"{d.Name} non è un telecomando");

    public async Task SendButtonAsync(SmartDevice d, string button, CancellationToken ct)
    {
        var b = d.Buttons.FirstOrDefault(x => x.Name.Equals(button, StringComparison.OrdinalIgnoreCase))
                ?? throw new SmartHomeException($"{d.Name} non ha il tasto '{button}'. Tasti: {string.Join(", ", d.Buttons.Select(x => x.Name))}");
        await RemoteDriver(d).SendAsync(d, Convert.FromBase64String(b.Code), ct).ConfigureAwait(false);
    }

    public async Task<RemoteButton> LearnAsync(SmartDevice d, string button, string signal, CancellationToken ct)
    {
        var code = await RemoteDriver(d).LearnAsync(d, signal, ct).ConfigureAwait(false);
        return SaveButton(d.Id, button, Convert.ToBase64String(code), signal);
    }

    public RemoteButton SaveButton(string deviceId, string name, string code, string signal)
    {
        var d = _store.Find(deviceId) ?? throw new KeyNotFoundException($"Dispositivo {deviceId} non trovato");
        if (d.Kind != DeviceKinds.Remote) throw new SmartHomeException($"{d.Name} non è un telecomando");
        name = name.Trim();
        if (name.Length is 0 or > 60) throw new ArgumentException("Nome del tasto: da 1 a 60 caratteri");
        var b = new RemoteButton { Name = name, Code = Convert.ToBase64String(BroadlinkDriver.ParseCode(code)), Signal = signal == "rf" ? "rf" : "ir" };
        var buttons = d.Buttons.Where(x => !x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Append(b).ToList();
        _store.Upsert(d with { Buttons = buttons });
        return b;
    }

    public bool DeleteButton(string deviceId, string name)
    {
        var d = _store.Find(deviceId) ?? throw new KeyNotFoundException($"Dispositivo {deviceId} non trovato");
        var buttons = d.Buttons.Where(x => !x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (buttons.Count == d.Buttons.Count) return false;
        _store.Upsert(d with { Buttons = buttons });
        return true;
    }

    // ---- device management (REST, not actions: inputs may carry secrets)

    public SmartDevice Save(SmartDeviceInput input)
    {
        var existing = input.Id is { Length: > 0 } ? _store.Find(input.Id) ?? throw new KeyNotFoundException($"Dispositivo {input.Id} non trovato") : null;
        var provider = (input.Provider ?? existing?.Provider ?? "").Trim().ToLowerInvariant();
        if (!Providers.All.Contains(provider)) throw new ArgumentException($"Marca non valida: usa {string.Join(", ", Providers.All)}");
        var host = (input.Host ?? existing?.Host ?? "").Trim();
        // Smart Life devices may have no LAN address: they are then reached through the account only.
        if (!(provider == Providers.Tuya && host.Length == 0)
            && (!IPAddress.TryParse(host, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork))
            throw new ArgumentException("Indirizzo IP non valido (es. 192.168.1.50). Conviene riservarlo nel router.");
        var kind = (input.Kind ?? existing?.Kind ?? (provider == Providers.Broadlink ? DeviceKinds.Remote : DeviceKinds.Light)).Trim().ToLowerInvariant();
        if (!DeviceKinds.All.Contains(kind)) throw new ArgumentException("Tipo non valido: light, plug o remote");
        if (provider == Providers.Broadlink) kind = DeviceKinds.Remote;
        else if (kind == DeviceKinds.Remote) throw new ArgumentException("Solo i Broadlink sono telecomandi");
        var name = (input.Name ?? existing?.Name ?? "").Trim();
        if (name.Length is 0 or > 60) throw new ArgumentException("Nome: da 1 a 60 caratteri");
        if (_store.All.Any(d => d.Id != existing?.Id && d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Esiste già un dispositivo chiamato '{name}'");

        var tuyaId = (input.TuyaId ?? existing?.TuyaId)?.Trim();
        var tuyaVersion = (input.TuyaVersion ?? existing?.TuyaVersion)?.Trim();
        if (provider == Providers.Tuya)
        {
            if (string.IsNullOrEmpty(tuyaId)) throw new ArgumentException("Serve l'ID del dispositivo Tuya");
            tuyaVersion ??= "3.3";
            if (tuyaVersion is not ("3.3" or "3.4" or "3.5")) throw new ArgumentException("Versione Tuya supportata: 3.3, 3.4 o 3.5");
            if (input.LocalKey is { Length: > 0 } key)
            {
                if (key.Trim().Length != 16) throw new ArgumentException("La local key Tuya è di 16 caratteri");
                _vault.Set(SecretKeys.TuyaLocalKey(tuyaId), key.Trim());
            }
        }
        var protocol = input.Protocol ?? existing?.Protocol;
        if (protocol is not null and not ("8byte" or "9byte" or "auto")) throw new ArgumentException("Protocollo Magic Home: auto, 8byte o 9byte");

        var device = new SmartDevice
        {
            Id = existing?.Id ?? NewId(name),
            Name = name, Provider = provider, Kind = kind, Host = host,
            Room = string.IsNullOrWhiteSpace(input.Room) ? (input.Room is null ? existing?.Room : null) : input.Room.Trim(),
            Mac = input.Mac ?? existing?.Mac, Model = input.Model ?? existing?.Model,
            TuyaId = provider == Providers.Tuya ? tuyaId : null, TuyaVersion = provider == Providers.Tuya ? tuyaVersion : null,
            Dps = input.Dps ?? existing?.Dps,
            DevType = input.DevType ?? existing?.DevType,
            Protocol = protocol == "auto" ? null : protocol,
            Buttons = existing?.Buttons ?? new(),
        };
        if (provider == Providers.Broadlink && string.IsNullOrEmpty(device.Mac))
            throw new ArgumentException("Per i Broadlink serve il MAC: aggiungilo dalla ricerca in rete");
        if (provider == Providers.MeRgbw && MacAddress.Normalize(device.Mac) is null)
            throw new ArgumentException("Per le luci MeRGBW serve il MAC: aggiungile dalla ricerca in rete");
        return _store.Upsert(device);
    }

    private string NewId(string name)
    {
        var slug = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        if (slug.Length == 0) slug = "device";
        if (slug.Length > 24) slug = slug[..24];
        var id = slug;
        for (var i = 2; _store.Find(id) is not null; i++) id = $"{slug}-{i}";
        return id;
    }

    public bool Remove(string id)
    {
        var d = _store.Find(id);
        if (d is null) return false;
        if (d.TuyaId is not null && _store.All.Count(x => x.TuyaId == d.TuyaId) == 1) _vault.Set(SecretKeys.TuyaLocalKey(d.TuyaId), null);
        return _store.Remove(id);
    }

    public async Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(CancellationToken ct)
    {
        var window = TimeSpan.FromSeconds(3);
        var tasks = _drivers.Values.Select(async drv =>
        {
            try { return await drv.DiscoverAsync(window, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is SmartHomeException or IOException or System.Net.Sockets.SocketException) { return (IReadOnlyList<DiscoveredDevice>)Array.Empty<DiscoveredDevice>(); }
        });
        var found = (await Task.WhenAll(tasks).ConfigureAwait(false)).SelectMany(x => x).ToList();
        var saved = _store.All;
        return found.Select(f => f with
        {
            AddedAs = saved.FirstOrDefault(s => s.Provider == f.Provider && (SameAddress(s, f) || f.TuyaId is not null && s.TuyaId == f.TuyaId
                || f.Mac is not null && s.Mac is not null && s.Mac.Equals(f.Mac, StringComparison.OrdinalIgnoreCase)))?.Id,
        }).OrderBy(f => f.Provider).ThenBy(f => f.Host).ToList();
    }

    // ---- accounts

    public JsonObject Accounts()
    {
        static string? Mask(string? email) => email is null ? null : email.IndexOf('@') is var at and > 1 ? email[0] + new string('•', Math.Min(6, at - 1)) + email[at..] : "••••";
        return new JsonObject
        {
            ["smartLife"] = SmartLifeCloud.DeserializeTokens(_vault.Get(SecretKeys.SmartLifeTokens)) is { } sl
                ? new JsonObject { ["configured"] = true, ["username"] = Mask(sl.Username) }
                : new JsonObject { ["configured"] = false, ["pending"] = _qr is not null },
            ["tapo"] = new JsonObject { ["configured"] = _vault.Get(SecretKeys.TapoPassword) is not null, ["email"] = Mask(_vault.Get(SecretKeys.TapoEmail)) },
            ["tuyaCloud"] = new JsonObject
            {
                ["configured"] = _vault.Get(SecretKeys.TuyaAccessSecret) is not null,
                ["region"] = _vault.Get(SecretKeys.TuyaRegion),
                ["regions"] = new JsonArray(TuyaCloud.Regions.Keys.Select(k => (JsonNode)k).ToArray()),
            },
        };
    }

    public void SetTapoAccount(TapoAccountInput input)
    {
        var email = input.Email?.Trim();
        if (string.IsNullOrEmpty(email) || !email.Contains('@')) throw new ArgumentException("Email TP-Link non valida");
        if (string.IsNullOrEmpty(input.Password)) throw new ArgumentException("Serve la password TP-Link");
        _vault.Set(SecretKeys.TapoEmail, email);
        _vault.Set(SecretKeys.TapoPassword, input.Password);
        (_drivers.GetValueOrDefault(Providers.Tapo) as TapoDriver)?.Reset();
    }

    public void SetTuyaCloud(TuyaCloudInput input)
    {
        var region = (input.Region ?? "eu").Trim().ToLowerInvariant();
        if (!TuyaCloud.Regions.ContainsKey(region)) throw new ArgumentException($"Regione non valida: {string.Join(", ", TuyaCloud.Regions.Keys)}");
        if (string.IsNullOrWhiteSpace(input.AccessId) || string.IsNullOrWhiteSpace(input.AccessSecret)) throw new ArgumentException("Servono Access ID e Access Secret del progetto Tuya");
        _vault.Set(SecretKeys.TuyaAccessId, input.AccessId.Trim());
        _vault.Set(SecretKeys.TuyaAccessSecret, input.AccessSecret.Trim());
        _vault.Set(SecretKeys.TuyaRegion, region);
    }

    public void ClearAccount(string provider)
    {
        switch (provider)
        {
            case Providers.Tapo:
                _vault.Set(SecretKeys.TapoEmail, null); _vault.Set(SecretKeys.TapoPassword, null);
                (_drivers.GetValueOrDefault(Providers.Tapo) as TapoDriver)?.Reset();
                break;
            case "smartlife":
                _vault.Set(SecretKeys.SmartLifeTokens, null); _vault.Set(SecretKeys.SmartLifeUserCode, null); _qr = null;
                break;
            case Providers.Tuya:
                _vault.Set(SecretKeys.TuyaAccessId, null); _vault.Set(SecretKeys.TuyaAccessSecret, null); _vault.Set(SecretKeys.TuyaRegion, null);
                break;
            default: throw new ArgumentException("Account sconosciuto");
        }
    }


    // ---- Smart Life account (QR login)

    private sealed record PendingQr(string Token, string UserCode, DateTimeOffset Started);
    private PendingQr? _qr;

    /// <summary>Starts the QR login; returns the text to encode in the QR code that the Smart Life app scans.</summary>
    public async Task<string> StartSmartLifeLoginAsync(string? userCode, CancellationToken ct)
    {
        var code = userCode?.Trim() ?? "";
        if (code.Length is < 4 or > 64 || code.Any(char.IsWhiteSpace))
            throw new ArgumentException("User Code non valido: lo trovi nell'app Smart Life → Io → Impostazioni → Account e sicurezza → User Code");
        using var http = _cloudHttp();
        var token = await new SmartLifeCloud(http).StartQrAsync(code, ct).ConfigureAwait(false);
        _qr = new PendingQr(token, code, DateTimeOffset.UtcNow);
        return SmartLifeCloud.QrText(token);
    }

    /// <summary>True once the user approved the login in the Smart Life app (tokens saved in the vault).</summary>
    public async Task<bool> PollSmartLifeLoginAsync(CancellationToken ct)
    {
        var qr = _qr ?? throw new SmartHomeException("Nessun accesso Smart Life in corso: genera di nuovo il QR");
        if (DateTimeOffset.UtcNow - qr.Started > TimeSpan.FromMinutes(5)) { _qr = null; throw new SmartHomeException("QR scaduto: generane uno nuovo"); }
        using var http = _cloudHttp();
        var tokens = await new SmartLifeCloud(http).PollQrAsync(qr.Token, qr.UserCode, ct).ConfigureAwait(false);
        if (tokens is null) return false;
        _vault.Set(SecretKeys.SmartLifeUserCode, qr.UserCode);
        _vault.Set(SecretKeys.SmartLifeTokens, SmartLifeCloud.SerializeTokens(tokens));
        _qr = null;
        return true;
    }

    private async Task<IReadOnlyList<TuyaCloud.CloudDevice>?> TuyaCloudDevicesAsync(HttpClient http, CancellationToken ct)
    {
        if (SmartLifeLinked)
        {
            var cloud = await OpenSmartLifeAsync(http, ct).ConfigureAwait(false);
            return await cloud.DevicesAsync(ct).ConfigureAwait(false);
        }
        var id = _vault.Get(SecretKeys.TuyaAccessId);
        var secret = _vault.Get(SecretKeys.TuyaAccessSecret);
        if (id is null || secret is null) return null;
        return await new TuyaCloud(http, id, secret, _vault.Get(SecretKeys.TuyaRegion) ?? "eu").DevicesAsync(ct).ConfigureAwait(false);
    }

    // ---- sync: accounts + LAN search → devices

    private string UniqueName(string name)
    {
        name = name.Trim();
        if (name.Length == 0) name = "Dispositivo";
        if (name.Length > 56) name = name[..56];
        var candidate = name;
        for (var i = 2; _store.All.Any(d => d.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)); i++) candidate = $"{name} {i}";
        return candidate;
    }

    /// <summary>Smart Life categories that are lights or switchable sockets (added even when not on the LAN).</summary>
    private static readonly HashSet<string> SwitchCategories = new() { "dj", "dd", "xdd", "fwd", "dc", "tgq", "tgkg", "fsd", "gyd", "mbd", "sxd", "tyndj", "cz", "pc", "kg", "tdq", "dlq" };

    private static bool SameDps(Dictionary<string, string> a, Dictionary<string, string>? b) =>
        b is not null && a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private static bool SameMac(string? a, string? b) =>
        MacAddress.Normalize(a) is { } x && MacAddress.Normalize(b) is { } y && x == y;

    /// <summary>Same IP means same device, except behind a bridge, where several lights share it.</summary>
    private static bool SameAddress(SmartDevice saved, DiscoveredDevice found) =>
        found.Provider != Providers.MeRgbw && saved.Host == found.Host;

    /// <summary>
    /// Reads the devices of every linked account (Smart Life/Tuya, TP-Link), searches the LAN, and adds or updates
    /// every device the PC can control: cloud devices are matched to their LAN address by Tuya id or MAC; Magic Home
    /// and Broadlink need no account and are added as found. Existing devices keep their names and get fresh IPs.
    /// </summary>
    public async Task<JsonObject> SyncAsync(CancellationToken ct)
    {
        using var http = _cloudHttp();
        var errors = new JsonArray();
        async Task<T?> Safe<T>(string label, Func<Task<T?>> f) where T : class
        {
            try { return await f().ConfigureAwait(false); }
            catch (Exception ex) when (ex is SmartHomeException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or FormatException)
            {
                lock (errors) errors.Add($"{label}: {(ex is TaskCanceledException ? "il cloud non risponde" : ex.Message)}");
                return null;
            }
        }
        var tapoEmail = _vault.Get(SecretKeys.TapoEmail);
        var tapoPassword = _vault.Get(SecretKeys.TapoPassword);
        var lanTask = DiscoverAsync(ct);
        var tuyaTask = Safe("Smart Life", () => TuyaCloudDevicesAsync(http, ct));
        var tapoTask = tapoEmail is null || tapoPassword is null ? Task.FromResult<IReadOnlyList<TapoCloud.CloudDevice>?>(null)
            : Safe("TP-Link", async () => (IReadOnlyList<TapoCloud.CloudDevice>?)await new TapoCloud(http).DevicesAsync(tapoEmail, tapoPassword, ct).ConfigureAwait(false));
        await Task.WhenAll(lanTask, tuyaTask, tapoTask).ConfigureAwait(false);
        var lan = lanTask.Result;

        var added = new JsonArray(); var updated = new JsonArray(); var notOnLan = new JsonArray(); var needs = new JsonArray();
        void Updated(SmartDevice before, SmartDevice after)
        {
            if (before == after) return;
            _store.Upsert(after);
            if (!updated.Any(n => n?.ToString() == after.Name)) updated.Add(after.Name);
        }
        SmartDevice Add(SmartDeviceInput input)
        {
            var d = Save(input with { Name = UniqueName(input.Name ?? "Dispositivo") });
            added.Add(d.Name);
            return d;
        }

        // Tuya / Smart Life: the cloud gives ids, names and keys; the LAN broadcasts give the IP and protocol version.
        var tuyaCloud = tuyaTask.Result;
        var tuyaLan = lan.Where(d => d.Provider == Providers.Tuya && d.TuyaId is not null).GroupBy(d => d.TuyaId!).ToDictionary(g => g.Key, g => g.First());
        foreach (var c in tuyaCloud ?? Array.Empty<TuyaCloud.CloudDevice>())
        {
            // Thermostats are read and set through the account (smarthome.smartlife_*): as local "plugs" they would
            // be switched off by "spegni tutto".
            if (SmartLifeThings.IsThermostat(c.Category)) continue;
            _vault.Set(SecretKeys.TuyaLocalKey(c.Id), c.LocalKey);
            tuyaLan.TryGetValue(c.Id, out var seen);
            if (_store.All.FirstOrDefault(d => d.TuyaId == c.Id) is { } existing)
            {
                Updated(existing, existing with
                {
                    Host = seen?.Host ?? existing.Host, TuyaVersion = seen?.TuyaVersion is "3.3" or "3.4" or "3.5" ? seen.TuyaVersion : existing.TuyaVersion,
                    Dps = c.Dps is null || SameDps(c.Dps, existing.Dps) ? existing.Dps : c.Dps,
                });
                continue;
            }
            // Not on the LAN (other network, PC elsewhere, broadcasts blocked): with the Smart Life account it is still
            // controllable through the cloud, so it is added without an address.
            if (seen is null && !SmartLifeLinked) { notOnLan.Add(c.Name); continue; }
            // Sensors, curtains, ACs…: read and set through smarthome.smartlife_* (Aurora), not as lights or plugs.
            if (seen is null && !SwitchCategories.Contains(c.Category)) continue;
            Add(new SmartDeviceInput
            {
                Name = c.Name, Provider = Providers.Tuya, Host = seen?.Host ?? "", TuyaId = c.Id, Dps = c.Dps, Model = c.Product,
                Kind = c.Dps is { } dps ? (TuyaDriver.IsLightLayout(dps) ? DeviceKinds.Light : DeviceKinds.Plug) : TuyaCloud.KindOf(c.Category),
                TuyaVersion = seen?.TuyaVersion is "3.4" or "3.5" ? seen.TuyaVersion : "3.3",
            });
        }
        foreach (var f in tuyaLan.Values.Where(f => _vault.Get(SecretKeys.TuyaLocalKey(f.TuyaId!)) is null && _store.All.All(d => d.TuyaId != f.TuyaId)))
            needs.Add($"Tuya {f.Host}: collega l'account Smart Life per leggerne la chiave");

        // TP-Link Tapo: the cloud gives names and MACs; the LAN search or the ARP table gives the IP.
        var tapoCloud = tapoTask.Result;
        var tapoLan = lan.Where(d => d.Provider == Providers.Tapo).ToList();
        if (tapoCloud is not null)
        {
            var missing = tapoCloud.Where(c => !tapoLan.Any(l => SameMac(l.Mac, c.Mac))).Select(c => c.Mac).ToList();
            var arp = missing.Count > 0 ? await _macResolver(missing, ct).ConfigureAwait(false) : new Dictionary<string, string>();
            foreach (var c in tapoCloud)
            {
                var host = tapoLan.FirstOrDefault(l => SameMac(l.Mac, c.Mac))?.Host ?? arp.GetValueOrDefault(c.Mac);
                var existing = _store.All.FirstOrDefault(d => d.Provider == Providers.Tapo && (SameMac(d.Mac, c.Mac) || host is not null && d.Host == host));
                if (existing is not null)
                {
                    Updated(existing, existing with { Host = host ?? existing.Host, Mac = existing.Mac ?? c.Mac, Model = existing.Model ?? c.Model });
                    continue;
                }
                if (host is null) { notOnLan.Add(c.Name); continue; }
                Add(new SmartDeviceInput { Name = c.Name, Provider = Providers.Tapo, Kind = c.Kind, Host = host, Mac = c.Mac, Model = c.Model });
            }
        }

        // LAN-only devices: Magic Home and Broadlink need no account; Tapo found without a cloud list.
        foreach (var f in lan.Where(f => f.Provider is Providers.MagicHome or Providers.Broadlink or Providers.Tapo or Providers.MeRgbw))
        {
            var existing = _store.All.FirstOrDefault(d => d.Provider == f.Provider && (SameMac(d.Mac, f.Mac) || SameAddress(d, f)));
            if (existing is not null)
            {
                Updated(existing, existing with { Host = f.Host, Mac = existing.Mac ?? f.Mac, DevType = existing.DevType ?? f.DevType });
                continue;
            }
            if (f.Provider == Providers.Tapo)
            {
                if (tapoEmail is null) { needs.Add($"Tapo {f.Host}: aggiungi l'account TP-Link"); continue; }
            }
            if (f.Note is not null && f.Provider == Providers.Broadlink) { needs.Add($"{f.Name} ({f.Host}): {f.Note}"); continue; }
            Add(new SmartDeviceInput
            {
                Name = f.Name ?? Providers.Label(f.Provider), Provider = f.Provider, Kind = f.Kind, Host = f.Host, Mac = f.Mac, Model = f.Model, DevType = f.DevType,
            });
        }

        return new JsonObject
        {
            ["added"] = added, ["updated"] = updated, ["notOnLan"] = notOnLan, ["needs"] = needs, ["errors"] = errors,
            ["devices"] = _store.All.Count,
        };
    }

    // ---- Smart Life account: live values, any setting and scenes of every device (also those not on the LAN)

    public bool SmartLifeLinked => SmartLifeCloud.DeserializeTokens(_vault.Get(SecretKeys.SmartLifeTokens)) is not null;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, JsonObject> _specs = new();

    private async Task<T> WithSmartLifeAsync<T>(Func<SmartLifeCloud, Task<T>> f, CancellationToken ct)
    {
        using var http = _cloudHttp();
        try
        {
            var cloud = await OpenSmartLifeAsync(http, ct).ConfigureAwait(false);
            return await f(cloud).ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new SmartHomeException("Il cloud Smart Life non risponde"); }
        catch (HttpRequestException ex) { throw new SmartHomeException($"Smart Life non raggiungibile: {ex.Message}"); }
    }

    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    /// <summary>
    /// A client with a valid token. Only one caller refreshes at a time: the state reads of a list run in parallel,
    /// and two refreshes with the same token make one fail and can leave the account logged out.
    /// </summary>
    private async Task<SmartLifeCloud> OpenSmartLifeAsync(HttpClient http, CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var tokens = SmartLifeCloud.DeserializeTokens(_vault.Get(SecretKeys.SmartLifeTokens))
                         ?? throw new SmartHomeException("Account Smart Life non collegato: collegalo in Casa smart (QR dall'app Smart Life)");
            var cloud = new SmartLifeCloud(http).WithTokens(tokens);
            if (await cloud.RefreshIfNeededAsync(ct).ConfigureAwait(false)) _vault.Set(SecretKeys.SmartLifeTokens, SmartLifeCloud.SerializeTokens(cloud.Current!));
            return cloud;
        }
        finally { _tokenLock.Release(); }
    }

    /// <summary>Spec of a device, kept for the agent's lifetime (it never changes); empty when the cloud doesn't give one.</summary>
    private async Task<JsonObject> SpecAsync(SmartLifeCloud cloud, string id, CancellationToken ct)
    {
        if (_specs.TryGetValue(id, out var cached)) return cached;
        try { return _specs[id] = await cloud.SpecAsync(id, ct).ConfigureAwait(false); }
        catch (SmartHomeException) { return new JsonObject(); }
    }

    private static SmartLifeCloud.Thing PickThing(IReadOnlyList<SmartLifeCloud.Thing> things, string query)
    {
        var q = query.Trim();
        var exact = things.Where(t => t.Name.Equals(q, StringComparison.OrdinalIgnoreCase) || t.Id == q).ToList();
        var list = exact.Count > 0 ? exact : things.Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        return list.Count switch
        {
            1 => list[0],
            0 => throw new SmartHomeException($"Nessun dispositivo Smart Life '{query}'. Dispositivi: {string.Join(", ", things.Select(t => t.Name))}"),
            _ => throw new SmartHomeException($"'{query}' corrisponde a più dispositivi Smart Life: {string.Join(", ", list.Select(t => t.Name))}"),
        };
    }

    /// <summary>
    /// Every Smart Life device (or the ones whose name contains <paramref name="filter"/>) with its values made readable:
    /// temperatures in °C, on/off, modes. With one device, also what can be set on it.
    /// </summary>
    public Task<JsonArray> SmartLifeOverviewAsync(string? filter, CancellationToken ct) => WithSmartLifeAsync(async cloud =>
    {
        var things = await cloud.ThingsAsync(ct).ConfigureAwait(false);
        IReadOnlyList<SmartLifeCloud.Thing> chosen = string.IsNullOrWhiteSpace(filter) || SmartLifeThings.AllWords.Contains(filter.Trim(), StringComparer.OrdinalIgnoreCase)
            ? things
            : things.Where(t => t.Name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } f ? f : new[] { PickThing(things, filter) };
        var specs = await Task.WhenAll(chosen.Select(t => SpecAsync(cloud, t.Id, ct))).ConfigureAwait(false);
        var arr = new JsonArray();
        for (var i = 0; i < chosen.Count; i++)
            arr.Add(SmartLifeThings.Describe(chosen[i], specs[i], withControls: chosen.Count == 1));
        return arr;
    }, ct);

    /// <summary>Sets one value of a Smart Life device by code, in readable units (21.5 for 21.5 °C, "manual", true).</summary>
    public Task<string> SmartLifeSetAsync(string device, string code, JsonNode? value, CancellationToken ct) => WithSmartLifeAsync(async cloud =>
    {
        var thing = PickThing(await cloud.ThingsAsync(ct).ConfigureAwait(false), device);
        if (!thing.Online) throw new SmartHomeException($"{thing.Name} è offline in Smart Life");
        var spec = await SpecAsync(cloud, thing.Id, ct).ConfigureAwait(false);
        var (realCode, raw, said) = SmartLifeThings.Command(thing, spec, code, value);
        await cloud.SendCommandsAsync(thing.Id, new JsonArray(new JsonObject { ["code"] = realCode, ["value"] = raw }), ct).ConfigureAwait(false);
        return $"{thing.Name}: {said}";
    }, ct);

    /// <summary>On/off through the account: for devices not on the LAN, or when the local connection fails.</summary>
    public Task<string> SmartLifePowerAsync(string? tuyaId, string name, bool on, CancellationToken ct) => WithSmartLifeAsync(async cloud =>
    {
        var things = await cloud.ThingsAsync(ct).ConfigureAwait(false);
        var thing = things.FirstOrDefault(t => tuyaId is not null && t.Id == tuyaId) ?? PickThing(things, name);
        if (!thing.Online) throw new SmartHomeException($"{thing.Name} è offline in Smart Life");
        var spec = await SpecAsync(cloud, thing.Id, ct).ConfigureAwait(false);
        var code = SmartLifeThings.PowerCode(thing, spec) ?? throw new SmartHomeException($"{thing.Name} non si accende e spegne");
        await cloud.SendCommandsAsync(thing.Id, new JsonArray(new JsonObject { ["code"] = code, ["value"] = on }), ct).ConfigureAwait(false);
        return thing.Name;
    }, ct);

    public Task<IReadOnlyList<SmartLifeCloud.Scene>> SmartLifeScenesAsync(CancellationToken ct) => WithSmartLifeAsync(cloud => cloud.ScenesAsync(ct), ct);

    public Task<string> RunSmartLifeSceneAsync(string name, CancellationToken ct) => WithSmartLifeAsync(async cloud =>
    {
        var scenes = await cloud.ScenesAsync(ct).ConfigureAwait(false);
        var q = name.Trim();
        var matches = scenes.Where(x => x.Name.Equals(q, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches = scenes.Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1)
            throw new SmartHomeException(matches.Count == 0
                ? $"Nessuno scenario '{name}'. Scenari: {(scenes.Count == 0 ? "nessuno" : string.Join(", ", scenes.Select(x => x.Name)))}"
                : $"'{name}' corrisponde a più scenari: {string.Join(", ", matches.Select(x => x.Name))}");
        await cloud.TriggerSceneAsync(matches[0], ct).ConfigureAwait(false);
        return matches[0].Name;
    }, ct);
}
