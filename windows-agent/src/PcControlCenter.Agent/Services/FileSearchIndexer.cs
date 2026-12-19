using PcControlCenter.Core.FileSearch;

namespace PcControlCenter.Agent.Services;

/// <summary>Keeps the file search index of the authorised folders up to date in the background (low priority work, incremental).</summary>
public sealed class FileSearchIndexer(FileSearchService service) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => service.RunAsync(stoppingToken);
}
