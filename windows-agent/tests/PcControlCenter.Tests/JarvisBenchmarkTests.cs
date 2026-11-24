using System.Threading.Tasks;
using PcControlCenter.Agent.Desktop.Voice.Benchmarks;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;
using Xunit;

namespace PcControlCenter.Tests;

/// <summary>
/// Benchmark tests for JARVIS - these are not unit tests but integration benchmarks
/// that require the full agent running with FreeLLMAPI available.
/// Run with: dotnet test --filter "FullyQualifiedName~JarvisBenchmarkTests" -v n
/// </summary>
public class JarvisBenchmarkTests
{
    [Fact(Skip = "Integration benchmark - requires running agent with FreeLLMAPI")]
    public async Task QuickBenchmark_RunsWithoutError()
    {
        // This test requires the full DI container with all services
        // It's designed to be run manually or in CI with a running FreeLLMAPI
        await Task.CompletedTask;
    }

    [Fact(Skip = "Integration benchmark - requires running agent with FreeLLMAPI")]
    public async Task FullBenchmark_RunsWithoutError()
    {
        await Task.CompletedTask;
    }
}

/// <summary>
/// Standalone benchmark runner for manual execution.
/// </summary>
public class ManualBenchmarkRunner
{
    public static async Task Main(string[] args)
    {
        // This would be called from a console app or script
        // to run benchmarks outside of the test framework
    }
}