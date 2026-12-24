using PcControlCenter.Core.Circuits;

namespace PcControlCenter.Tests;

/// <summary>Example circuits of board "spice", one for each family: they are what Aurora's checks are tried on.</summary>
public sealed class AmplifierTests
{
    private static readonly Dictionary<string, string> Examples = new()
    {
        ["transistor"] = """
            {"name": "Preamplificatore a transistor", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "12"}, {"id": "IN", "type": "vac", "value": "5m", "props": {"frequency": "1k"}}, {"id": "C1", "type": "capacitor", "value": "10u"}, {"id": "R1", "type": "resistor", "value": "47k"}, {"id": "R2", "type": "resistor", "value": "10k"}, {"id": "Q1", "type": "npn", "value": "BC547"}, {"id": "RC", "type": "resistor", "value": "4.7k"}, {"id": "RE1", "type": "resistor", "value": "100"}, {"id": "RE2", "type": "resistor", "value": "1k"}, {"id": "CE", "type": "capacitor", "value": "100u"}, {"id": "C2", "type": "capacitor", "value": "10u"}, {"id": "RL", "type": "resistor", "value": "47k"}, {"id": "G", "type": "ground"}], "wires": [["V1.+", "R1.1"], ["V1.+", "RC.1"], ["V1.-", "G.G"], ["V1.-", "IN.-"], ["V1.-", "R2.2"], ["V1.-", "RE2.2"], ["V1.-", "CE.2"], ["V1.-", "RL.2"], ["IN.+", "C1.1"], ["C1.2", "R1.2"], ["C1.2", "R2.1"], ["C1.2", "Q1.B"], ["Q1.C", "RC.2"], ["Q1.C", "C2.1"], ["Q1.E", "RE1.1"], ["RE1.2", "RE2.1"], ["RE1.2", "CE.1"], ["C2.2", "RL.1"]], "checks": [{"type": "gain", "part": "RL", "min": 30, "max": 42}, {"type": "thd", "part": "RL", "max": 3}, {"type": "lowcut", "part": "RL", "max": 60}, {"type": "highcut", "part": "RL", "min": 20000}]}
            """,
        ["operazionale"] = """
            {"name": "Amplificatore con operazionale", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "12"}, {"id": "V2", "type": "vdc", "value": "12"}, {"id": "IN", "type": "vac", "value": "100m", "props": {"frequency": "1k"}}, {"id": "U1", "type": "opamp", "value": "LM358"}, {"id": "R1", "type": "resistor", "value": "1k"}, {"id": "R2", "type": "resistor", "value": "10k"}, {"id": "RL", "type": "resistor", "value": "10k"}, {"id": "G", "type": "ground"}], "wires": [["V1.-", "V2.+"], ["V1.-", "G.G"], ["V1.-", "IN.-"], ["V1.-", "R1.1"], ["V1.-", "RL.2"], ["V1.+", "U1.V+"], ["V2.-", "U1.V-"], ["IN.+", "U1.IN+"], ["U1.IN-", "R1.2"], ["U1.IN-", "R2.1"], ["U1.OUT", "R2.2"], ["U1.OUT", "RL.1"]], "checks": [{"type": "gain", "part": "RL", "min": 10.5, "max": 11.5}, {"type": "thd", "part": "RL", "max": 1}, {"type": "highcut", "part": "RL", "min": 60000, "max": 130000}]}
            """,
        ["audio"] = """
            {"name": "Amplificatore audio per altoparlante", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "9"}, {"id": "V2", "type": "vdc", "value": "9"}, {"id": "IN", "type": "vac", "value": "100m", "props": {"frequency": "1k"}}, {"id": "U1", "type": "opamp", "value": "TL072"}, {"id": "R1", "type": "resistor", "value": "1k"}, {"id": "R2", "type": "resistor", "value": "10k"}, {"id": "R3", "type": "resistor", "value": "1k"}, {"id": "R4", "type": "resistor", "value": "1k"}, {"id": "D1", "type": "diode"}, {"id": "D2", "type": "diode"}, {"id": "Q1", "type": "npn", "value": "2N2222"}, {"id": "Q2", "type": "pnp", "value": "2N2907"}, {"id": "SP", "type": "speaker", "value": "8"}, {"id": "G", "type": "ground"}], "wires": [["V1.-", "V2.+"], ["V1.-", "G.G"], ["V1.-", "IN.-"], ["V1.-", "R1.1"], ["V1.-", "SP.2"], ["V1.+", "U1.V+"], ["V1.+", "Q1.C"], ["V1.+", "R3.1"], ["V2.-", "U1.V-"], ["V2.-", "Q2.C"], ["V2.-", "R4.2"], ["IN.+", "U1.IN+"], ["U1.IN-", "R1.2"], ["U1.IN-", "R2.1"], ["U1.OUT", "D1.C"], ["U1.OUT", "D2.A"], ["D1.A", "R3.2"], ["D1.A", "Q1.B"], ["D2.C", "R4.1"], ["D2.C", "Q2.B"], ["Q1.E", "Q2.E"], ["Q1.E", "R2.2"], ["Q1.E", "SP.1"]], "checks": [{"type": "gain", "part": "SP", "min": 10, "max": 12}, {"type": "thd", "part": "SP", "max": 3}, {"type": "highcut", "part": "SP", "min": 20000}]}
            """,
        ["filtro"] = """
            {"name": "Filtro passa-basso", "board": "spice", "parts": [{"id": "IN", "type": "vac", "value": "1", "props": {"frequency": "100"}}, {"id": "R1", "type": "resistor", "value": "1k"}, {"id": "C1", "type": "capacitor", "value": "159n"}, {"id": "G", "type": "ground"}], "wires": [["IN.+", "R1.1"], ["R1.2", "C1.1"], ["IN.-", "C1.2"], ["IN.-", "G.G"]], "checks": [{"type": "gain", "part": "C1", "min": 0.95, "max": 1.02}, {"type": "highcut", "part": "C1", "min": 900, "max": 1100}]}
            """,
        ["timer555"] = """
            {"name": "Oscillatore con 555", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "9"}, {"id": "U1", "type": "ne555"}, {"id": "RA", "type": "resistor", "value": "1k"}, {"id": "RB", "type": "resistor", "value": "6.8k"}, {"id": "C1", "type": "capacitor", "value": "100n"}, {"id": "RL", "type": "resistor", "value": "1k"}, {"id": "G", "type": "ground"}], "wires": [["V1.+", "U1.VCC"], ["V1.+", "U1.RESET"], ["V1.+", "RA.1"], ["V1.-", "G.G"], ["V1.-", "U1.GND"], ["V1.-", "C1.2"], ["V1.-", "RL.2"], ["RA.2", "U1.DIS"], ["RA.2", "RB.1"], ["RB.2", "U1.THR"], ["RB.2", "U1.TRIG"], ["RB.2", "C1.1"], ["U1.OUT", "RL.1"]], "checks": [{"type": "frequency", "part": "RL", "min": 900, "max": 1080}, {"type": "duty", "part": "RL", "min": 48, "max": 60}]}
            """,
        ["multivibratore"] = """
            {"name": "Lampeggiatore a due transistor", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "9"}, {"id": "Q1", "type": "npn", "value": "BC547"}, {"id": "Q2", "type": "npn", "value": "BC547"}, {"id": "RC1", "type": "resistor", "value": "1k"}, {"id": "RC2", "type": "resistor", "value": "1k"}, {"id": "RB1", "type": "resistor", "value": "47k"}, {"id": "RB2", "type": "resistor", "value": "47k"}, {"id": "C1", "type": "capacitor", "value": "10u"}, {"id": "C2", "type": "capacitor", "value": "10u"}, {"id": "G", "type": "ground"}], "wires": [["V1.+", "RC1.1"], ["V1.+", "RC2.1"], ["V1.+", "RB1.1"], ["V1.+", "RB2.1"], ["V1.-", "G.G"], ["V1.-", "Q1.E"], ["V1.-", "Q2.E"], ["RC1.2", "Q1.C"], ["RC1.2", "C1.1"], ["RC2.2", "Q2.C"], ["RC2.2", "C2.1"], ["C1.2", "RB2.2"], ["C1.2", "Q2.B"], ["C2.2", "RB1.2"], ["C2.2", "Q1.B"]], "checks": [{"type": "frequency", "part": "RC2", "min": 1, "max": 2.2}]}
            """,
        ["wien"] = """
            {"name": "Oscillatore sinusoidale a ponte di Wien", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "12"}, {"id": "V2", "type": "vdc", "value": "12"}, {"id": "U1", "type": "opamp", "value": "TL072"}, {"id": "R1", "type": "resistor", "value": "10k"}, {"id": "C1", "type": "capacitor", "value": "15.9n"}, {"id": "R2", "type": "resistor", "value": "10k"}, {"id": "C2", "type": "capacitor", "value": "15.9n"}, {"id": "RG", "type": "resistor", "value": "10k"}, {"id": "RF1", "type": "resistor", "value": "18k"}, {"id": "RF2", "type": "resistor", "value": "4.7k"}, {"id": "D1", "type": "diode"}, {"id": "D2", "type": "diode"}, {"id": "RL", "type": "resistor", "value": "10k"}, {"id": "G", "type": "ground"}], "wires": [["V1.-", "V2.+"], ["V1.-", "G.G"], ["V1.-", "R2.2"], ["V1.-", "C2.2"], ["V1.-", "RG.1"], ["V1.-", "RL.2"], ["V1.+", "U1.V+"], ["V2.-", "U1.V-"], ["U1.OUT", "R1.1"], ["U1.OUT", "RL.1"], ["R1.2", "C1.1"], ["C1.2", "U1.IN+"], ["C1.2", "R2.1"], ["C1.2", "C2.1"], ["U1.IN-", "RG.2"], ["U1.IN-", "RF1.1"], ["RF1.2", "RF2.1"], ["RF1.2", "D1.A"], ["RF1.2", "D2.C"], ["RF2.2", "D1.C"], ["RF2.2", "D2.A"], ["RF2.2", "U1.OUT"]], "checks": [{"type": "frequency", "part": "RL", "min": 900, "max": 1100}]}
            """,
        ["regolatore"] = """
            {"name": "Alimentatore stabilizzato con 7805", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "12"}, {"id": "U1", "type": "regulator", "value": "7805"}, {"id": "C1", "type": "capacitor", "value": "100u"}, {"id": "RL", "type": "resistor", "value": "100"}, {"id": "G", "type": "ground"}], "wires": [["V1.+", "U1.IN"], ["V1.-", "G.G"], ["V1.-", "U1.GND"], ["V1.-", "C1.2"], ["V1.-", "RL.2"], ["U1.OUT", "C1.1"], ["U1.OUT", "RL.1"]], "checks": [{"type": "voltage", "part": "RL", "min": 4.9, "max": 5.1}, {"type": "current", "part": "RL", "min": 0.045, "max": 0.055}]}
            """,
        ["lm317"] = """
            {"name": "Regolatore regolabile LM317", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "12"}, {"id": "U1", "type": "regulator-adj", "value": "LM317"}, {"id": "R1", "type": "resistor", "value": "240"}, {"id": "R2", "type": "resistor", "value": "720"}, {"id": "RL", "type": "resistor", "value": "100"}, {"id": "G", "type": "ground"}], "wires": [["V1.+", "U1.IN"], ["V1.-", "G.G"], ["V1.-", "R2.2"], ["V1.-", "RL.2"], ["U1.OUT", "R1.1"], ["U1.OUT", "RL.1"], ["U1.ADJ", "R1.2"], ["U1.ADJ", "R2.1"]], "checks": [{"type": "voltage", "part": "RL", "min": 4.8, "max": 5.2}]}
            """,
        ["led"] = """
            {"name": "LED con resistenza", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "5"}, {"id": "R1", "type": "resistor", "value": "330"}, {"id": "D1", "type": "led", "value": "red"}, {"id": "G", "type": "ground"}], "wires": [["V1.+", "R1.1"], ["R1.2", "D1.A"], ["D1.C", "V1.-"], ["D1.C", "G.G"]], "checks": [{"type": "current", "part": "R1", "min": 0.007, "max": 0.011}, {"type": "voltage", "part": "D1", "min": 1.8, "max": 2.3}]}
            """,
        ["jfet"] = """
            {"name": "Preamplificatore a JFET", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "12"}, {"id": "IN", "type": "vac", "value": "20m", "props": {"frequency": "1k"}}, {"id": "C1", "type": "capacitor", "value": "100n"}, {"id": "RG", "type": "resistor", "value": "1meg"}, {"id": "J1", "type": "njf"}, {"id": "RD", "type": "resistor", "value": "4.7k"}, {"id": "RS", "type": "resistor", "value": "1k"}, {"id": "CS", "type": "capacitor", "value": "100u"}, {"id": "C2", "type": "capacitor", "value": "1u"}, {"id": "RL", "type": "resistor", "value": "100k"}, {"id": "G", "type": "ground"}], "wires": [["V1.+", "RD.1"], ["V1.-", "G.G"], ["V1.-", "IN.-"], ["V1.-", "RG.2"], ["V1.-", "RS.2"], ["V1.-", "CS.2"], ["V1.-", "RL.2"], ["IN.+", "C1.1"], ["C1.2", "RG.1"], ["C1.2", "J1.G"], ["J1.D", "RD.2"], ["J1.D", "C2.1"], ["J1.S", "RS.1"], ["J1.S", "CS.1"], ["C2.2", "RL.1"]], "checks": [{"type": "gain", "part": "RL", "min": 8, "max": 13}, {"type": "thd", "part": "RL", "max": 5}]}
            """,
        ["rele"] = """
            {"name":"Relè con transistor","board":"spice","parts":[{"id":"V1","type":"vdc","value":"5"},{"id":"V2","type":"vdc","value":"12"},{"id":"RB","type":"resistor","value":"1k"},{"id":"Q1","type":"npn"},{"id":"D1","type":"diode"},{"id":"K1","type":"relay","value":"70"},{"id":"RL","type":"resistor","value":"100"},{"id":"G","type":"ground"}],"wires":[["V1.+","RB.1"],["RB.2","Q1.B"],["V1.+","K1.A"],["V1.+","D1.C"],["Q1.C","K1.B"],["Q1.C","D1.A"],["Q1.E","G.G"],["V1.-","G.G"],["V2.-","G.G"],["V2.+","K1.COM"],["K1.NO","RL.1"],["RL.2","G.G"]],"checks":[{"type":"voltage","part":"RL","min":11.5,"max":12.1}]}
            """,
        ["optoisolatore"] = """
            {"name":"Fotoaccoppiatore","board":"spice","parts":[{"id":"V1","type":"vdc","value":"5"},{"id":"V2","type":"vdc","value":"12"},{"id":"R1","type":"resistor","value":"330"},{"id":"U1","type":"optocoupler"},{"id":"RL","type":"resistor","value":"1k"},{"id":"G","type":"ground"}],"wires":[["V1.+","R1.1"],["R1.2","U1.A"],["U1.K","V1.-"],["V1.-","G.G"],["V2.+","U1.C"],["U1.E","RL.1"],["RL.2","V2.-"],["V2.-","G.G"]],"checks":[{"type":"voltage","part":"RL","min":10,"max":12}]}
            """,
        ["motore"] = """
            {"name": "Motore DC con mosfet in PWM", "board": "spice", "parts": [{"id": "V1", "type": "vdc", "value": "12"}, {"id": "V2", "type": "pwm", "value": "1k", "props": {"duty": "0.5"}}, {"id": "Q1", "type": "nmos"}, {"id": "D1", "type": "schottky"}, {"id": "M1", "type": "dcmotor", "value": "12"}, {"id": "RS", "type": "resistor", "value": "0.1"}, {"id": "G", "type": "ground"}], "wires": [["V1.+", "M1.1"], ["V1.+", "D1.C"], ["M1.2", "D1.A"], ["M1.2", "Q1.D"], ["Q1.G", "V2.+"], ["Q1.S", "RS.1"], ["RS.2", "V1.-"], ["RS.2", "V2.-"], ["RS.2", "G.G"]], "checks": [{"type": "current", "part": "RS", "min": 0.02, "max": 0.2}]}
            """,
    };

