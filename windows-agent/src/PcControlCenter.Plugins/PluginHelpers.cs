global using System.Text.Json.Nodes;
global using PcControlCenter.Core.Actions;
global using PcControlCenter.Core.Platform;
global using PcControlCenter.Core.Plugins;
global using P = PcControlCenter.Core.Security.Permissions;

namespace PcControlCenter.Plugins;

internal static class Builtin
{
    public const string Author = "PC Control Center";

    public static PluginManifest Manifest(string id, string name, string description, string icon, string[] permissions, IEnumerable<IActionHandler> handlers,
        string[]? platforms = null, ParameterSpec[]? configuration = null) => new()
    {
        Id = id,
        Name = name,
        Description = description,
        Version = "1.0.0",
        Author = Author,
        Icon = icon,
        Permissions = permissions,
        Capabilities = handlers.Select(h => h.Descriptor.Type).ToList(),
        Compatibility = new PluginCompatibility { AgentApi = ">=1.0.0 <2.0.0", Platforms = platforms ?? new[] { "windows" } },
        Configuration = configuration ?? Array.Empty<ParameterSpec>(),
    };

    public static ParameterSpec Str(string name, string description, bool required = true, int maxLength = 260) =>
        new() { Name = name, Kind = ParameterKind.String, Required = required, Description = description, MaxLength = maxLength };
}

/// <summary>Base class: handlers are created once and the manifest is derived from them.</summary>
public abstract class BuiltinPlugin : IPlugin
{
    private IReadOnlyList<IActionHandler>? _handlers;
    private PluginManifest? _manifest;

    protected abstract string Id { get; }
    protected abstract string Name { get; }
    protected abstract string Description { get; }
    protected abstract string Icon { get; }
    protected abstract string[] RequestedPermissions { get; }
    protected virtual string[] Platforms => new[] { "windows" };
    protected virtual ParameterSpec[] Configuration => Array.Empty<ParameterSpec>();
    protected abstract IEnumerable<IActionHandler> Build();

    private IReadOnlyList<IActionHandler> Handlers => _handlers ??= Build().ToList();
    public PluginManifest Manifest => _manifest ??= Builtin.Manifest(Id, Name, Description, Icon, RequestedPermissions, Handlers, Platforms, Configuration);
    public IEnumerable<IActionHandler> CreateHandlers() => Handlers;
}
