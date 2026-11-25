using System.Diagnostics;
using System.Runtime;
using System.Text.Json.Nodes;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// Measured (never estimated) resource usage of the agent: working set, private bytes, managed heap, CPU, threads,
/// handles, its child processes (e.g. Piper) and any OTHER running instance of PC Control Center — two agents running
/// at once (scheduled task + manual start) double the RAM and fight over the port, the microphone and the wake word.
/// </summary>
public sealed class ProcessMetrics
{
    private readonly object _lock = new();
    private TimeSpan _lastCpu;
    private long _lastWall = Stopwatch.GetTimestamp();
    private double _cpuPercent;

    public JsonObject Snapshot()
    {
        using var self = Process.GetCurrentProcess();
        self.Refresh();
        double cpu;
        lock (_lock)
        {
            var now = Stopwatch.GetTimestamp();
            var wall = (now - _lastWall) / (double)Stopwatch.Frequency;
            var used = (self.TotalProcessorTime - _lastCpu).TotalSeconds;
            if (wall >= 0.5) { _cpuPercent = Math.Clamp(used / wall / Environment.ProcessorCount * 100, 0, 100); _lastWall = now; _lastCpu = self.TotalProcessorTime; }
            cpu = _cpuPercent;
        }
        var gc = GC.GetGCMemoryInfo();
        var children = Children(self.Id);
        var others = OtherInstances(self);
        var totalWs = self.WorkingSet64 + children.Sum(c => c.WorkingSet) + others.Sum(o => o.WorkingSet);
        return new JsonObject
        {
            ["agent"] = new JsonObject
            {
                ["pid"] = self.Id,
                ["workingSetMB"] = Mb(self.WorkingSet64),
                ["privateMB"] = Mb(self.PrivateMemorySize64),
                ["managedHeapMB"] = Mb(GC.GetTotalMemory(false)),
                ["gcCommittedMB"] = Mb(gc.TotalCommittedBytes),
                ["gcMode"] = GCSettings.IsServerGC ? "server" : "workstation",
                ["cpuPercent"] = Math.Round(cpu, 1),
                ["threads"] = self.Threads.Count,
                ["handles"] = OperatingSystem.IsWindows() ? self.HandleCount : null,
                ["uptimeMinutes"] = Math.Round((DateTime.Now - self.StartTime).TotalMinutes, 1),
            },
            ["children"] = new JsonArray(children.Select(c => (JsonNode)new JsonObject { ["pid"] = c.Pid, ["name"] = c.Name, ["workingSetMB"] = Mb(c.WorkingSet) }).ToArray()),
            ["otherInstances"] = new JsonArray(others.Select(c => (JsonNode)new JsonObject { ["pid"] = c.Pid, ["name"] = c.Name, ["workingSetMB"] = Mb(c.WorkingSet) }).ToArray()),
            ["duplicateAgent"] = others.Count > 0,
            ["totalWorkingSetMB"] = Mb(totalWs),
            ["processCount"] = 1 + children.Count + others.Count,
        };
    }

    private static double Mb(long bytes) => Math.Round(bytes / 1048576d, 1);

    private sealed record Proc(int Pid, string Name, long WorkingSet);

    private static List<Proc> OtherInstances(Process self)
    {
        var list = new List<Proc>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == self.Id) continue;
                    if (p.ProcessName.StartsWith("PcControlCenter", StringComparison.OrdinalIgnoreCase)) list.Add(new Proc(p.Id, p.ProcessName, p.WorkingSet64));
                }
                catch (Exception) { }
            }
        }
        return list;
    }

    private static List<Proc> Children(int parent)
    {
        var list = new List<Proc>();
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher($"SELECT ProcessId, Name, WorkingSetSize FROM Win32_Process WHERE ParentProcessId = {parent}");
            foreach (System.Management.ManagementObject o in searcher.Get())
            {
                using (o)
                    list.Add(new Proc(Convert.ToInt32(o["ProcessId"]), o["Name"]?.ToString() ?? "?", Convert.ToInt64(o["WorkingSetSize"] ?? 0L)));
            }
        }
        catch (Exception) { }
        return list;
    }
}
