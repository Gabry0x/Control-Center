using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Versioning;

namespace PcControlCenter.Core.Plugins;

public sealed record PluginDependency(string Id, string? Version = null);

public sealed record PluginCompatibility
{
    public string AgentApi { get; init; } = ">=1.0.0 <2.0.0";
    public IReadOnlyList<string> Platforms { get; init; } = new[] { "any" };
}

/// <summary>Plugin manifest (shared/Contracts/plugin-manifest.schema.json).</summary>
public sealed partial record PluginManifest
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public required string Version { get; init; }
    public required string Author { get; init; }
    public string Icon { get; init; } = "extension";
    public IReadOnlyList<string> Permissions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<PluginDependency> Dependencies { get; init; } = Array.Empty<PluginDependency>();
    public IReadOnlyList<string> Capabilities { get; init; } = Array.Empty<string>();
    public PluginCompatibility Compatibility { get; init; } = new();
    public IReadOnlyList<ParameterSpec> Configuration { get; init; } = Array.Empty<ParameterSpec>();

    [JsonIgnore] public SemanticVersion SemVer => SemanticVersion.Parse(Version);

    [GeneratedRegex(@"^[a-z][a-z0-9]*(\.[a-z0-9_-]+)+$")]
    private static partial Regex IdPattern();

    public IEnumerable<string> Validate()
    {
        if (!IdPattern().IsMatch(Id ?? "")) yield return $"Invalid plugin id '{Id}' (expected reverse-domain, e.g. com.example.tool)";
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 60) yield return "Name is required (max 60 characters)";
        if (!SemanticVersion.TryParse(Version, out _)) yield return $"Version '{Version}' is not a semantic version";
        if (string.IsNullOrWhiteSpace(Author)) yield return "Author is required";
        string? rangeError = null;
        try { VersionRange.Parse(Compatibility.AgentApi); foreach (var d in Dependencies) VersionRange.Parse(d.Version); }
        catch (FormatException ex) { rangeError = ex.Message; }
        if (rangeError is not null) yield return rangeError;
        foreach (var p in Permissions.Where(p => !Security.Permissions.Descriptions.ContainsKey(p)))
            yield return $"Unknown permission '{p}'";
    }
}

public interface IPlugin
{
    PluginManifest Manifest { get; }
    bool IsBuiltIn => true;
    IEnumerable<IActionHandler> CreateHandlers();
}

[JsonConverter(typeof(JsonStringEnumConverter<PluginStatus>))]
public enum PluginStatus { Active, Disabled, PermissionsPending, MissingDependency, Incompatible, Invalid }

public sealed record PluginInfo
{
    public required PluginManifest Manifest { get; init; }
    public required PluginStatus Status { get; init; }
    public string StatusMessage { get; init; } = "";
    public bool Enabled { get; init; }
    public bool BuiltIn { get; init; }
    public IReadOnlyList<string> GrantedPermissions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> PendingPermissions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Dependents { get; init; } = Array.Empty<string>();
    public System.Text.Json.Nodes.JsonObject Configuration { get; init; } = new();
}

public static class AgentInfo
{
    public const string ApiVersion = "1.0.0";

    public static string CurrentPlatform =>
        OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
}
