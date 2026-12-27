using PcControlCenter.Core.Platform;

namespace PcControlCenter.Core.Planning;

public sealed record EnvApp(string Name, string Why);
public sealed record EnvFile(long Id, string Name);

/// <summary>What preparing the PC would do: shown and read aloud before anything happens.</summary>
public sealed record EnvironmentPlan(List<EnvApp> Open, List<EnvFile> Files, List<EnvApp> Close, List<EnvApp> Keep);

/// <summary>Decides which apps a piece of work needs and which open ones are in the way. Pure.</summary>
public static class WorkEnvironment
{
    /// <summary>Never touched: Windows itself, Aurora, the engines it uses, browsers (research) and terminals (running jobs).</summary>
    private static readonly HashSet<string> Untouchable = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "systemsettings", "textinputhost", "applicationframehost", "shellexperiencehost", "searchhost", "searchapp",
        "startmenuexperiencehost", "lockapp", "pccontrolcenter.agent", "pccontrolcenter", "ollama", "ollama app", "docker desktop", "strata",
        "windowsterminal", "cmd", "powershell", "pwsh", "conhost", "nvidia overlay", "nvidia share", "rundll32", "dwm", "taskmgr",
    };

    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "firefox", "brave", "opera" };

    public static readonly IReadOnlyDictionary<string, string> AppByExtension = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".docx"] = "word", [".doc"] = "word", [".rtf"] = "word", [".odt"] = "word",
        [".xlsx"] = "excel", [".xls"] = "excel", [".csv"] = "excel",
        [".pptx"] = "powerpoint", [".ppt"] = "powerpoint",
    };

    private static readonly IReadOnlyDictionary<string, string> Processes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["word"] = "winword", ["powerpoint"] = "powerpnt", ["vscode"] = "code", ["visual studio code"] = "code", ["google chrome"] = "chrome",
        ["edge"] = "msedge", ["microsoft edge"] = "msedge", ["blocco note"] = "notepad", ["calcolatrice"] = "calculatorapp",
    };

    public static string ProcessOf(string app) => Processes.GetValueOrDefault(app.Trim(), app.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase));

    private static bool Same(string app, string process)
    {
        var a = ProcessOf(app);
        return a.Equals(process, StringComparison.OrdinalIgnoreCase) || (a.Length >= 4 && process.Contains(a, StringComparison.OrdinalIgnoreCase));
    }

    public static EnvironmentPlan Decide(IReadOnlyList<WindowInfo> windows, IReadOnlyList<string> apps, IReadOnlyList<PlanMaterial> materials,
        IReadOnlyList<string> alwaysKeep, IReadOnlyList<string> keepNow, IReadOnlyList<string> closeNow)
    {
        var files = materials.Where(m => m.FileId is not null).Take(6).Select(m => new EnvFile(m.FileId!.Value, m.Name)).ToList();
        var wanted = apps.Concat(files.Select(f => AppByExtension.GetValueOrDefault(Path.GetExtension(f.Name), "")))
            .Where(a => a.Length > 0 && !closeNow.Any(c => Same(c, ProcessOf(a)))).DistinctBy(ProcessOf, StringComparer.OrdinalIgnoreCase).ToList();
        var running = windows.Select(w => w.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var open = wanted.Where(a => !running.Any(p => Same(a, p))).Select(a => new EnvApp(a, "serve")).ToList();
        var close = new List<EnvApp>();
        var keep = new List<EnvApp>();
        foreach (var process in running)
        {
            if (Untouchable.Contains(process)) continue;
            if (closeNow.Any(c => Same(c, process))) { close.Add(new EnvApp(process, "l'hai chiesto tu")); continue; }
            if (wanted.Any(a => Same(a, process))) keep.Add(new EnvApp(process, "serve"));
            else if (keepNow.Any(k => Same(k, process))) keep.Add(new EnvApp(process, "l'hai chiesto tu"));
            else if (alwaysKeep.Any(k => Same(k, process))) keep.Add(new EnvApp(process, "lo tieni sempre"));
            else if (Browsers.Contains(process)) keep.Add(new EnvApp(process, "per le ricerche"));
            else close.Add(new EnvApp(process, "non serve"));
        }
        return new EnvironmentPlan(open, files, close, keep);
    }
}
