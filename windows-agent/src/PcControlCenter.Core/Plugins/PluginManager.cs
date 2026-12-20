using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Security;
using PcControlCenter.Core.Versioning;

namespace PcControlCenter.Core.Plugins;

/// <summary>
/// Installs, isolates and gates plugins. A plugin's handlers only run when the plugin is enabled, compatible,
/// its dependencies are active and every permission its action needs has been granted by the user.
/// </summary>
public sealed class PluginManager : IActionGate
{
    private readonly object _lock = new();
    private readonly Dictionary<string, IPlugin> _plugins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (PluginStatus Status, string Message)> _status = new();
    private readonly ActionEngine _engine;
    private readonly IPluginStateStore _store;
    private readonly ILogger _log;
    private Dictionary<string, PluginState> _state;
    private readonly string _platform;

    public PluginManager(ActionEngine engine, IPluginStateStore store, ILogger<PluginManager>? log = null, string? platform = null)
    {
        _platform = platform ?? AgentInfo.CurrentPlatform;
        _engine = engine;
        _store = store;
        _log = log ?? (ILogger)NullLogger.Instance;
        _state = store.Load();
        engine.SetGate(this);
        engine.Register(new SequenceActionHandler());
        engine.Register(new ModuleCommandHandler());
    }

    /// <summary>Built-in plugins ship with the agent; their declared permissions are granted at first install.</summary>
    public void AddBuiltIn(IPlugin plugin)
    {
        lock (_lock)
        {
            ValidateManifest(plugin.Manifest);
            _plugins[plugin.Manifest.Id] = plugin;
            if (!_state.ContainsKey(plugin.Manifest.Id))
                _state[plugin.Manifest.Id] = new PluginState { Enabled = true, GrantedPermissions = plugin.Manifest.Permissions.ToList(), InstalledVersion = plugin.Manifest.Version };
        }
    }

    /// <summary>Loads previously imported packages from the store, then activates everything.</summary>
    public void Initialize()
    {
        lock (_lock)
        {
            foreach (var json in _store.LoadPackages())
            {
                try
                {
                    var pkg = DeclarativePluginPackage.Parse(json);
                    if (!_plugins.ContainsKey(pkg.Manifest.Id)) _plugins[pkg.Manifest.Id] = new DeclarativePlugin(pkg);
                }
                catch (FormatException ex) { _log.LogWarning("Skipping invalid plugin package: {Error}", ex.Message); }
            }
            Rebuild();
        }
    }

    public IReadOnlyList<PluginInfo> List()
    {
        lock (_lock)
        {
            return _plugins.Values.OrderBy(p => p.IsBuiltIn ? 0 : 1).ThenBy(p => p.Manifest.Name).Select(Info).ToList();
        }
    }

    public PluginInfo Get(string id)
    {
        lock (_lock) return Info(Require(id));
    }

    public PluginInfo SetEnabled(string id, bool enabled)
    {
        lock (_lock)
        {
            var plugin = Require(id);
            if (!enabled)
            {
                var dependents = ActiveDependents(id);
                if (dependents.Count > 0) throw new InvalidOperationException($"Cannot disable: required by {string.Join(", ", dependents)}");
            }
            _state[id].Enabled = enabled;
            Persist();
            Rebuild();
            return Info(plugin);
        }
    }

    public PluginInfo GrantPermissions(string id, IEnumerable<string> permissions)
    {
        lock (_lock)
        {
            var plugin = Require(id);
            foreach (var p in permissions)
            {
                if (!plugin.Manifest.Permissions.Contains(p)) throw new InvalidOperationException($"Plugin did not request permission '{p}'");
                if (!_state[id].GrantedPermissions.Contains(p)) _state[id].GrantedPermissions.Add(p);
            }
            Persist();
            Rebuild();
            return Info(plugin);
        }
    }

    public PluginInfo RevokePermissions(string id, IEnumerable<string> permissions)
    {
        lock (_lock)
        {
            var plugin = Require(id);
            _state[id].GrantedPermissions.RemoveAll(permissions.Contains);
            Persist();
            Rebuild();
            return Info(plugin);
        }
    }

