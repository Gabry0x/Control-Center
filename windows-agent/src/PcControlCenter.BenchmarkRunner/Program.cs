using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PcControlCenter.Agent.Desktop.Voice.Benchmarks;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.BenchmarkRunner;

/// <summary>
/// Standalone benchmark runner for JARVIS voice pipeline.
/// Run this to measure baseline performance before and after optimizations.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.WriteLine("========================================================");
        Console.WriteLine("  JARVIS Voice Pipeline Benchmark Runner");
        Console.WriteLine("========================================================\n");

        // Setup DI similar to the agent
        var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcControlCenter", "agent");
        Directory.CreateDirectory(dataDir);

        var services = new ServiceCollection();

        // Core services
        services.AddSingleton(new AgentOptions { DataDirectory = dataDir, AgentName = "ControlCenter" });
        services.AddSingleton(new SecuritySettingsStore(dataDir));
        services.AddSingleton<ISourcePolicy>(new DefaultSourcePolicy(new SecurityOptions()));
        services.AddSingleton<ConfirmationService>();
        services.AddSingleton<IAuditLog>(new JsonlAuditLog(Path.Combine(dataDir, "logs", "audit.jsonl")));
        services.AddSingleton<ActionEngine>();
        services.AddSingleton<IPluginStateStore>(new FilePluginStateStore(Path.Combine(dataDir, "plugins")));
        services.AddSingleton(sp =>
        {
            var pm = new PluginManager(sp.GetRequiredService<ActionEngine>(), sp.GetRequiredService<IPluginStateStore>(), sp.GetRequiredService<ILogger<PluginManager>>());
            // Note: No built-in plugins for benchmark runner
            pm.Initialize();
            return pm;
        });

        // JARVIS services
        var jarvisSettings = new JarvisSettingsStore(dataDir);
        services.AddSingleton(jarvisSettings);
        services.AddSingleton(new JarvisMemory(Path.Combine(dataDir, "jarvis", "memory.json")));
        services.AddSingleton<JarvisConfirmations>();
        services.AddSingleton<ILlmClient>(new OpenAiCompatibleClient(jarvisSettings.Llm));
        services.AddSingleton(sp =>
        {
            sp.GetRequiredService<PluginManager>(); // ensure plugins initialized
            return new JarvisAssistant(sp.GetRequiredService<ActionEngine>(), sp.GetRequiredService<ILlmClient>(),
                sp.GetRequiredService<JarvisMemory>(), sp.GetRequiredService<JarvisConfirmations>(),
                () => "BenchmarkPC");
        });
        services.AddSingleton<JarvisBenchmark>();

        // Logging
        services.AddLogging(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Information));

        var provider = services.BuildServiceProvider();

        // Get services
        var benchmark = provider.GetRequiredService<JarvisBenchmark>();
        var jarvis = provider.GetRequiredService<JarvisAssistant>();
        var settings = provider.GetRequiredService<JarvisSettingsStore>();

        Console.WriteLine($"Configuration:");
        Console.WriteLine($"  Data Directory: {dataDir}");
        Console.WriteLine($"  LLM Endpoint: {settings.Options.BaseUrl}");
        Console.WriteLine($"  LLM Model: {settings.Options.Model}");
        Console.WriteLine($"  Whisper Model: {settings.Options.WhisperModel}");
        Console.WriteLine($"  Voice Enabled: {settings.Options.VoiceEnabled}");
        Console.WriteLine($"  Wake Word Enabled: {settings.Options.WakeWordEnabled}");
        Console.WriteLine();

        // Check if quick or full benchmark requested
        var runFull = args.Contains("--full") || args.Contains("-f");
        var outputFile = args.FirstOrDefault(a => a.StartsWith("--output="))?.Split('=')[1]
            ?? Path.Combine(dataDir, $"jarvis-benchmark-{(runFull ? "full" : "quick")}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.json");

        Console.WriteLine($"Running {(runFull ? "FULL" : "QUICK")} benchmark...");
        Console.WriteLine($"Output: {outputFile}\n");

        BenchmarkReport report;
        try
        {
            if (runFull)
            {
                report = await benchmark.RunFullBenchmarkAsync();
            }
            else
            {
                report = await benchmark.RunQuickBenchmarkAsync();
            }

            // Save report
            report.SaveToFile(outputFile);

            Console.WriteLine("\n========================================================");
            Console.WriteLine("  BENCHMARK COMPLETE");
            Console.WriteLine("========================================================\n");
            Console.WriteLine(report.Summary);
            Console.WriteLine($"\nFull report saved to: {outputFile}");

            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"\n[ERROR] Benchmark failed: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return 1;
        }
    }
}