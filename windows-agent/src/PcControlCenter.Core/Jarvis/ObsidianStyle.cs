using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Aurora's look for the Obsidian graph of the memory folder: a CSS snippet (dark sky, glowing nodes) and graph settings
/// (one colour per area, forces, sizes) written in the vault's ".obsidian" folder. Only files of Obsidian are touched,
/// never the notes. What the user already changed is kept, the files that existed are backed up, and it is done once:
/// later changes of the user stay. No AI, no tokens.
/// </summary>
public static class ObsidianStyle
{
    /// <summary>Written when the style is applied; deleting it applies the style again.</summary>
    public const string Marker = "aurora-stile.json";
    public const string Snippet = "aurora";
    public const string BackupSuffix = ".prima-di-aurora";
    private const int Version = 1;
    private static readonly object Lock = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>
    /// Applies the style when the folder was opened in Obsidian (it has ".obsidian") and Obsidian is closed: while open it
    /// writes its settings from memory and would undo the change. True when something was applied now.
    /// </summary>
    public static bool Apply(string folder, Func<bool>? obsidianOpen = null)
    {
        lock (Lock)
        {
            try
            {
                var dir = Path.Combine(folder, ".obsidian");
                var marker = Path.Combine(dir, Marker);
                if (!Directory.Exists(dir) || File.Exists(marker) || (obsidianOpen ?? IsObsidianOpen)()) return false;

                // Both files are read before anything is written: a file that is not valid JSON leaves everything as it is.
                if (Read(Path.Combine(dir, "graph.json")) is not { } graph || Read(Path.Combine(dir, "appearance.json")) is not { } appearance)
                    return false;

                var snippets = Path.Combine(dir, "snippets");
                Directory.CreateDirectory(snippets);
                var css = Path.Combine(snippets, Snippet + ".css");
                if (!File.Exists(css)) File.WriteAllText(css, Css);
                Save(Path.Combine(dir, "graph.json"), graph, MergeGraph);
                Save(Path.Combine(dir, "appearance.json"), appearance, MergeAppearance);
                File.WriteAllText(marker, new JsonObject { ["version"] = Version }.ToJsonString(Json));
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                return false; // tried again at the next reading of the memory
            }
        }
    }