    public PluginInfo Configure(string id, JsonObject configuration)
    {
        lock (_lock)
        {
            var plugin = Require(id);
            var descriptor = new ActionTypeDescriptor { Type = "config.validate", Title = "", Category = "", Parameters = plugin.Manifest.Configuration };
            var (normalized, errors) = ParameterValidator.Validate(descriptor, configuration);
            if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));
            _state[id].Configuration = normalized;
            Persist();
            return Info(plugin);
        }
    }

    /// <summary>Installs or updates a declarative plugin package. New plugins start disabled with no permissions granted.</summary>
    public PluginInfo Import(string packageJson)
    {
        lock (_lock)
        {
            var pkg = DeclarativePluginPackage.Parse(packageJson);
            var id = pkg.Manifest.Id;
            if (_plugins.TryGetValue(id, out var existing))
            {
                if (existing.IsBuiltIn) throw new InvalidOperationException("A built-in module cannot be replaced by an imported package");
                if (pkg.Manifest.SemVer <= existing.Manifest.SemVer)
                    throw new InvalidOperationException($"Version {pkg.Manifest.Version} is not newer than installed {existing.Manifest.Version}");
                var state = _state[id];
                // Keep only grants still requested; anything new must be approved again.
                state.GrantedPermissions.RemoveAll(p => !pkg.Manifest.Permissions.Contains(p));
                state.InstalledVersion = pkg.Manifest.Version;
                _engine.UnregisterPlugin(id);
            }
            else
            {
                _state[id] = new PluginState { Enabled = false, InstalledVersion = pkg.Manifest.Version };
            }
            _plugins[id] = new DeclarativePlugin(pkg);
            _store.SavePackage(id, packageJson);
            Persist();
            Rebuild();
            return Info(_plugins[id]);
        }
    }

    public void Remove(string id)
    {
        lock (_lock)
        {
            var plugin = Require(id);
            if (plugin.IsBuiltIn) throw new InvalidOperationException("Built-in modules cannot be removed; disable them instead");
            var dependents = Dependents(id);
            if (dependents.Count > 0) throw new InvalidOperationException($"Cannot remove: required by {string.Join(", ", dependents)}");
            _engine.UnregisterPlugin(id);
            _plugins.Remove(id);
            _state.Remove(id);
            _store.DeletePackage(id);
            Persist();
            Rebuild();
        }
    }

    // ---- IActionGate -------------------------------------------------------------------------

    public string? Check(string targetPluginId, IReadOnlyList<string> requiredPermissions, string? actingPluginId)
    {
        lock (_lock)
        {
            if (targetPluginId == CorePlugin.Id) return CheckActing(actingPluginId, requiredPermissions);
            if (!_plugins.ContainsKey(targetPluginId)) return $"Module '{targetPluginId}' is not installed";
            var (status, message) = _status.GetValueOrDefault(targetPluginId, (PluginStatus.Invalid, "unknown"));
            if (status != PluginStatus.Active && status != PluginStatus.PermissionsPending)
                return $"Module '{_plugins[targetPluginId].Manifest.Name}' is not active: {message}";
            var granted = _state[targetPluginId].GrantedPermissions;
            var missing = requiredPermissions.Where(p => !granted.Contains(p)).ToList();
            if (missing.Count > 0) return $"Module '{_plugins[targetPluginId].Manifest.Name}' has not been granted: {string.Join(", ", missing)}";
            return CheckActing(actingPluginId, requiredPermissions);
        }
    }

    /// <summary>A plugin invoking another plugin's action must itself hold the permissions that action needs.</summary>
    private string? CheckActing(string? actingPluginId, IReadOnlyList<string> requiredPermissions)
    {
        if (actingPluginId is null || actingPluginId == CorePlugin.Id) return null;
        if (!_state.TryGetValue(actingPluginId, out var acting)) return $"Unknown calling module '{actingPluginId}'";
        var missing = requiredPermissions.Where(p => !acting.GrantedPermissions.Contains(p)).ToList();
        return missing.Count > 0 ? $"Calling module '{actingPluginId}' lacks: {string.Join(", ", missing)}" : null;
    }

    public bool IsEnabled(string pluginId)
    {
        if (pluginId == CorePlugin.Id) return true;
        lock (_lock) return _status.TryGetValue(pluginId, out var s) && s.Status is PluginStatus.Active or PluginStatus.PermissionsPending;
    }

    public JsonObject GetConfiguration(string pluginId)
    {
        lock (_lock)
        {
            if (!_state.TryGetValue(pluginId, out var s) || !_plugins.TryGetValue(pluginId, out var p)) return new();
            var config = (JsonObject)s.Configuration.DeepClone();
            foreach (var spec in p.Manifest.Configuration.Where(c => c.Default is not null && config[c.Name] is null))
                config[spec.Name] = spec.Default!.DeepClone();
            return config;
        }
    }

    // ---- internals ---------------------------------------------------------------------------

    private void Rebuild()
    {
        _status.Clear();
        foreach (var id in TopologicalOrder())
        {
            var plugin = _plugins[id];
            var status = Evaluate(plugin);
            _status[id] = status;
            _engine.UnregisterPlugin(id);
            if (status.Status is PluginStatus.Active or PluginStatus.PermissionsPending or PluginStatus.Disabled)
                RegisterHandlers(plugin);
        }
    }

    private (PluginStatus Status, string Message) Evaluate(IPlugin plugin)
    {
        var m = plugin.Manifest;
        var state = _state.GetValueOrDefault(m.Id) ?? (_state[m.Id] = new PluginState { Enabled = false });
        var errors = m.Validate().ToList();
        if (errors.Count > 0) return (PluginStatus.Invalid, string.Join("; ", errors));
        if (!VersionRange.Parse(m.Compatibility.AgentApi).IsSatisfiedBy(SemanticVersion.Parse(AgentInfo.ApiVersion)))
            return (PluginStatus.Incompatible, $"Requires agent API {m.Compatibility.AgentApi}, this agent provides {AgentInfo.ApiVersion}");
        if (!m.Compatibility.Platforms.Contains("any") && !m.Compatibility.Platforms.Contains(_platform))
            return (PluginStatus.Incompatible, $"Supports {string.Join(", ", m.Compatibility.Platforms)}; running on {_platform}");
        foreach (var dep in m.Dependencies)
        {
            if (dep.Id == CorePlugin.Id) continue;
            if (!_plugins.TryGetValue(dep.Id, out var target)) return (PluginStatus.MissingDependency, $"Requires '{dep.Id}' which is not installed");
            if (!VersionRange.Parse(dep.Version).IsSatisfiedBy(target.Manifest.SemVer))
                return (PluginStatus.MissingDependency, $"Requires '{dep.Id}' {dep.Version}, installed {target.Manifest.Version}");
            if (_status.GetValueOrDefault(dep.Id).Item1 is not (PluginStatus.Active or PluginStatus.PermissionsPending))
                return (PluginStatus.MissingDependency, $"Dependency '{dep.Id}' is not active");
        }
        if (!state.Enabled) return (PluginStatus.Disabled, "Disabled by the user");
        var pending = m.Permissions.Except(state.GrantedPermissions).ToList();
        return pending.Count > 0
            ? (PluginStatus.PermissionsPending, "Waiting for permission approval: " + string.Join(", ", pending))
            : (PluginStatus.Active, "Active");
    }

    private void RegisterHandlers(IPlugin plugin)
    {
        var m = plugin.Manifest;
        foreach (var handler in plugin.CreateHandlers())
        {
            var d = handler.Descriptor;
            if (!m.Capabilities.Contains(d.Type)) { _log.LogWarning("{Plugin} handler {Type} not declared in capabilities; ignored", m.Id, d.Type); continue; }
            var undeclared = d.RequiredPermissions.Except(m.Permissions).ToList();
            if (undeclared.Count > 0) { _log.LogWarning("{Plugin} handler {Type} needs undeclared permissions {P}; ignored", m.Id, d.Type, undeclared); continue; }
            try { _engine.Register(new BoundHandler(handler, d with { PluginId = m.Id })); }
            catch (InvalidOperationException ex) { _log.LogWarning("{Plugin}: {Error}", m.Id, ex.Message); }
        }
    }

    private List<string> TopologicalOrder()
    {
        var order = new List<string>();
        var visiting = new HashSet<string>();
        var done = new HashSet<string>();
        void Visit(string id)
        {
            if (done.Contains(id) || !_plugins.ContainsKey(id)) return;
            if (!visiting.Add(id)) return; // cycle: Evaluate will flag the dependency as not active
            foreach (var dep in _plugins[id].Manifest.Dependencies) Visit(dep.Id);
            visiting.Remove(id);
            done.Add(id);
            order.Add(id);
        }
        foreach (var id in _plugins.Keys.OrderBy(k => k)) Visit(id);
        return order;
    }

    private List<string> Dependents(string id) =>
        _plugins.Values.Where(p => p.Manifest.Dependencies.Any(d => d.Id == id)).Select(p => p.Manifest.Id).ToList();

    private List<string> ActiveDependents(string id) =>
        Dependents(id).Where(d => _state.TryGetValue(d, out var s) && s.Enabled).ToList();

    private PluginInfo Info(IPlugin p)
    {
        var state = _state.GetValueOrDefault(p.Manifest.Id) ?? new PluginState();
        var (status, message) = _status.GetValueOrDefault(p.Manifest.Id, (PluginStatus.Disabled, "Not initialized"));
        return new PluginInfo
        {
            Manifest = p.Manifest,
            Status = status,
            StatusMessage = message,
            Enabled = state.Enabled,
            BuiltIn = p.IsBuiltIn,
            GrantedPermissions = state.GrantedPermissions.ToList(),
            PendingPermissions = p.Manifest.Permissions.Except(state.GrantedPermissions).ToList(),
            Dependents = Dependents(p.Manifest.Id),
            Configuration = GetConfiguration(p.Manifest.Id),
        };
    }

    private IPlugin Require(string id) => _plugins.TryGetValue(id, out var p) ? p : throw new KeyNotFoundException($"Plugin '{id}' is not installed");

    private static void ValidateManifest(PluginManifest m)
    {
        var errors = m.Validate().ToList();
        if (errors.Count > 0) throw new ArgumentException($"Invalid manifest for '{m.Id}': {string.Join("; ", errors)}");
    }

    private void Persist() => _store.Save(_state);

    /// <summary>Wraps a handler so its descriptor is always stamped with the owning plugin id.</summary>
    private sealed class BoundHandler(IActionHandler inner, ActionTypeDescriptor descriptor) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor => descriptor;
        public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) => inner.EvaluateRisk(action, dispatcher);
        public IEnumerable<string> Validate(ActionDefinition action) => inner.Validate(action);
        // Without this, a module's own confirmation text ("Attivare l'ambiente …?") was replaced by the generic one.
        public string? DescribeConfirmation(ActionDefinition action) => inner.DescribeConfirmation(action);
        public Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct) => inner.ExecuteAsync(context, ct);
    }
}
