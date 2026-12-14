using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>
/// A silent (overloaded or stuck) endpoint is left after seconds: the backup takes over at once, and without a backup
/// the next model is tried without retrying the stuck one.
/// </summary>
public class LlmTimeoutTests
{
    private const string Sse = "data: {\"model\":\"gpt-5-mini\",\"choices\":[{\"delta\":{\"content\":\"ciao\"}}]}\n\n" +
                               "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";

    private static JsonObject[] Ask() => new[] { new JsonObject { ["role"] = "user", ["content"] = "ciao" } };

    private static HttpResponseMessage Stream(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };

    /// <summary>Never answers until the request is cancelled.</summary>
    private static async Task<HttpResponseMessage> Hang(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException();
    }

    private static async Task<string> Collect(OpenAiCompatibleClient client)
    {
        var sb = new StringBuilder();
        await foreach (var c in client.CompleteStreamAsync(Ask(), new JsonArray(), default)) sb.Append(c.ContentDelta);
        return sb.ToString();
    }

    [Fact]
    public async Task Silent_gemini_switches_to_the_backup_after_the_first_token_timeout()
    {
        var gemini = 0;
        var settings = LlmSettings.Default with
        {
            ApiKey = "AIza-test", Timeout = TimeSpan.FromSeconds(60),
            FirstTokenTimeout = TimeSpan.FromMilliseconds(300),
            Backup = LlmSettings.OpenAiBackup("sk-user-test", "gpt-5-mini", TimeSpan.FromSeconds(30)),
        };
        var client = new OpenAiCompatibleClient(() => settings, new Handler(async (req, ct) =>
        {
            if (!req.RequestUri!.Host.Contains("googleapis")) return Stream(Sse);
            Interlocked.Increment(ref gemini);
            return await Hang(ct);
        }));

        var sw = Stopwatch.StartNew();
        Assert.Equal("ciao", await Collect(client));
        Assert.Equal("backup", client.LastEndpoint);
        Assert.Equal(1, gemini);                                // no retry, no other Gemini model: straight to the backup
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"took {sw.Elapsed}");
    }

    [Fact]
    public async Task Without_backup_a_silent_model_is_not_retried_and_the_next_one_answers()
    {
        var models = new List<string>();
        var settings = LlmSettings.Default with
        {
            ApiKey = "AIza-test", Timeout = TimeSpan.FromSeconds(60), FirstTokenTimeout = TimeSpan.FromMilliseconds(300),
            Model = "slow", FallbackModels = new[] { "fast" },
        };
        var client = new OpenAiCompatibleClient(() => settings, new Handler(async (req, ct) =>
        {
            var model = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!["model"]!.GetValue<string>();
            lock (models) models.Add(model);
            return model == "slow" ? await Hang(ct) : Stream(Sse);
        }));

        Assert.Equal("ciao", await Collect(client));
        Assert.Equal(new[] { "slow", "fast" }, models);
    }

    [Fact]
    public async Task Timeout_tells_the_user_in_italian()
    {
        var settings = LlmSettings.Default with
        {
            ApiKey = "AIza-test", Timeout = TimeSpan.FromSeconds(60), FirstTokenTimeout = TimeSpan.FromMilliseconds(200),
            FallbackModels = Array.Empty<string>(),
        };
        var client = new OpenAiCompatibleClient(() => settings, new Handler((_, ct) => Hang(ct)));
        var e = await Assert.ThrowsAnyAsync<LlmException>(() => Collect(client));
        Assert.Contains("non ha risposto in tempo", e.UserMessage);
    }

    [Fact]
    public async Task A_slow_but_steady_stream_is_not_cut()
    {
        var settings = LlmSettings.Default with
        {
            ApiKey = "AIza-test", Timeout = TimeSpan.FromSeconds(60), FirstTokenTimeout = TimeSpan.FromSeconds(2),
            FallbackModels = Array.Empty<string>(),
        };
        var body = string.Concat(Enumerable.Repeat(": keep-alive\n", 10)) + Sse;
        var client = new OpenAiCompatibleClient(() => settings, new Handler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SlowStream(body, TimeSpan.FromMilliseconds(250))) })));
        // ~17 lines 250 ms apart: over 4 s in total, twice the 2 s limit, but never silent that long. The margin (8x
        // between two lines) is wide on purpose: CI machines can delay timers by several hundred milliseconds.
        Assert.Equal("ciao", await Collect(client));
    }

    /// <summary>Returns the body line by line with a pause before each line.</summary>
    private sealed class SlowStream(string body, TimeSpan pause) : Stream
    {
        private readonly Queue<byte[]> _lines = new(body.Split('\n').Select(l => Encoding.UTF8.GetBytes(l + "\n")));
        private byte[]? _current;
        private int _pos;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_current is null || _pos >= _current.Length)
            {
                if (_lines.Count == 0) return 0;
                await Task.Delay(pause, ct);
                _current = _lines.Dequeue(); _pos = 0;
            }
            var n = Math.Min(buffer.Length, _current.Length - _pos);
            _current.AsMemory(_pos, n).CopyTo(buffer);
            _pos += n;
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, default).GetAwaiter().GetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