    private static bool IsObsidianOpen()
    {
        var found = Process.GetProcessesByName("Obsidian");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>The file's object; empty when there is no file, null when it cannot be read as an object.</summary>
    private static JsonObject? Read(string path)
    {
        if (!File.Exists(path)) return new JsonObject();
        try { return JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static void Save(string path, JsonObject settings, Action<JsonObject> merge)
    {
        var before = settings.ToJsonString();
        merge(settings);
        if (settings.ToJsonString() == before) return;
        var backup = path[..^".json".Length] + BackupSuffix + ".json";
        if (File.Exists(path) && !File.Exists(backup)) File.Copy(path, backup);
        File.WriteAllText(path + ".tmp", settings.ToJsonString(Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>Colour of each area (the app's palette); notes of the main folder keep the violet of the snippet.</summary>
    private static readonly (string Query, int Rgb)[] Groups =
    {
        ("file:profilo", 0xF8FAFC),
        ("path:\"personale/\"", 0xF472B6),
        ("path:\"universita/\"", 0x22D3EE),
        ("path:\"progetti/\"", 0x4ADE80),
        ("path:\"preferenze/\"", 0xFBBF24),
        ("path:\"routine/\"", 0x60A5FA),
        ("path:\"conversazioni/\"", 0x788196),
    };

    /// <summary>Files of Aurora that are not memory: log, archive, reports of background research.</summary>
    private const string Hidden = "-path:\"sistema/\" -path:\"archivio/\" -path:\"ricerche/\"";

    private static void MergeGraph(JsonObject g)
    {
        // A value still at Obsidian's default was not chosen by the user (Obsidian writes all of them).
        void Set(string key, JsonNode value, double obsidianDefault)
        {
            if (g[key] is null || g[key] is JsonValue v && v.TryGetValue(out double now) && Math.Abs(now - obsidianDefault) < 1e-6)
                g[key] = value;
        }
        Set("centerStrength", 0.45, 0.518713248970312);
        Set("repelStrength", 12.0, 10);
        Set("linkStrength", 0.8, 1);
        Set("linkDistance", 140, 250);
        Set("nodeSizeMultiplier", 1.35, 1);
        Set("lineSizeMultiplier", 0.8, 1);
        Set("textFadeMultiplier", -0.6, 0);
        Set("scale", 0.55, 1);
        if (g["search"] is null || g["search"] is JsonValue s && s.TryGetValue(out string? q) && q.Length == 0) g["search"] = Hidden;

        if (g["colorGroups"] is null) g["colorGroups"] = new JsonArray();
        if (g["colorGroups"] is not JsonArray groups) return;
        var taken = groups.Select(x => (x as JsonObject)?["query"]?.ToString()).ToHashSet();
        foreach (var (query, rgb) in Groups) // after the user's groups: in Obsidian the first one that matches wins
            if (!taken.Contains(query))
                groups.Add(new JsonObject { ["query"] = query, ["color"] = new JsonObject { ["a"] = 1, ["rgb"] = rgb } });
    }

    private static void MergeAppearance(JsonObject a)
    {
        if (a["theme"] is null) a["theme"] = "obsidian"; // dark
        if (a["accentColor"] is null || a["accentColor"]!.ToString().Length == 0) a["accentColor"] = "#8555F2";
        if (a["enabledCssSnippets"] is null) a["enabledCssSnippets"] = new JsonArray();
        if (a["enabledCssSnippets"] is JsonArray on && !on.Any(x => x?.ToString() == Snippet)) on.Add(Snippet);
    }

    internal const string Css = """
        /* Aurora: stile del grafo. Lo ha scritto PC Control Center; puoi modificarlo o spegnerlo in
           Impostazioni > Aspetto > Frammenti CSS, resta come lo lasci. */

        /* Colori di nodi, linee e nomi (Obsidian li legge da queste classi). */
        .graph-view.color-fill { color: #A78BFA; }
        .graph-view.color-fill-focused { color: #67E8F9; }
        .graph-view.color-fill-unresolved { color: #4B5270; }
        .graph-view.color-fill-tag { color: #4ADE80; }
        .graph-view.color-fill-attachment { color: #F472B6; }
        .graph-view.color-fill-highlight { color: #22D3EE; }
        .graph-view.color-line { color: #3A4170; }
        .graph-view.color-line-highlight { color: #22D3EE; }
        .graph-view.color-circle { color: #67E8F9; }
        .graph-view.color-arrow { color: #8555F2; }
        .graph-view.color-text { color: #E6E9F5; }

        /* Cielo scuro con le velature di Aurora */
        .workspace-leaf-content[data-type="graph"],
        .workspace-leaf-content[data-type="localgraph"] {
          background:
            radial-gradient(ellipse 60% 45% at 22% 18%, rgba(133, 85, 242, .22), transparent 70%),
            radial-gradient(ellipse 55% 45% at 82% 80%, rgba(34, 211, 238, .15), transparent 70%),
            radial-gradient(ellipse 45% 35% at 78% 14%, rgba(244, 114, 182, .09), transparent 70%),
            #04050A;
        }

        /* Alone luminoso attorno a nodi, linee e nomi. Se il grafo va a scatti, togli la riga "filter". */
        .workspace-leaf-content[data-type="graph"] .view-content,
        .workspace-leaf-content[data-type="localgraph"] .view-content {
          background: transparent;
          filter: drop-shadow(0 0 4px rgba(167, 139, 250, .9)) drop-shadow(0 0 14px rgba(34, 211, 238, .5));
        }

        /* Pannello delle impostazioni del grafo */
        .theme-dark .graph-controls {
          background: rgba(16, 19, 31, .88);
          border: 1px solid #2B3049;
          border-radius: 16px;
        }
        """;
}
