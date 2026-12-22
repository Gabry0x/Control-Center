using PcControlCenter.Core.Circuits;

namespace PcControlCenter.Tests;

public sealed class AssemblyTests
{
    private const string Circuit_ = """
        {"name":"Prova","board":"uno","sketch":"x","parts":[{"id":"R1","type":"resistor","value":"220"},{"id":"R2","type":"resistor","value":"220"},
          {"id":"D1","type":"led","value":"red"},{"id":"B1","type":"pushbutton"},{"id":"S1","type":"servo"}],
         "wires":[["uno.13","R1.1"],["R1.2","D1.A"],["D1.C","uno.GND"],["B1.1.l","uno.2"],["B1.2.l","uno.GND.2"],["R2.1","uno.8"],["R2.2","uno.GND"],["S1.PWM","uno.9"],["S1.V+","uno.5V"],["S1.GND","uno.GND"]]}
        """;

    [Fact]
    public void The_list_and_the_steps_come_from_the_design()
    {
        var plan = Assembly.Plan(Circuit.Parse(Circuit_));
        Assert.Contains(new ShoppingItem(2, "Resistenza 220Ω"), plan.Shopping);
        Assert.Contains(new ShoppingItem(1, "Arduino Uno"), plan.Shopping);
        Assert.Contains("rosso rosso marrone oro", plan.Place[0]);
        Assert.StartsWith("S1 (Servomotore): resta fuori", plan.Place[^1]);
        Assert.StartsWith("Dal pin 13 della scheda a un foro", plan.Wires[0]);
        // The board's ground pins are one rail.
        Assert.Equal(5, plan.Wires.Count(w => w.StartsWith("Massa:")));
        Assert.Null(plan.NoSteps);
    }

    [Theory]
    [InlineData(10, "marrone nero nero oro")]
    [InlineData(4700, "giallo viola rosso oro")]
    [InlineData(1e6, "marrone nero verde oro")]
    [InlineData(123, null)]
    public void Resistor_colours(double ohm, string? bands) => Assert.Equal(bands, Assembly.ColorCode(ohm));

    [Fact]
    public void Mains_gets_a_list_but_no_breadboard_steps()
    {
        var d = Circuit.Parse("""
            {"board":"spice","parts":[{"id":"V1","type":"vac","value":"230"},{"id":"RL","type":"resistor","value":"1k"},{"id":"G","type":"ground"}],
             "wires":[["V1.+","RL.1"],["V1.-","RL.2"],["V1.-","G.G"]]}
            """);
        var plan = Assembly.Plan(d);
        Assert.NotEmpty(plan.Shopping);
        Assert.Empty(plan.Wires);
        Assert.Contains("non va montato", plan.NoSteps);
    }

    [Fact]
    public void Names_from_the_model_are_escaped_in_the_page()
    {
        var d = Circuit.Parse(Circuit_.Replace("\"Prova\"", "\"<script>x</script>\""));
        Assert.DoesNotContain("<script>", Assembly.Html(d, Assembly.Plan(d), Array.Empty<CheckOutcome>(), null));
    }

    [Fact]
    public void The_phone_reads_drawing_and_outcome_of_the_saved_circuits()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcc-lib-" + Guid.NewGuid().ToString("n"));
        try
        {
            var library = new CircuitLibrary(() => dir);
            Assert.Empty(library.List());
            Directory.CreateDirectory(dir);
            var d = Circuit.Parse(Circuit_);
            var outcomes = new[] { new CheckOutcome("D1 lampeggia", true, "sì"), new CheckOutcome("S1 si muove", false, "fermo") };
            var id = "Prova 2026-12-22 213000-123";
            File.WriteAllText(Path.Combine(dir, id + " montaggio.html"), Assembly.Html(d, Assembly.Plan(d), outcomes, null));
            var entry = Assert.Single(library.List());
            Assert.Equal((id, "Prova", 1, 2), (entry.Id, entry.Name, entry.Passed, entry.Total));
            var html = library.Get(id)!.Html;
            Assert.Contains("<svg", html);
            Assert.Contains("NO: S1 si muove (fermo)", html);
            Assert.Null(library.Get("../" + id));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    private sealed class Cli(string list, bool uploads = true) : IArduinoCli
    {
        public List<string> Ran { get; } = new();

        public Task<(bool Ok, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
        {
            Ran.Add(string.Join(' ', args.Take(args.Count - 1)));
            return Task.FromResult((args[0] != "upload" || uploads || args.Any(a => a.EndsWith("old")), args[0] == "board" ? list : ""));
        }
    }

    private const string OnePort = """{"detected_ports":[{"port":{"address":"COM7","properties":{"vid":"0x1a86"}}},{"port":{"address":"COM1"}}]}""";

    [Fact]
    public async Task The_last_sketch_goes_to_the_board_on_the_usb_port()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcc-up-" + Guid.NewGuid().ToString("n"));
        try
        {
            Directory.CreateDirectory(dir);
            var d = Circuit.Parse(Circuit_.Replace("\"uno\"", "\"nano\"").Replace("uno.", "nano."));
            File.WriteAllText(Path.Combine(dir, "a.vlx"), Circuit.ToVlx(d, DateTimeOffset.UnixEpoch).ToJsonString());
            var cli = new Cli(OnePort, uploads: false);
            var uploader = new Uploader(cli, () => dir);
            var s = uploader.Latest()!;
            Assert.Equal("nano", s.Board);
            Assert.Equal("COM7", await uploader.UploadAsync(s, null, default));
            Assert.EndsWith("cpu=atmega328old", cli.Ran[^1]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => uploader.UploadAsync(s, "COM3; del", default));
            var none = new Uploader(new Cli("{}"), () => dir);
            await Assert.ThrowsAsync<InvalidOperationException>(() => none.UploadAsync(s, null, default));
        }
        finally { Directory.Delete(dir, true); }
    }
}
