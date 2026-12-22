using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Kaggle;

namespace PcControlCenter.Tests;

public sealed class KaggleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-kaggle-" + Guid.NewGuid().ToString("N"));
    private readonly Fake _kaggle = new();

    public KaggleTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "kaggle.json"), """{"username":"utente-finto","key":"chiave-finta"}""");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private KaggleJobs Jobs() => new(new KaggleClient(_dir, _kaggle), Path.Combine(_dir, "data"));

    private sealed class Fake : HttpMessageHandler
    {
        public List<(string Call, JsonObject? Body, string? Auth)> Calls { get; } = new();
        public string Status = "RUNNING";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var call = r.RequestUri!.AbsolutePath.Split('/')[^1];
            var body = r.Content is null ? null : JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))!.AsObject();
            Calls.Add((call, body, r.Headers.Authorization?.Scheme));
            var answer = call switch
            {
                "GetKernelSessionStatus" => $$"""{"status":"{{Status}}"}""",
                "ListKernelSessionOutput" => """{"files":[{"fileName":"result.md","url":"https://files.example/out"}]}""",
                "out" => "risposta del modello",
                _ => "{}",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task A_job_runs_private_on_the_gpu_and_its_result_is_saved_then_removed_from_kaggle()
    {
        var jobs = Jobs();
        var finished = new List<KaggleJob>();
        jobs.Changed += finished.Add;
        var job = await jobs.StartAsync("riassumi questo testo", "c'era una volta", default);

        var push = Assert.Single(_kaggle.Calls);
        Assert.Equal("SaveKernel", push.Call);
        Assert.Equal("Basic", push.Auth);
        Assert.True((bool)push.Body!["isPrivate"]!);
        Assert.Equal("NvidiaTeslaT4", push.Body["machineShape"]!.ToString());
        Assert.Equal("utente-finto/" + job.Slug, push.Body["slug"]!.ToString());

        await jobs.CheckAsync(default);
        Assert.Empty(finished);

        _kaggle.Status = "COMPLETE";
        await Jobs().CheckAsync(default);   // after a restart of the agent
        var done = Assert.Single(Jobs().All());
        Assert.Equal(KaggleJob.Done, done.Status);
        Assert.Equal("risposta del modello", File.ReadAllText(done.ResultPath!));
        Assert.Equal("DeleteKernel", _kaggle.Calls[^1].Call);
        Assert.Null(_kaggle.Calls.Single(c => c.Call == "out").Auth);
    }

    [Fact]
    public async Task A_failed_run_is_reported()
    {
        var jobs = Jobs();
        await jobs.StartAsync("scrivi una poesia", null, default);
        _kaggle.Status = "ERROR";
        await jobs.CheckAsync(default);
        Assert.Equal(KaggleJob.Failed, Assert.Single(jobs.All()).Status);
    }

    [Fact]
    public async Task Sensitive_text_never_leaves_the_pc()
    {
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Jobs().StartAsync("controlla", "il mio pin del bancomat", default));
        Assert.Contains("Non lo mando", e.Message);
        Assert.Empty(_kaggle.Calls);
    }

    [Fact]
    public async Task Without_the_key_nothing_is_sent()
    {
        var jobs = new KaggleJobs(new KaggleClient(Path.Combine(_dir, "vuota"), _kaggle), Path.Combine(_dir, "data"));
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => jobs.StartAsync("scrivi una poesia", null, default));
        Assert.Equal(KaggleClient.NoKey, e.Message);
        Assert.Empty(_kaggle.Calls);
    }

    [Fact]
    public void The_user_text_is_data_inside_the_script()
    {
        var script = KaggleJobs.Script("\"\"\"; import os", null);
        Assert.DoesNotContain("import os\"", script);
        var data = script.Split('"')[1];
        Assert.Contains("import os", Encoding.UTF8.GetString(Convert.FromBase64String(data)));
    }
}
