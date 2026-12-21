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

namespace PcControlCenter.Tests;

public class JarvisSettingsEndpointTests
{
    [Fact]
    public async Task Gemini_is_the_default_and_a_custom_endpoint_can_be_set()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcc-jarvis-api-" + Guid.NewGuid().ToString("N"));
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(new JarvisSettingsStore(dir));
        builder.Services.AddSingleton<JarvisAssistant>(_ => throw new InvalidOperationException("Not used in this test."));
        builder.Services.AddSingleton<JarvisMemory>();
        builder.Services.AddSingleton(AuroraPhrases.InMemory());
        builder.Services.AddSingleton<JarvisConfirmations>();
        builder.Services.AddSingleton<JarvisDiagnostics>();
        builder.Services.AddSingleton<ProcessMetrics>();
        builder.Services.AddSingleton<EdgeVoiceService>();
        builder.Services.AddSingleton<HardwareHub>(_ => throw new InvalidOperationException("Not used in this test."));
        builder.Services.AddSingleton(new OpenAiCompatibleClient(() => LlmSettings.Default));
        var chatGptAccount = new PcControlCenter.Plugins.ChatGpt.ChatGptAccount(new PcControlCenter.Plugins.SmartHome.InMemorySecretVault(), new NoShell());
        builder.Services.AddSingleton(chatGptAccount);
        builder.Services.AddSingleton(new ChatGptClient(chatGptAccount, () => new ChatGptOptions(true)));
        builder.Services.AddSingleton<PcControlCenter.Core.Actions.ActionEngine>(_ => throw new InvalidOperationException("Not used in this test."));
        await using var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        JarvisEndpoints.Map(app.MapGroup("/api"));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            var initial = await client.GetFromJsonAsync<JsonObject>("/api/jarvis/settings");
            Assert.Equal("gemini", initial!["provider"]!.GetValue<string>());
            Assert.Equal(LlmSettings.GeminiBaseUrl, initial["baseUrl"]!.GetValue<string>());
            Assert.False(initial["hasApiKey"]!.GetValue<bool>());
            Assert.True(initial["chatGptFirst"]!.GetValue<bool>());
            Assert.Equal("strict", initial["sensitiveLevel"]!.GetValue<string>());
            // ChatGPT: not signed in, and its state never carries a token.
            var gpt = await client.GetFromJsonAsync<JsonObject>("/api/jarvis/chatgpt");
            Assert.False(gpt!["connected"]!.GetValue<bool>());
            Assert.DoesNotContain("token", gpt.ToJsonString(), StringComparison.OrdinalIgnoreCase);

            // The user's phrases: the whole list goes and comes back; a wrong one is refused with the reason.
            using var phrases = await client.PutAsJsonAsync("/api/jarvis/phrases", new { phrases = new[] { new { id = "notte", phrases = new[] { "buonanotte" }, action = "shutdown", delaySeconds = 30 } } });
            Assert.Equal(HttpStatusCode.OK, phrases.StatusCode);
            var listed = await client.GetFromJsonAsync<JsonObject>("/api/jarvis/phrases");
            Assert.Equal("buonanotte", listed!["phrases"]![0]!["phrases"]![0]!.GetValue<string>());
            Assert.Contains("shutdown", listed["actions"]!.ToJsonString());
            using var wrong = await client.PutAsJsonAsync("/api/jarvis/phrases", new { phrases = new[] { new { id = "x", phrases = new[] { "Aurora" }, action = "shutdown" } } });
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

            using var custom = await client.PutAsJsonAsync("/api/jarvis/settings", new { provider = "custom", baseUrl = "http://localhost:1234/v1", model = "qwen3-8b", reasoningEffort = "" });
            Assert.Equal(HttpStatusCode.OK, custom.StatusCode);
            var saved = new JarvisSettingsStore(dir).Options;
            Assert.Equal("http://localhost:1234/v1", saved.BaseUrl);
            Assert.Equal("", saved.ReasoningEffort);

            // Back to the Gemini preset: the official endpoint is restored whatever baseUrl the client sends.
            using var gemini = await client.PutAsJsonAsync("/api/jarvis/settings", new { provider = "gemini", baseUrl = "http://evil.example/v1", model = "gemini-flash-latest", apiKey = "AIza-test" });
            Assert.Equal(HttpStatusCode.OK, gemini.StatusCode);
            var body = await gemini.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal(LlmSettings.GeminiBaseUrl, body!["baseUrl"]!.GetValue<string>());
            Assert.DoesNotContain("AIza-test", body.ToJsonString()); // the key is never sent back

