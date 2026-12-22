using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Circuits;
using PcControlCenter.Core.Documents;

namespace PcControlCenter.Tests;

public sealed class CircuitTests : IDisposable
{
    private const string Blink = """
        {"name":"Lampeggio","board":"uno","parts":[{"id":"R1","type":"resistor","value":"220"},{"id":"D1","type":"led","value":"red"}],
         "wires":[["uno.13","R1.1"],["R1.2","D1.A"],["D1.C","uno.GND"]],"sketch":"void setup(){pinMode(13,OUTPUT);} void loop(){}"}
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-circ-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private sealed class Model(List<string> log, params string[] answers) : ITextModel
    {
        private int _next;
        public List<string> Asked { get; } = new();
        public string Name => "locale";
        public bool IsLocal => true;

        public Task<string> ChatAsync(string system, string user, bool json, CancellationToken ct)
        {
            log.Add("model");
            Asked.Add(user);
            return Task.FromResult(answers[Math.Min(_next++, answers.Length - 1)]);
        }
    }

    private sealed class Docker(List<string> log, bool engineUp = true) : IDocker
    {
        private bool _up = engineUp;

        public Task<bool> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
        {
            var command = string.Join(' ', args);
            log.Add(command);
            if (command == "desktop start") _up = true;
            if (command == "desktop stop") _up = false;
            return Task.FromResult(command != "info" || _up);
        }
    }

    private sealed class Server(params string[] compileAnswers) : HttpMessageHandler
    {
        private int _next;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Method == HttpMethod.Post ? compileAnswers[Math.Min(_next++, compileAnswers.Length - 1)] : "ok";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private CircuitService Service(Model model, Docker docker, List<string> log, params string[] compile)
    {
        var velxio = new VelxioSimulator(docker, new Server(compile.Length > 0 ? compile : new[] { "{\"success\":true}" }));
        return new CircuitService(model, _ => { log.Add("free"); return Task.CompletedTask; }, velxio, () => _dir, TimeProvider.System);
    }

    [Fact]
    public void A_good_design_passes_and_becomes_a_velxio_project()
    {
        var d = Circuit.Parse("Ecco:\n" + Blink);
        Assert.Empty(Circuit.Check(d));
        var vlx = Circuit.ToVlx(d, DateTimeOffset.UnixEpoch);
        Assert.Equal("velxio-project", vlx["format"]!.ToString());
        Assert.Equal("arduino-uno", vlx["boards"]![0]!["boardKind"]!.ToString());
        Assert.NotNull(vlx["fileGroups"]!["group-uno"]);
        Assert.Equal("GND.1", vlx["wires"]![2]!["end"]!["pinName"]!.ToString());
        Assert.Equal("220", vlx["components"]![0]!["properties"]!["value"]!.ToString());
    }

    [Theory]
    [InlineData("""["uno.13","D1.A"],["D1.C","uno.GND"],["R1.1","uno.2"],["R1.2","uno.3"]""", "senza resistenza")]
    [InlineData("""["uno.5V","uno.GND"],["R1.1","D1.A"],["R1.2","uno.13"],["D1.C","uno.GND"]""", "Cortocircuito")]
    [InlineData("""["uno.99","R1.1"]""", "Pin inesistente")]
    [InlineData("""["uno.13","R1.1"]""", "D1 non è collegato")]
    public void Wiring_mistakes_are_found(string wires, string expected)
    {
        var d = Circuit.Parse("{\"board\":\"uno\",\"parts\":[{\"id\":\"R1\",\"type\":\"resistor\"},{\"id\":\"D1\",\"type\":\"led\"}],\"wires\":[" + wires + "],\"sketch\":\"x\"}");
        Assert.Contains(expected, string.Join(' ', Circuit.Check(d)));
    }

    [Fact]
    public async Task The_model_leaves_memory_before_the_simulator_starts()
    {
        var log = new List<string>();
        var r = await Service(new Model(log, Blink), new Docker(log), log).DesignAsync("led che lampeggia", default);
        Assert.True(r.Compiled);
        Assert.Equal(new[] { "model", "free", "info", "start velxio" }, log);
        Assert.True(File.Exists(r.File));
        Assert.True(File.Exists(Path.ChangeExtension(r.File, ".md")));
    }

    [Fact]
    public async Task Mistakes_and_compiler_errors_go_back_to_the_model_with_the_simulator_stopped()
    {
        var log = new List<string>();
        var model = new Model(log, Blink.Replace("uno.13", "uno.99"), Blink, Blink);
        var r = await Service(model, new Docker(log, engineUp: false), log, "{\"success\":false,\"stderr\":\"expected ';'\"}", "{\"success\":true}")
            .DesignAsync("led", default);
        Assert.True(r.Compiled);
        Assert.Contains("Pin inesistente", model.Asked[1]);
        Assert.Contains("expected ';'", model.Asked[2]);
        Assert.Equal(new[]
        {
            "model", "model", "free", "info", "desktop start", "start velxio", "stop velxio", "desktop stop",
            "model", "free", "info", "desktop start", "start velxio",
        }, log);
    }

    [Fact]
    public async Task A_design_that_stays_wrong_is_refused_and_docker_is_not_touched()
    {
        var log = new List<string>();
        var service = Service(new Model(log, "non so"), new Docker(log), log);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DesignAsync("led", default));
        Assert.Equal(new[] { "model", "model", "model" }, log);
    }
}
