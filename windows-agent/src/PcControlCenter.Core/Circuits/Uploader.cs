using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Circuits;

/// <summary>The <c>arduino-cli</c> command line (tests: fake).</summary>
public interface IArduinoCli
{
    Task<(bool Ok, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct);
}

public sealed class ArduinoCli : IArduinoCli
{
    private static string Program()
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Arduino CLI", "arduino-cli.exe");
        return OperatingSystem.IsWindows() && File.Exists(installed) ? installed : "arduino-cli";
    }

    public async Task<(bool Ok, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Program()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(8));
        try
        {
            using var p = Process.Start(psi)!;
            try
            {
                var output = p.StandardOutput.ReadToEndAsync(limit.Token);
                var error = p.StandardError.ReadToEndAsync(limit.Token);
                await p.WaitForExitAsync(limit.Token);
                return (p.ExitCode == 0, p.ExitCode == 0 ? await output : await error + await output);
            }
            catch (OperationCanceledException)
            {
                p.Kill(true);
                if (ct.IsCancellationRequested) throw;
                return (false, "arduino-cli ci sta mettendo troppo");
            }
        }
        catch (Win32Exception) { throw new InvalidOperationException("Per caricare sulla scheda serve arduino-cli: segui la guida in documentation/CIRCUITI.md"); }
    }
}

/// <summary>The program of a saved circuit and the board it is for.</summary>
public sealed record SavedSketch(string Name, string Board, string Fqbn, string Sketch);

/// <summary>Puts the program of the last circuit on the real board plugged into the USB port.</summary>
public sealed partial class Uploader(IArduinoCli cli, Func<string> folder)
{
    [GeneratedRegex(@"^(COM\d{1,3}|/dev/(tty|cu\.)[A-Za-z0-9._-]+)$")]
    private static partial Regex PortName();

    /// <summary>The newest project with a program; null when there is none.</summary>
    public SavedSketch? Latest(string? id = null)
    {
        var dir = folder();
        if (!Directory.Exists(dir)) return null;
        var chosen = id is null ? null : new FileInfo(Path.Combine(dir, Path.GetFileName(id) + ".vlx"));
        var files = chosen is { Exists: true } ? new[] { chosen }
            : new DirectoryInfo(dir).GetFiles("*.vlx").OrderByDescending(f => f.LastWriteTimeUtc).Take(1).ToArray();
        foreach (var file in files)
        {
            try
            {
                var o = JsonNode.Parse(File.ReadAllText(file.FullName));
                var kind = (o?["boards"] as JsonArray)?.FirstOrDefault()?["boardKind"]?.ToString();
                var sketch = (o?["fileGroups"] as JsonObject)?.FirstOrDefault().Value?[0]?["content"]?.ToString();
                if (Circuit.BoardOfKind(kind) is { } b && sketch is not null)
                    return new SavedSketch(o!["name"]?.ToString() ?? "Circuito", b.Board, b.Fqbn, sketch);
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidOperationException) { }
        }
        return null;
    }

    /// <summary>Compiles and uploads; returns the port used.</summary>
    public async Task<string> UploadAsync(SavedSketch s, string? port, CancellationToken ct)
    {
        if (port is not null && !PortName().IsMatch(port)) throw new InvalidOperationException("Nome di porta non valido (per esempio COM3)");
        port ??= await PortAsync(s.Fqbn, ct);
        var dir = Directory.CreateTempSubdirectory("pcc-sketch-").FullName;
        try
        {
            // arduino-cli wants the .ino in a folder with its name.
            var sketch = Directory.CreateDirectory(Path.Combine(dir, "sketch")).FullName;
            await File.WriteAllTextAsync(Path.Combine(sketch, "sketch.ino"), s.Sketch, ct);
            var (built, words) = await cli.RunAsync(new[] { "compile", "--fqbn", s.Fqbn, sketch }, ct);
            if (!built) throw new InvalidOperationException("Il programma non compila sul PC (manca il pacchetto della scheda o una libreria?): " + Short(words));
            var (sent, why) = await cli.RunAsync(new[] { "upload", "-p", port, "--fqbn", s.Fqbn, sketch }, ct);
            // Many Nano clones have the old bootloader.
            if (!sent && s.Board == "nano")
            {
                var old = s.Fqbn.Replace("cpu=atmega328", "cpu=atmega328old");
                if ((await cli.RunAsync(new[] { "compile", "--fqbn", old, sketch }, ct)).Ok)
                    (sent, why) = await cli.RunAsync(new[] { "upload", "-p", port, "--fqbn", old, sketch }, ct);
            }
            return sent ? port : throw new InvalidOperationException($"Caricamento su {port} non riuscito: {Short(why)}");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The port where the board is: the one arduino-cli recognises, else the only USB serial port.</summary>
    private async Task<string> PortAsync(string fqbn, CancellationToken ct)
    {
        var (ok, output) = await cli.RunAsync(new[] { "board", "list", "--format", "json" }, ct);
        JsonNode? o = null;
        if (ok)
            try { o = JsonNode.Parse(output); } catch (JsonException) { }
        var ports = (o as JsonArray ?? o?["detected_ports"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(x => (
            Address: x["port"]?["address"]?.ToString() ?? "",
            Usb: x["port"]?["properties"]?["vid"] is not null,
            Boards: (x["matching_boards"] as JsonArray ?? new JsonArray()).Select(b => b?["fqbn"]?.ToString()).ToList()))
            .Where(x => PortName().IsMatch(x.Address)).ToList();
        var basic = string.Join(':', fqbn.Split(':').Take(3));
        var found = ports.Where(p => p.Boards.Contains(basic)).ToList();
        if (found.Count == 0) found = ports.Where(p => p.Usb).ToList();
        return found.Count switch
        {
            1 => found[0].Address,
            0 => throw new InvalidOperationException("Non vedo nessuna scheda collegata via USB (controlla il cavo: alcuni caricano soltanto)"),
            _ => throw new InvalidOperationException($"Ci sono più schede ({string.Join(", ", found.Select(p => p.Address))}): dimmi quale porta usare"),
        };
    }

    private static string Short(string s) => s.Trim() is var t && t.Length > 400 ? "…" + t[^400..] : t;
}
