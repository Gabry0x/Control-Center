using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Actions;

/// <summary>Decides whether a plugin's handler may run. Implemented by the PluginManager.</summary>
public interface IActionGate
{
    /// <summary>Returns null if allowed, otherwise the reason. actingPluginId is the plugin requesting a nested action, if any.</summary>
    string? Check(string targetPluginId, IReadOnlyList<string> requiredPermissions, string? actingPluginId);
    bool IsEnabled(string pluginId);
    JsonObject GetConfiguration(string pluginId);
}

public sealed class AllowAllGate : IActionGate
{
    public string? Check(string targetPluginId, IReadOnlyList<string> requiredPermissions, string? actingPluginId) => null;
    public bool IsEnabled(string pluginId) => true;
    public JsonObject GetConfiguration(string pluginId) => new();
}