    public static IEnumerable<object[]> Names => Examples.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(Names))]
    public void Every_example_is_a_correct_circuit_that_can_be_drawn(string name)
    {
        var d = Circuit.Parse(Examples[name]);
        Assert.Empty(Circuit.Check(d));
        System.Xml.Linq.XDocument.Parse(Schematic.Svg(d, Array.Empty<CheckOutcome>()));
        Assert.NotEmpty(Assembly.Plan(d).Shopping);
    }

    /// <summary>Real ngspice; skipped silently where it is not installed (CI).</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task Ngspice_gives_the_expected_results(string name)
    {
        if (NgSpiceCli.Find() is null) return;
        var d = Circuit.Parse(Examples[name]);
        var (netlist, nodes, _) = Power.Netlist(d);
        var spice = new NgSpiceCli();
        var rows = await spice.TransientAsync(netlist, Power.Vectors(d, nodes), default);
        var sweep = Power.Sweep(d) is { } source
            ? await spice.TransientAsync(Power.Netlist(d, source).Netlist, Power.SweepVectors(nodes), default) : null;
        var outcomes = Power.Evaluate(d, nodes, rows, sweep);
        Assert.True(outcomes.All(o => o.Passed), string.Join("; ", outcomes.Select(o => $"{(o.Passed ? "ok" : "NO")} {o.Description}: {o.Observed}")));
    }

    [Fact]
    public void The_schematic_is_the_textbook_one_with_nodes_and_values()
    {
        var d = Circuit.Parse("""
            {"board":"spice","parts":[{"id":"E1","type":"vdc","value":"50"},{"id":"R2","type":"resistor","value":"10"},{"id":"R3","type":"resistor","value":"60"},
              {"id":"R4","type":"resistor","value":"20"},{"id":"E5","type":"vdc","value":"10"},{"id":"R5","type":"resistor","value":"5"},{"id":"G","type":"ground"}],
             "wires":[["E1.+","R2.1"],["E1.+","E5.-"],["E5.+","R5.1"],["R5.2","G.G"],["R2.2","R3.1"],["R2.2","R4.1"],["R3.2","G.G"],["R4.2","G.G"],["E1.-","G.G"]]}
            """);
        var svg = System.Xml.Linq.XDocument.Parse(Schematic.Plain(d));
        var texts = svg.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value).ToList();
        // Two nodes get a letter (the node between E5 and R5 only joins two parts).
        Assert.Contains("A", texts);
        Assert.Contains("B", texts);
        Assert.DoesNotContain("C", texts);
        Assert.Contains("60 Ω", texts);
    }

    [Fact]
    public void A_board_with_many_pins_in_use_names_the_connections_instead_of_drawing_long_wires()
    {
        var leds = Enumerable.Range(2, 12).ToList();
        var parts = string.Join(",", leds.Select(i => $$"""{"id":"R{{i}}","type":"resistor","value":"220"},{"id":"D{{i}}","type":"led"}"""));
        var wires = string.Join(",", leds.Select(i => $$"""["mega.{{i}}","R{{i}}.1"],["R{{i}}.2","D{{i}}.A"],["D{{i}}.C","mega.GND"]"""));
        var svg = System.Xml.Linq.XDocument.Parse(Schematic.Plain(Circuit.Parse($$"""{"board":"mega","parts":[{{parts}}],"wires":[{{wires}}]}""")));
        var texts = svg.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value).ToList();
        // Once at the board and once at the resistor it goes to.
        Assert.Equal(2, texts.Count(t => t == "pin 13"));
    }

    [Fact]
    public void Only_the_listed_models_reach_ngspice()
    {
        var d = Circuit.Parse(Examples["operazionale"].Replace("LM358", "x\\n.control"));
        Assert.Contains("modello non disponibile", string.Join(' ', Circuit.Check(d)));
    }
}
