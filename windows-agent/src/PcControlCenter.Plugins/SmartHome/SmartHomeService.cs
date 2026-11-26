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

    public SmartHomeService(SmartDeviceStore store, ISecretVault vault, IEnumerable<ISmartDriver>? drivers = null, Func<HttpClient>? cloudHttp = null)
    {
        _store = store;
        _vault = vault;
        _drivers = (drivers ?? new ISmartDriver[] { new MagicHomeDriver(), new TapoDriver(vault), new BroadlinkDriver(), new TuyaDriver(vault) })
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

    public async Task<DeviceState> StateAsync(SmartDevice d, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));
        try { return await Driver(d).GetStateAsync(d, cts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return DeviceState.Offline("Il dispositivo non risponde"); }
        catch (Exception ex) when (ex is SmartHomeException or IOException or System.Net.Sockets.SocketException or HttpRequestException or System.Security.Cryptography.CryptographicException or FormatException)
        { return DeviceState.Offline(ex.Message); }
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
        if (!IPAddress.TryParse(host, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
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
            AddedAs = saved.FirstOrDefault(s => s.Provider == f.Provider && (s.Host == f.Host || f.TuyaId is not null && s.TuyaId == f.TuyaId
                || f.Mac is not null && s.Mac is not null && s.Mac.Equals(f.Mac, StringComparison.OrdinalIgnoreCase)))?.Id,
        }).OrderBy(f => f.Provider).ThenBy(f => f.Host).ToList();
    }

    // ---- accounts

    public JsonObject Accounts()
    {
        static string? Mask(string? email) => email is null ? null : email.IndexOf('@') is var at and > 1 ? email[0] + new string('•', Math.Min(6, at - 1)) + email[at..] : "••••";
        return new JsonObject
        {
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
            case Providers.Tuya:
                _vault.Set(SecretKeys.TuyaAccessId, null); _vault.Set(SecretKeys.TuyaAccessSecret, null); _vault.Set(SecretKeys.TuyaRegion, null);
                break;
            default: throw new ArgumentException("Account sconosciuto");
        }
    }

    /// <summary>
    /// Reads ids, names and local keys from the Tuya cloud project, finds each device on the LAN (UDP broadcasts)
    /// and adds or updates it. Devices not seen on the LAN are reported, not added (their IP is unknown).
    /// </summary>
    public async Task<JsonObject> ImportTuyaAsync(CancellationToken ct)
    {
        var id = _vault.Get(SecretKeys.TuyaAccessId);
        var secret = _vault.Get(SecretKeys.TuyaAccessSecret);
        if (id is null || secret is null) throw new SmartHomeException("Imposta prima Access ID e Secret del progetto Tuya (Casa smart → Account).");
        using var http = _cloudHttp();
        var cloudTask = new TuyaCloud(http, id, secret, _vault.Get(SecretKeys.TuyaRegion) ?? "eu").DevicesAsync(ct);
        var lanTask = _drivers.TryGetValue(Providers.Tuya, out var drv) ? drv.DiscoverAsync(TimeSpan.FromSeconds(7), ct) : Task.FromResult<IReadOnlyList<DiscoveredDevice>>(Array.Empty<DiscoveredDevice>());
        await Task.WhenAll(cloudTask, lanTask).ConfigureAwait(false);
        var lan = lanTask.Result.ToDictionary(d => d.TuyaId!, d => d);

        var added = new JsonArray(); var updated = new JsonArray(); var notFound = new JsonArray();
        foreach (var c in cloudTask.Result)
        {
            _vault.Set(SecretKeys.TuyaLocalKey(c.Id), c.LocalKey);
            var existing = _store.All.FirstOrDefault(d => d.TuyaId == c.Id);
            lan.TryGetValue(c.Id, out var seen);
            if (existing is not null)
            {
                _store.Upsert(existing with
                {
                    Host = seen?.Host ?? existing.Host, TuyaVersion = seen?.TuyaVersion ?? existing.TuyaVersion, Dps = c.Dps ?? existing.Dps,
                });
                updated.Add(existing.Name);
                continue;
            }
            if (seen is null) { notFound.Add(c.Name); continue; }
            var name = c.Name;
            for (var i = 2; _store.All.Any(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); i++) name = $"{c.Name} {i}";
            var dev = Save(new SmartDeviceInput
            {
                Name = name, Provider = Providers.Tuya, Kind = c.Dps is { } dps ? (TuyaDriver.IsLightLayout(dps) ? DeviceKinds.Light : DeviceKinds.Plug) : TuyaCloud.KindOf(c.Category),
                Host = seen.Host, TuyaId = c.Id, TuyaVersion = seen.TuyaVersion is "3.4" or "3.5" ? seen.TuyaVersion : "3.3", Dps = c.Dps, Model = c.Product,
            });
            added.Add(dev.Name);
        }
        return new JsonObject { ["added"] = added, ["updated"] = updated, ["notOnLan"] = notFound };
    }
}
