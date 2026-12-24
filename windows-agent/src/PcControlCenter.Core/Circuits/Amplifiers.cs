using System.Globalization;
using System.Numerics;

namespace PcControlCenter.Core.Circuits;

/// <summary>
/// What an amplifier needs on top of <see cref="Power"/>: the transistor and op-amp models (fixed here: the design only
/// picks one by name) and the measures of gain, distortion and frequency response.
/// </summary>
public static class Amplifiers
{
    private static readonly Dictionary<string, string> Npn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["2N2222"] = "IS=14f BF=200 VAF=74 IKF=0.28 NE=1.3 ISE=14f RB=10 RC=1 CJE=25p CJC=8p TF=0.4n",
        ["BC547"] = "IS=14f BF=300 VAF=80 IKF=0.1 NE=1.5 ISE=14f RB=10 RC=1 CJE=11p CJC=5p TF=0.6n",
        ["2N3904"] = "IS=6.7f BF=300 VAF=74 IKF=0.067 NE=1.26 ISE=6.7f RB=10 RC=1 CJE=4.5p CJC=3.6p TF=0.3n",
        ["2N3055"] = "IS=0.5p BF=70 VAF=100 IKF=4 RB=1 RC=0.05 RE=0.02 CJE=400p CJC=300p TF=60n",
    };

    private static readonly Dictionary<string, string> Pnp = new(StringComparer.OrdinalIgnoreCase)
    {
        ["2N3906"] = "IS=1.4f BF=200 VAF=19 IKF=0.08 RB=10 RC=2.5 CJE=8p CJC=10p TF=0.5n",
        ["BC557"] = "IS=14f BF=250 VAF=60 IKF=0.1 RB=10 RC=1 CJE=12p CJC=7p TF=0.7n",
        ["2N2907"] = "IS=1.1f BF=200 VAF=115 IKF=0.15 RB=10 RC=0.7 CJE=23p CJC=19p TF=0.5n",
    };

    /// <summary>Open-loop gain, gain-bandwidth (Hz), slew rate (V/s), how close the output gets to each rail, output current.</summary>
    private sealed record OpAmp(double Gain, double Band, double Slew, double High, double Low, double Current);

    private static readonly Dictionary<string, OpAmp> OpAmps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LM358"] = new(1e5, 1e6, 0.3e6, 1.5, 0.02, 0.03),
        ["TL072"] = new(2e5, 3e6, 13e6, 1.5, 1.5, 0.025),
        ["LM741"] = new(2e5, 1e6, 0.5e6, 1.5, 1.5, 0.025),
    };

    /// <summary>The model named by the part ("" = the common one); null when it is not one of those above.</summary>
    public static string? Model(string type, string? value)
    {
        var (all, common) = type.ToLowerInvariant() switch
        {
            "npn" => (Npn.Keys.ToList(), "2N2222"),
            "pnp" => (Pnp.Keys.ToList(), "2N3906"),
            "opamp" => (OpAmps.Keys.ToList(), "LM358"),
            _ => (new List<string>(), ""),
        };
        var wanted = string.IsNullOrWhiteSpace(value) ? common : value.Trim();
        return all.FirstOrDefault(m => m.Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>One netlist line per transistor or op-amp, with its model.</summary>
    public static string Spice(CircuitPart p, Func<string, string> node)
    {
        var (id, type) = (p.Id, p.Type.ToLowerInvariant());
        var model = Model(type, p.Value)!;
        if (type is "npn" or "pnp")
            return $"Q{id} {node("C")} {node("B")} {node("E")} Q{id}m\n.model Q{id}m {type.ToUpperInvariant()}({(type == "npn" ? Npn : Pnp)[model]})";
        var a = OpAmps[model];
        const double gm = 1e-3;
        var c = gm / (2 * Math.PI * a.Band);
        string F(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
        var (inp, inn, vp, vn) = (node("IN+"), node("IN-"), node("V+"), node("V-"));
        // One pole (gain-bandwidth), limited current into it (slew rate), held between the rails; then the output,
        // which follows it with a limited current.
        var top = $"(V({vp}) - {F(a.High)})";
        var floor = $"(V({vn}) + {F(a.Low)})";
        return $"Ro{id}in {inp} {inn} 2e6\n" +
               $"Bo{id}g 0 {id}p I = {F(a.Slew * c)} * tanh({F(gm / (a.Slew * c))} * V({inp},{inn}))\n" +
               $"Ro{id}p {id}p 0 {F(a.Gain / gm)}\nCo{id}p {id}p 0 {F(c)}\n" +
               $"Bo{id}c {id}p 0 I = 0.1 * max(V({id}p) - {top}, 0) + 0.1 * min(V({id}p) - {floor}, 0)\n" +
               $"Bo{id}o 0 {node("OUT")} I = {F(a.Current)} * tanh((max(min(V({id}p), {top}), {floor}) - V({node("OUT")})) / {F(a.Current * 50)})";
    }

    // ---- measures

    public static bool IsMeasure(string type) => type is "gain" or "thd" or "lowcut" or "highcut";

    /// <summary>The signal the measure refers to: the source named in the check, else the first alternating one.</summary>
    public static CircuitPart? Input(CircuitDesign d, CircuitCheck c) =>
        d.Parts.FirstOrDefault(p => p.Type.Equals("vac", StringComparison.OrdinalIgnoreCase) &&
                                    (c.Text is not { Length: > 0 } t || p.Id.Equals(t, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Amplitude of the harmonics 1…9 of the signal, from samples at unequal times over whole periods.</summary>
    public static double[] Harmonics(IReadOnlyList<double> time, IReadOnlyList<double> values, double frequency)
    {
        var periods = Math.Floor((time[^1] - time[0]) * frequency + 0.01);
        var end = time[^1];
        var start = end - periods / frequency;
        var sum = new Complex[9];
        for (var i = 1; i < time.Count; i++)
        {
            var (t0, t1, v0, v1) = (time[i - 1], time[i], values[i - 1], values[i]);
            if (t1 <= start) continue;
            if (t0 < start) (v0, t0) = (v0 + (v1 - v0) * (start - t0) / (t1 - t0), start);
            for (var k = 1; k <= sum.Length; k++)
                sum[k - 1] += (v0 * Complex.FromPolarCoordinates(1, -2 * Math.PI * k * frequency * t0) +
                               v1 * Complex.FromPolarCoordinates(1, -2 * Math.PI * k * frequency * t1)) * ((t1 - t0) / 2);
        }
        return sum.Select(s => 2 * s.Magnitude / (end - start)).ToArray();
    }

    /// <summary>Where the gain falls 3 dB under its highest value, below and above; the ends of the sweep when it never does.</summary>
    public static (double Low, double High) Band(IReadOnlyList<double> frequency, IReadOnlyList<double> gain)
    {
        var top = 0;
        for (var i = 1; i < gain.Count; i++) if (gain[i] > gain[top]) top = i;
        var half = gain[top] / Math.Sqrt(2);
        double Edge(int step)
        {
            var i = top;
            while (i + step >= 0 && i + step < gain.Count && gain[i + step] >= half) i += step;
            if (i + step < 0 || i + step >= gain.Count) return frequency[i];
            // Between the last point above and the first one under, on a logarithmic frequency scale.
            var part = (gain[i] - half) / (gain[i] - gain[i + step]);
            return frequency[i] * Math.Pow(frequency[i + step] / frequency[i], part);
        }
        return (Edge(-1), Edge(1));
    }
}
