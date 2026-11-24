using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Plugins;

public sealed class PluginState
{
    public bool Enabled { get; set; } = true;
    public List<string> GrantedPermissions { get; set; } = new();
    public JsonObject Configuration { get; set; } = new();
    public string? InstalledVersion { get; set; }
}

public interface IPluginStateStore
{
    Dictionary<string, PluginState> Load();
    void Save(IReadOnlyDictionary<string, PluginState> states);
    IEnumerable<string> LoadPackages();
    void SavePackage(string pluginId, string json);
    void DeletePackage(string pluginId);
}

public sealed class InMemoryPluginStateStore : IPluginStateStore
{
    public Dictionary<string, PluginState> States { get; private set; } = new();
    public Dictionary<string, string> Packages { get; } = new();
    public Dictionary<string, PluginState> Load() => States.ToDictionary(kv => kv.Key, kv => kv.Value);
    public void Save(IReadOnlyDictionary<string, PluginState> states) => States = states.ToDictionary(kv => kv.Key, kv => kv.Value);
    public IEnumerable<string> LoadPackages() => Packages.Values.ToList();
    public void SavePackage(string pluginId, string json) => Packages[pluginId] = json;
    public void DeletePackage(string pluginId) => Packages.Remove(pluginId);
}

/// <summary>Stores plugin state in plugins.json and imported packages in a 'packages' folder.</summary>
public sealed class FilePluginStateStore : IPluginStateStore
{
    private readonly string _statePath;
    private readonly string _packagesDir;

    public FilePluginStateStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _statePath = Path.Combine(dataDirectory, "plugins.json");
        _packagesDir = Path.Combine(dataDirectory, "packages");
        Directory.CreateDirectory(_packagesDir);
    }

    public Dictionary<string, PluginState> Load() =>
        File.Exists(_statePath)
            ? JsonSerializer.Deserialize<Dictionary<string, PluginState>>(File.ReadAllText(_statePath), JsonOptions.Default) ?? new()
            : new();

    public void Save(IReadOnlyDictionary<string, PluginState> states)
    {
        var tmp = _statePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(states, JsonOptions.Indented));
        File.Move(tmp, _statePath, overwrite: true);
    }

    public IEnumerable<string> LoadPackages() => Directory.EnumerateFiles(_packagesDir, "*.json").Select(File.ReadAllText).ToList();
    public void SavePackage(string pluginId, string json) => File.WriteAllText(PackagePath(pluginId), json);
    public void DeletePackage(string pluginId) { var p = PackagePath(pluginId); if (File.Exists(p)) File.Delete(p); }

    private string PackagePath(string pluginId)
    {
        if (pluginId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || pluginId.Contains("..")) throw new ArgumentException("Invalid plugin id");
        return Path.Combine(_packagesDir, pluginId + ".json");
    }
}
