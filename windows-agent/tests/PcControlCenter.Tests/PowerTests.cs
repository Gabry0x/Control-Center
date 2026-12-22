using PcControlCenter.Core.Circuits;

namespace PcControlCenter.Tests;

public sealed class PowerTests
{
    private const string Supply = """
        {"name":"Alimentatore","board":"spice","parts":[
          {"id":"V1","type":"vac","value":"230","props":{"frequency":"50"}},{"id":"T1","type":"transformer","value":"0.0522","props":{"lp":"5"}},
          {"id":"B1","type":"bridge"},{"id":"C1","type":"capacitor","value":"2200u"},{"id":"U1","type":"buck","value":"5"},
          {"id":"RL","type":"resistor","value":"10"},{"id":"G","type":"ground"}],
         "wires":[["V1.+","T1.P1"],["V1.-","T1.P2"],["T1.S1","B1.AC1"],["T1.S2","B1.AC2"],["B1.+","C1.1"],["C1.1","U1.IN+"],
           ["B1.-","C1.2"],["C1.2","U1.IN-"],["U1.OUT+","RL.1"],["U1.OUT-","RL.2"],["RL.2","G.G"],["B1.-","G.G"],["V1.-","G.G"]],
         "checks":[{"type":"voltage","part":"RL","min":4.8,"max":5.1},{"type":"current","part":"RL","min":0.45,"max":0.55},
           {"type":"voltage","part":"C1","min":13,"max":17}]}
        """;

    [Fact]
    public void A_power_supply_is_checked_drawn_and_written_as_a_netlist()
    {
        var d = Circuit.Parse(Supply);
        Assert.Empty(Circuit.Check(d));
        var (netlist, nodes, _) = Power.Netlist(d);
        Assert.Contains("KT1 LT1p LT1s 0.999", netlist);
        Assert.Equal("0", nodes["RL.2"]);
        var svg = Schematic.Svg(d, Array.Empty<CheckOutcome>());
        System.Xml.Linq.XDocument.Parse(svg);
        Assert.Contains("TENSIONE PERICOLOSA", svg);
    }

    [Theory]
    [InlineData("\"id\":\"RL\",\"type\":\"resistor\",\"value\":\"10\"", "\"id\":\"RL\",\"type\":\"resistor\",\"value\":\"10\\n.control\"", "value numerico")]
    [InlineData("\"id\":\"RL\"", "\"id\":\"R L;shell\"", "non valido")]
    [InlineData("[\"V1.+\",\"T1.P1\"],", "", "non è collegato")]
    public void Nothing_unchecked_reaches_ngspice(string from, string to, string expected) =>
        Assert.Contains(expected, string.Join(' ', Circuit.Check(Circuit.Parse(Supply.Replace(from, to)))));

    /// <summary>Real ngspice; skipped silently where it is not installed (CI).</summary>
    [Fact]
    public async Task Ngspice_gives_the_expected_voltages()
    {
        if (NgSpiceCli.Find() is null) return;
        var d = Circuit.Parse(Supply);
        var (netlist, nodes, _) = Power.Netlist(d);
        var rows = await new NgSpiceCli().TransientAsync(netlist, Power.Vectors(d, nodes), default);
        Assert.All(Power.Evaluate(d, nodes, rows), o => Assert.True(o.Passed, o.Description + " " + o.Observed));
    }
}