            using var invalid = await client.PutAsJsonAsync("/api/jarvis/settings", new { reasoningEffort = "max" });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

            // OpenAI backup: one key of the user's own, stored like the Gemini key and never sent back.
            using var list = await client.PutAsJsonAsync("/api/jarvis/settings", new { openAiKey = "sk-one\nsk-two" });
            Assert.Equal(HttpStatusCode.BadRequest, list.StatusCode);
            using var backup = await client.PutAsJsonAsync("/api/jarvis/settings", new { openAiKey = "sk-user-test", openAiModel = "gpt-5-nano", backupProvider = "openai" });
            var withBackup = await backup.Content.ReadFromJsonAsync<JsonObject>();
            Assert.True(withBackup!["hasOpenAiKey"]!.GetValue<bool>());
            Assert.Equal("gpt-5-nano", withBackup["openAiModel"]!.GetValue<string>());
            Assert.DoesNotContain("sk-user-test", withBackup.ToJsonString());
            var llm = new JarvisSettingsStore(dir).Llm();
            Assert.Equal(LlmSettings.OpenAiBaseUrl, llm.Backup!.BaseUrl);
            Assert.Equal("gpt-5-nano", llm.Backup.Model);
            using var off = await client.PutAsJsonAsync("/api/jarvis/settings", new { openAiBackup = false });
            Assert.Null(new JarvisSettingsStore(dir).Llm().Backup);
            using var cleared = await client.PutAsJsonAsync("/api/jarvis/settings", new { openAiBackup = true, clearOpenAiKey = true });
            Assert.False((await cleared.Content.ReadFromJsonAsync<JsonObject>())!["hasOpenAiKey"]!.GetValue<bool>());

            // FreeLLMAPI as the backup, with its unified key.
            using var free = await client.PutAsJsonAsync("/api/jarvis/settings", new { backupProvider = "freellmapi", freeLlmApiKey = "freellmapi-user-test" });
            Assert.True((await free.Content.ReadFromJsonAsync<JsonObject>())!["hasFreeLlmApiKey"]!.GetValue<bool>());
            var freeBackup = new JarvisSettingsStore(dir).Llm().Backup!;
            Assert.Equal(LlmSettings.FreeLlmApiBaseUrl, freeBackup.BaseUrl);
            Assert.Equal("auto", freeBackup.Model);
            Assert.Equal("freellmapi-user-test", freeBackup.ApiKey);

            // FreeLLMAPI as the main engine: its local address is set when switching to it; no backup on top of it.
            using var main = await client.PutAsJsonAsync("/api/jarvis/settings", new { provider = "freellmapi", model = "auto", apiKey = "freellmapi-user-test" });
            var mainBody = await main.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal(LlmSettings.FreeLlmApiBaseUrl, mainBody!["baseUrl"]!.GetValue<string>());
            Assert.Null(new JarvisSettingsStore(dir).Llm().Backup);
        }
        finally
        {
            await app.StopAsync();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void FreeLLMAPI_docker_address_from_2_8_2_moves_to_the_desktop_app()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcc-jarvis-port-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "jarvis.json"), """{ "provider": "freellmapi", "baseUrl": "http://localhost:3001/v1", "model": "auto", "freeLlmApiUrl": "http://localhost:3001/v1" }""");
            var o = new JarvisSettingsStore(dir).Options;
            Assert.Equal("http://127.0.0.1:31415/v1", o.BaseUrl);
            Assert.Equal("http://127.0.0.1:31415/v1", o.FreeLlmApiUrl);
            Assert.Equal("freellmapi", o.BackupProvider); // default backup when no OpenAI key was saved
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Settings_of_the_old_FreeLLMAPI_jarvis_are_moved_to_gemini()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcc-jarvis-old-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "jarvis.json"), """{ "enabled": true, "baseUrl": "http://localhost:3001/v1", "model": "auto", "localIntents": false, "voiceEnabled": true }""");
            File.WriteAllBytes(Path.Combine(dir, "jarvis-key.bin"), new byte[] { 1, 2, 3 });
            var store = new JarvisSettingsStore(dir);
            Assert.Equal(LlmSettings.GeminiBaseUrl, store.Options.BaseUrl);
            Assert.Equal("gemini-flash-latest", store.Options.Model);
            Assert.False(store.Options.LocalIntents);
            Assert.False(store.HasApiKey);
            Assert.False(File.Exists(Path.Combine(dir, "jarvis-key.bin")));
            Assert.Contains("\"Provider\"", File.ReadAllText(Path.Combine(dir, "jarvis.json")), StringComparison.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class NoShell : PcControlCenter.Core.Platform.IShellOpener { public void Open(string target) { } }
}
