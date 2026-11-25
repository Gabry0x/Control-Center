using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using PcControlCenter.Agent.Api;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;
#if WINDOWS_DESKTOP
using PcControlCenter.Agent.Desktop.Voice.Benchmarks;
#endif

namespace PcControlCenter.Tests;

public class JarvisSettingsEndpointTests
{
    [Fact]
    public async Task Kokoro_provider_is_saved_and_unknown_provider_is_rejected()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcc-jarvis-api-" + Guid.NewGuid().ToString("N"));
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(new JarvisSettingsStore(dir));
        builder.Services.AddSingleton<IJarvisVoice, NoJarvisVoice>();
        builder.Services.AddSingleton<JarvisAssistant>(_ => throw new InvalidOperationException("Not used in this test."));
        builder.Services.AddSingleton<JarvisMemory>();
        builder.Services.AddSingleton<JarvisConfirmations>();
        builder.Services.AddSingleton<JarvisDiagnostics>();
        builder.Services.AddSingleton<ProcessMetrics>();
        builder.Services.AddSingleton<HardwareHub>(_ => throw new InvalidOperationException("Not used in this test."));
        builder.Services.AddSingleton(new OpenAiCompatibleClient(() => LlmSettings.Default));
        builder.Services.AddSingleton<PcControlCenter.Core.Actions.ActionEngine>(_ => throw new InvalidOperationException("Not used in this test."));
#if WINDOWS_DESKTOP
        builder.Services.AddSingleton<JarvisBenchmark>(_ => throw new InvalidOperationException("Not used in this test."));
#endif
        await using var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        JarvisEndpoints.Map(app.MapGroup("/api"));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var response = await client.PutAsJsonAsync("/api/jarvis/settings", new { ttsProvider = "kokoro" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("kokoro", (await response.Content.ReadFromJsonAsync<JsonObject>())!["ttsProvider"]!.GetValue<string>());
            Assert.Equal("kokoro", new JarvisSettingsStore(dir).Options.TtsProvider);

            using var invalid = await client.PutAsJsonAsync("/api/jarvis/settings", new { ttsProvider = "invalid" });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal("kokoro", new JarvisSettingsStore(dir).Options.TtsProvider);
        }
        finally
        {
            await app.StopAsync();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
