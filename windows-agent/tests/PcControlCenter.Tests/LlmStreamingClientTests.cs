using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

public class LlmStreamingClientTests
{
    [Fact]
    public async Task Model_unavailable_moves_to_next_model()
    {
        var models = new List<string>();
        var handler = new QueueHandler((request, _) =>
        {
            var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!;
            models.Add(body["model"]!.GetValue<string>());
            return Task.FromResult(models.Count == 1
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":{\"message\":\"unknown model\"}}") }
                : StreamResponse());
        });
        var client = new OpenAiCompatibleClient(() => new LlmSettings("http://localhost/v1", null, "first", new[] { "second" }, TimeSpan.FromSeconds(5)), handler);

        var chunks = await ReadAll(client.CompleteStreamAsync(Array.Empty<JsonObject>(), new JsonArray(), CancellationToken.None));

        Assert.Equal(new[] { "first", "second" }, models);
        Assert.Contains(chunks, c => c.ContentDelta == "ok");
    }

    [Fact]
    public async Task Retryable_server_error_retries_once_then_streams()
    {
        var requests = 0;
        var handler = new QueueHandler((_, _) => Task.FromResult(
            ++requests == 1
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("server error") }
                : StreamResponse()));
        var client = new OpenAiCompatibleClient(() => new LlmSettings("http://localhost/v1", null, "test", Array.Empty<string>(), TimeSpan.FromSeconds(5)), handler);

        var chunks = await ReadAll(client.CompleteStreamAsync(Array.Empty<JsonObject>(), new JsonArray(), CancellationToken.None));

        Assert.Equal(2, requests);
        Assert.Contains(chunks, c => c.ContentDelta == "ok");
    }

    [Fact]
    public async Task Rate_limit_honors_retry_after_then_retries()
    {
        var requests = 0;
        var handler = new QueueHandler((_, _) =>
        {
            requests++;
            if (requests > 1) return Task.FromResult(StreamResponse());
            var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("rate limited") };
            limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
            return Task.FromResult(limited);
        });
        var client = new OpenAiCompatibleClient(() => new LlmSettings("http://localhost/v1", null, "test", Array.Empty<string>(), TimeSpan.FromSeconds(5)), handler);

        var chunks = await ReadAll(client.CompleteStreamAsync(Array.Empty<JsonObject>(), new JsonArray(), CancellationToken.None));

        Assert.Equal(2, requests);
        Assert.Contains(chunks, c => c.ContentDelta == "ok");
    }
    [Fact]
    public async Task Caller_cancellation_is_not_retried_or_wrapped()
    {
        var requests = 0;
        var handler = new QueueHandler((_, ct) =>
        {
            requests++;
            throw new OperationCanceledException(ct);
        });
        var client = new OpenAiCompatibleClient(() => new LlmSettings("http://localhost/v1", null, "test", Array.Empty<string>(), TimeSpan.FromSeconds(5)), handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await ReadAll(client.CompleteStreamAsync(Array.Empty<JsonObject>(), new JsonArray(), cts.Token)));
        Assert.InRange(requests, 0, 1);
    }

    private static HttpResponseMessage StreamResponse() => new(HttpStatusCode.OK)
    {
        Content = new StringContent("data: {\"model\":\"test\",\"choices\":[{\"delta\":{\"content\":\"ok\"},\"finish_reason\":null}]}\ndata: [DONE]\n", Encoding.UTF8, "text/event-stream"),
    };

    private static async Task<List<LlmStreamChunk>> ReadAll(IAsyncEnumerable<LlmStreamChunk> source)
    {
        var chunks = new List<LlmStreamChunk>();
        await foreach (var chunk in source) chunks.Add(chunk);
        return chunks;
    }

    private sealed class QueueHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}