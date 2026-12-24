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
         "wires":[["uno.13","R1.1"],["R1.2","D1.A"],["D1.C","uno.GND"]],"sketch":"void setup(){pinMode(13,OUTPUT);} void loop(){}","checks":[{"type":"blink","part":"D1"}]}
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

    private sealed class Probe(params double[][] led) : ICircuitProbe
    {
        private int _next;

        public Task<IReadOnlyList<Observation>> ObserveAsync(string vlxFile, CircuitDesign design, CancellationToken ct)
        {
            var samples = led.Length == 0 ? new double[] { 0, 1, 0, 1 } : led[Math.Min(_next++, led.Length - 1)];
            return Task.FromResult<IReadOnlyList<Observation>>(new[]
            {
                new Observation(null, "", new Dictionary<string, IReadOnlyList<double>> { ["D1"] = samples }, new Dictionary<string, string>()),
            });
        }
    }

    private CircuitService Service(Model model, Docker docker, List<string> log, params string[] compile) => Service(model, docker, log, new Probe(), compile);

    private CircuitService Service(Model model, Docker docker, List<string> log, ICircuitProbe probe, params string[] compile)
    {
        var velxio = new VelxioSimulator(docker, new Server(compile.Length > 0 ? compile : new[] { "{\"success\":true}" }));
        return new CircuitService(model, _ => { log.Add("free"); return Task.CompletedTask; }, velxio, probe, new NgSpiceCli(), () => _dir, TimeProvider.System);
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
    public async Task The_simulation_keeps_the_turn_until_it_is_over()
    {
        var log = new List<string>();
        var service = Service(new Model(log, Blink), new Docker(log), log);
        service.Hold = _ => { log.Add("hold"); return Task.FromResult<IDisposable>(new Release(log)); };
        await service.DesignAsync("led che lampeggia", default);
        Assert.Equal(new[] { "model", "hold", "info", "start velxio", "release" }, log);
    }

    private sealed class Release(List<string> log) : IDisposable
    {
        public void Dispose() => log.Add("release");
    }

    [Fact]
    public async Task A_simulator_left_on_by_a_restart_is_stopped_before_the_model_loads()
    {
        var docker = new RecordingDocker();
        var velxio = new VelxioSimulator(docker);
        await velxio.StopAsync(default);
        await velxio.StopAsync(default);
        Assert.Equal(new[] { "stop velxio" }, docker.Calls);
    }

    [Fact]
    public async Task A_simulator_on_another_pc_needs_no_docker_here_and_keeps_the_model()
    {
        var log = new List<string>();
        var server = new Server("{\"success\":true}");
        var velxio = new VelxioSimulator(new Docker(log), server, () => " https://altro-pc.example.ts.net/ ");
        var service = new CircuitService(new Model(log, Blink), _ => { log.Add("free"); return Task.CompletedTask; }, velxio, new Probe(), new NgSpiceCli(), () => _dir, TimeProvider.System);
        var r = await service.DesignAsync("led che lampeggia", default);
        await velxio.StopAsync(default);
        Assert.True(r.Compiled);
        Assert.Equal(new[] { "model" }, log);
        Assert.Equal("https://altro-pc.example.ts.net", velxio.Address);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_an_address_the_simulator_is_on_this_pc(string? written)
    {
        var velxio = new VelxioSimulator(elsewhere: () => written);
        Assert.False(velxio.Remote);
        Assert.Equal(VelxioSimulator.Url, velxio.Address);
    }

    [Fact]
    public void The_address_file_is_read_and_a_wrong_one_is_refused()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "velxio.txt");
        Assert.Null(VelxioSimulator.ReadAddress(file));
        File.WriteAllText(file, "# secondo PC\n\nhttps://altro-pc.example.ts.net\n");
        Assert.Equal("https://altro-pc.example.ts.net", VelxioSimulator.ReadAddress(file));
        Assert.Throws<InvalidOperationException>(() => new VelxioSimulator(elsewhere: () => "altro-pc").Address);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_the_best_try_stays_on_disk(bool lastPasses)
    {
        var log = new List<string>();
        var off = new double[] { 0, 0, 0 };
        var probe = new Probe(off, off, lastPasses ? new double[] { 0, 1, 0 } : off);
        var r = await Service(new Model(log, Blink, Blink, Blink), new Docker(log), log, probe).DesignAsync("led", default);
        Assert.Equal(lastPasses, r.Outcomes.All(o => o.Passed));
        var name = Path.GetFileNameWithoutExtension(r.File);
        Assert.Equal(new[] { name + " montaggio.html", name + ".md", name + ".progetto.json", name + ".vlx" },
            Directory.GetFiles(_dir).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_drawing_shows_values_and_where_every_wire_goes()
    {
        var svg = Schematic.Wired(Circuit.Parse(Blink));
        System.Xml.Linq.XDocument.Parse(svg);
        Assert.Contains(">220 Ω<", svg);
        Assert.Contains("Arduino Uno", svg);
        Assert.Contains("→ R1 1", svg);
        Assert.Contains("da pin 13", svg);
        Assert.Contains(">GND<", svg);
        Assert.Equal("4,7 kΩ", Schematic.Quantity("4.7k", "Ω"));
        Assert.Equal("10 µF", Schematic.Quantity("10uF", "F"));
    }

    [Fact]
    public async Task A_change_starts_from_the_circuit_just_made()
    {
        var log = new List<string>();
        var model = new Model(log, Blink, Blink);
        var service = Service(model, new Docker(log), log);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DesignAsync("led verde", default, change: true));
        await service.DesignAsync("led che lampeggia", default);
        await service.DesignAsync("usa il pin 12", default, change: true);
        Assert.Contains("led che lampeggia", model.Asked[1]);
        Assert.Contains("usa il pin 12", model.Asked[1]);
        Assert.Contains("\"R1\"", model.Asked[1]);
    }

    private sealed class RecordingDocker : IDocker
    {
        public List<string> Calls { get; } = new();

        public Task<bool> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
        {
            Calls.Add(string.Join(' ', args));
            return Task.FromResult(true);
        }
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
    public async Task Unexpected_results_go_back_to_the_model()
    {
        var log = new List<string>();
        var model = new Model(log, Blink, Blink);
        var probe = new Probe(new double[] { 1, 1, 1 }, new double[] { 0, 1, 0 });
        var r = await Service(model, new Docker(log), log, probe).DesignAsync("led che lampeggia", default);
        Assert.Contains("D1 lampeggia → invece 0 cambi", model.Asked[1]);
        Assert.True(Assert.Single(r.Outcomes).Passed);
    }

    [Fact]
    public void Transistors_motors_and_displays_are_known_under_the_usual_names()
    {
        var d = Circuit.Parse("""
            {"board":"pico","sketch":"x","parts":[{"id":"Q1","type":"transistor"},{"id":"R1","type":"resistor","value":"1k"},
             {"id":"D","type":"l293d"},{"id":"M","type":"stepper"},{"id":"G","type":"signal-generator","value":"50","props":{"waveform":"square","nope":"1"}}],
             "wires":[["pico.15","R1.1"],["R1.2","Q1.B"],["Q1.E","pico.GND"],["Q1.C","D.IN1"],["D.OUT1","M.A+"],["G.SIG","D.IN2"],["G.GND","pico.GND"]]}
            """);
        Assert.Empty(Circuit.Check(d));
        var parts = Circuit.ToVlx(d, DateTimeOffset.UnixEpoch)["components"]!.AsArray();
        Assert.Equal("bjt-2n2222", parts[0]!["metadataId"]!.ToString());
        Assert.Equal("square", parts[4]!["properties"]!["waveform"]!.ToString());
        Assert.Null(parts[4]!["properties"]!["nope"]);
        Assert.Contains("GP15", Circuit.ToVlx(d, DateTimeOffset.UnixEpoch)["wires"]!.ToJsonString());
    }

    private sealed class Refusing : ICircuitProbe
    {
        private int _next;

        public Task<IReadOnlyList<Observation>> ObserveAsync(string vlxFile, CircuitDesign design, CancellationToken ct) =>
            _next++ == 0 ? throw new CircuitRejectedException("D1: troppa corrente")
                : Task.FromResult<IReadOnlyList<Observation>>(new[]
                {
                    new Observation(null, "", new Dictionary<string, IReadOnlyList<double>> { ["D1"] = new double[] { 0, 1, 0 } }, new Dictionary<string, string>()),
                });
    }

    [Fact]
    public async Task What_the_simulator_refuses_goes_back_to_the_model()
    {
        var log = new List<string>();
        var model = new Model(log, Blink, Blink);
        var r = await Service(model, new Docker(log), log, new Refusing()).DesignAsync("led", default);
        Assert.Contains("troppa corrente", model.Asked[1]);
        Assert.True(Assert.Single(r.Outcomes).Passed);
    }

    [Theory]
    [InlineData("AC+DC VRMS 496.55 mVpp 1.404 VDC -70.31 µV", "rms", 0.49655)]
    [InlineData("AC+DC VRMS 496.55 mVpp 1.404 VDC -70.31 µV", "pp", 1.404)]
    [InlineData("AC+DC VRMS 496.55 mVpp 1.404 VDC -70.31 µV", "dc", -0.00007031)]
    [InlineData("+-DC3.300 V", "dc", 3.3)]
    public void The_voltmeter_is_read(string face, string quantity, double volts) => Assert.Equal(volts, Checks.Volts(face, quantity)!.Value, 8);

    [Fact]
    public async Task A_design_that_stays_wrong_is_refused_and_docker_is_not_touched()
    {
        var log = new List<string>();
        var service = Service(new Model(log, "non so"), new Docker(log), log);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DesignAsync("led", default));
        Assert.Equal(new[] { "model", "model", "model" }, log);
    }

    [Fact]
    public async Task A_saved_circuit_is_found_renamed_and_changed_also_after_a_restart()
    {
        var log = new List<string>();
        var made = await Service(new Model(log, Blink), new Docker(log), log).DesignAsync("led che lampeggia in cucina", default);
        var library = new CircuitLibrary(() => _dir);
        var found = Assert.Single(library.Search("il circuito della cucìna"));
        Assert.Empty(library.Search("semaforo"));

        var id = library.Rename(found.Id, "Luce cucina");
        Assert.Equal("Luce cucina", Assert.Single(library.Search("cucina")).Name);
        Assert.Contains("<h1>Luce cucina</h1>", library.Get(id)!.Html);
        Assert.False(File.Exists(made.File));

        // A new service, as after a restart: the request and the design come from the disk.
        var model = new Model(log, Blink);
        var changed = await Service(model, new Docker(log), log).DesignAsync("resistenza da 330", default, change: true, of: id);
        Assert.Equal("Luce cucina", changed.Design.Name);
        Assert.Contains("led che lampeggia in cucina", model.Asked[0]);
        Assert.Contains("resistenza da 330", model.Asked[0]);
        Assert.Single(library.Search("cucina"));
    }

    [Fact]
    public void The_trainer_goes_step_by_step_and_says_what_each_part_is_for()
    {
        var d = Circuit.Parse(Blink);
        var steps = Coach.Steps(d, "un led che lampeggia");
        Assert.Contains("un led che lampeggia", steps[0].Text);
        Assert.Contains(steps, s => s.Part == "R1" && s.Text.Contains("limita la corrente di D1"));
        var r1 = steps.First(s => s.Part == "R1");
        Assert.StartsWith("R1 · ", r1.Title);
        Assert.DoesNotContain("R1 (", r1.Body);
        Assert.Contains("limita la corrente", r1.Why);
        var session = new CoachSession();
        Assert.StartsWith("Passo 1 di", session.Say("a", steps, "start"));
        Assert.StartsWith("Passo 2 di", session.Say("a", steps, "next"));
        Assert.StartsWith("Passo 2 di", session.Say("a", steps, "repeat"));
        Assert.StartsWith("Passo 1 di", session.Say("a", steps, "previous"));
        for (var i = 1; i < steps.Count; i++) session.Say("a", steps, "next");
        Assert.StartsWith("Era l'ultimo passo", session.Say("a", steps, "next"));
    }
}
