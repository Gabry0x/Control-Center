using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using PcControlCenter.Core.Platform;
using PcControlCenter.Plugins.Hardware;

namespace PcControlCenter.Tests;

/// <summary>LibreHardwareMonitor's web server (data.json), on simulated payloads shaped like the real ones (no real PC here).</summary>
public class LibreHardwareMonitorTests
{
    private static string S(string name, string type, string value, double raw, string id) =>
        $$"""{"id":1,"Text":"{{name}}","Min":"","Value":"{{value}}","Max":"","SensorId":"{{id}}","Type":"{{type}}","RawMin":0,"RawValue":{{raw.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"RawMax":0,"ImageURL":"images/transparent.png","Children":[]}""";
    private static string G(string text, string image, params string[] children) =>
        $$"""{"id":1,"Text":"{{text}}","Min":"","Value":"","Max":"","ImageURL":"images_icon/{{image}}","Children":[{{string.Join(",", children)}}]}""";
    private static string H(string text, string id, string image, params string[] children) =>
        $$"""{"id":1,"Text":"{{text}}","Min":"","Value":"","Max":"","HardwareId":"{{id}}","ImageURL":"images_icon/{{image}}","Children":[{{string.Join(",", children)}}]}""";

    /// <summary>Recent LHM (0.9.4+): Type, SensorId, HardwareId and RawValue present.</summary>
    internal static readonly string Modern = $$"""
        {"id":0,"Version":"0.9.4","Text":"Sensor","Min":"Min","Value":"Value","Max":"Max","ImageURL":"","Children":[
          {"id":1,"Text":"GABRY-PC","Min":"","Value":"","Max":"","ImageURL":"images_icon/computer.png","Children":[
            {{H("ASUS ROG STRIX B550-F", "/motherboard", "mainboard.png",
                H("Nuvoton NCT6798D", "/lpc/nct6798d/0", "chip.png",
                    G("Voltages", "voltage.png", S("Vcore", "Voltage", "1,256 V", 1.256, "/lpc/nct6798d/0/voltage/0"), S("+12V", "Voltage", "12,096 V", 12.096, "/lpc/nct6798d/0/voltage/1")),
                    G("Temperatures", "temperature.png", S("Motherboard", "Temperature", "34,0 °C", 34, "/lpc/nct6798d/0/temperature/0")),
                    G("Fans", "fan.png", S("CPU Fan", "Fan", "1180 RPM", 1180.4, "/lpc/nct6798d/0/fan/1"), S("Chassis Fan #1", "Fan", "820 RPM", 820, "/lpc/nct6798d/0/fan/2")),
                    G("Controls", "control.png", S("CPU Fan", "Control", "45,0 %", 45, "/lpc/nct6798d/0/control/1")))) }},
            {{H("AMD Ryzen 5 5600X", "/amdcpu/0", "cpu.png",
                G("Temperatures", "temperature.png", S("Core #1", "Temperature", "50,1 °C", 50.1, "/amdcpu/0/temperature/3"), S("Core (Tctl/Tdie)", "Temperature", "52,4 °C", 52.4, "/amdcpu/0/temperature/2")),
                G("Load", "load.png", S("CPU Total", "Load", "12,0 %", 12, "/amdcpu/0/load/0")),
                G("Powers", "power.png", S("Package", "Power", "48,2 W", 48.2, "/amdcpu/0/power/0"))) }},
            {{H("Intel UHD Graphics 770", "/gpu-intel-integrated/0", "intel.png",
                G("Load", "load.png", S("D3D 3D", "Load", "3,0 %", 3, "/gpu-intel-integrated/0/load/0"))) }},
            {{H("NVIDIA GeForce RTX 3070", "/gpu-nvidia/0", "nvidia.png",
                G("Temperatures", "temperature.png", S("GPU Hot Spot", "Temperature", "71,0 °C", 71, "/gpu-nvidia/0/temperature/2"), S("GPU Core", "Temperature", "61,0 °C", 61, "/gpu-nvidia/0/temperature/0")),
                G("Load", "load.png", S("GPU Core", "Load", "37,0 %", 37, "/gpu-nvidia/0/load/0")),
                G("Fans", "fan.png", S("GPU Fan 1", "Fan", "1500 RPM", 1500, "/gpu-nvidia/0/fan/1")),
                G("Data", "data.png", S("GPU Memory Used", "SmallData", "2048,0 MB", 2048, "/gpu-nvidia/0/smalldata/1")),
                G("Powers", "power.png", S("GPU Package", "Power", "120,5 W", 120.5, "/gpu-nvidia/0/power/0"))) }},
            {{H("Samsung SSD 980 PRO 1TB", "/nvme/0", "hdd.png",
                G("Temperatures", "temperature.png", S("Composite Temperature", "Temperature", "43,0 °C", 43, "/nvme/0/temperature/0"))) }}
          ]}]}
        """;

    /// <summary>Older LHM/OHM: only formatted strings in the PC's language, no Type/RawValue/HardwareId.</summary>
    private const string Legacy = """
        {"id":0,"Text":"Sensor","Min":"Min","Value":"Value","Max":"Max","ImageURL":"","Children":[
          {"id":1,"Text":"PC","Min":"","Value":"","Max":"","ImageURL":"images_icon/computer.png","Children":[
            {"id":2,"Text":"Intel Core i7-9700K","Min":"","Value":"","Max":"","ImageURL":"images_icon/cpu.png","Children":[
              {"id":3,"Text":"Temperatures","Min":"","Value":"","Max":"","ImageURL":"images_icon/temperature.png","Children":[
                {"id":4,"Text":"CPU Core #1","Min":"40,0 °C","Value":"45,5 °C","Max":"60,0 °C","ImageURL":"images/transparent.png","Children":[]},
                {"id":5,"Text":"CPU Package","Min":"40,0 °C","Value":"47,0 °C","Max":"60,0 °C","ImageURL":"images/transparent.png","Children":[]}]},
              {"id":6,"Text":"Fans","Min":"","Value":"","Max":"","ImageURL":"images_icon/fan.png","Children":[
                {"id":7,"Text":"Fan #1","Min":"","Value":"950 RPM","Max":"","ImageURL":"images/transparent.png","Children":[]}]}]},
            {"id":8,"Text":"WDC WD10EZEX","Min":"","Value":"","Max":"","ImageURL":"images_icon/hdd.png","Children":[
              {"id":9,"Text":"Temperatures","Min":"","Value":"","Max":"","ImageURL":"images_icon/temperature.png","Children":[
                {"id":10,"Text":"Temperature","Min":"","Value":"95,0 °F","Max":"","ImageURL":"images/transparent.png","Children":[]}]}]}]}]}
        """;

    [Fact]
    public void Modern_payload_gives_cpu_gpu_disk_and_fans()
    {
        var r = LhmParser.Parse(Modern);
        Assert.Equal(new[] { "cpu", "gpu", "gpu", "motherboard", "storage" }, r.Hardware.Select(h => h.Kind).Order().ToArray());
        Assert.Equal(52.4, r.CpuTemperature);
        Assert.Equal(48.2, r.CpuPower);
        Assert.Equal("NVIDIA GeForce RTX 3070", r.MainGpu!.Name);   // not the integrated GPU without temperatures
        Assert.Equal(61, r.GpuTemperature);
        Assert.Equal(71, r.GpuHotSpot);
        Assert.Equal(37, r.GpuLoad);
        Assert.Equal(2048, r.GpuMemoryUsedMb);
        Assert.Equal(3, r.Hardware.SelectMany(h => h.OfType("Fan")).Count());
    }

    [Fact]
    public void Legacy_payload_with_italian_decimals_and_fahrenheit()
    {
        var r = LhmParser.Parse(Legacy);
        Assert.Equal(47.0, r.CpuTemperature);
        Assert.Equal(950, r.Hardware.Single(h => h.Kind == "cpu").OfType("Fan").Single().Value);
        Assert.Equal(35, r.OfKind("storage").Single().OfType("Temperature").Single().Value, 3);
        Assert.Null(r.MainGpu);
    }

    [Theory]
    [InlineData("45,0 °C", 45.0)]
    [InlineData("1.256 V", 1.256)]
    [InlineData("1200 RPM", 1200.0)]
    [InlineData("212.0 °F", 100.0)]
    [InlineData("-", null)]
    [InlineData("", null)]
    public void Formatted_values(string text, double? expected) => Assert.Equal(expected, LhmParser.ParseFormatted(text));

    private sealed class Server(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(answer());
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    [Fact]
    public async Task Reads_server_and_caches_between_samples()
    {
        var server = new Server(() => Json(Modern));
        var time = new FakeTimeProvider();
        using var client = new LibreHardwareMonitorClient(handler: server, time: time);
        var a = await client.ReadAsync(TimeSpan.FromSeconds(1.5), default);
        var b = await client.ReadAsync(TimeSpan.FromSeconds(1.5), default);
        Assert.True(a.Ok);
        Assert.Null(a.Hint);
        Assert.Same(a, b);
        Assert.Equal(1, server.Calls);
        time.Advance(TimeSpan.FromSeconds(2));
        await client.ReadAsync(TimeSpan.FromSeconds(1.5), default);
        Assert.Equal(2, server.Calls);
    }

    [Fact]
    public async Task Not_running_hint_and_slow_retry()
    {
        var server = new Server(() => throw new HttpRequestException("Connection refused"));
        var time = new FakeTimeProvider();
        using var client = new LibreHardwareMonitorClient(handler: server, isRunning: () => false, time: time);
        var r = await client.ReadAsync(TimeSpan.FromSeconds(1.5), default);
        Assert.Equal("not_running", r.Status);
        Assert.Contains("Remote Web Server", r.Hint);
        Assert.Contains("amministratore", r.Hint);
        time.Advance(TimeSpan.FromSeconds(10));
        await client.ReadAsync(TimeSpan.FromSeconds(1.5), default);
        Assert.Equal(1, server.Calls); // no request on every sample while it is off
        time.Advance(LibreHardwareMonitorClient.RetryWhenMissing);
        await client.ReadAsync(TimeSpan.FromSeconds(1.5), default);
        Assert.Equal(2, server.Calls);
    }

    [Fact]
    public async Task Open_but_web_server_off()
    {
        using var client = new LibreHardwareMonitorClient(handler: new Server(() => throw new HttpRequestException("refused")), isRunning: () => true);
        var r = await client.ReadAsync(TimeSpan.Zero, default);
        Assert.Equal("web_server_off", r.Status);
        Assert.Contains("Run", r.Hint);
    }

    [Fact]
    public async Task Password_and_not_admin_hints()
    {
        using var locked = new LibreHardwareMonitorClient(handler: new Server(() => new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        Assert.Equal("auth_required", (await locked.ReadAsync(TimeSpan.Zero, default)).Status);

        // Without administrator rights LHM lists the hardware but no CPU temperature.
        var noTemps = Modern.Replace("\"Type\":\"Temperature\"", "\"Type\":\"Nothing\"");
        using var user = new LibreHardwareMonitorClient(handler: new Server(() => Json(noTemps)));
        var r = await user.ReadAsync(TimeSpan.Zero, default);
        Assert.True(r.Ok);
        Assert.Contains("amministratore", r.Hint);
    }

    [Fact]
    public void Snapshot_json_lists_fans_temperatures_and_skips_per_core_rows()
    {
        var report = LhmParser.Parse(Modern);
        var na = SensorReading.Missing("%", "x");
        var snap = new HardwareSnapshot(DateTimeOffset.UtcNow, na, new(52.4, "°C"), na, na, na, na, na, na, "cpu", "gpu", new LhmResult(report, "ok", null));
        var json = HardwarePlugin.ToJson(snap);
        var sensors = json["sensors"]!.AsObject();
        Assert.Equal("ok", sensors["status"]!.GetValue<string>());
        var temps = sensors["temperatures"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("Composite Temperature", temps);
        Assert.Equal(1, temps.Count(t => t.StartsWith("GPU")));
        Assert.Contains("Motherboard", temps);
        Assert.DoesNotContain("Core #1", temps);
        var fans = sensors["fans"]!.AsArray();
        Assert.Equal(3, fans.Count);
        Assert.Equal("GPU Fan 1", fans.Last()!["name"]!.GetValue<string>());
        Assert.Equal(43, sensors["summary"]!["hottestDisk"]!.GetValue<double>());
        Assert.Equal(2, sensors["voltages"]!.AsArray().Count);
    }

    [Fact]
    public void One_row_per_part_and_no_thresholds()
    {
        static string T(string name, string value, int i) =>
            $$"""{"Text":"{{name}}","Value":"{{value}}","SensorId":"/x/temperature/{{i}}","Type":"Temperature","RawValue":"{{value}}","Children":[]}""";
        var data = $$"""
            {"Text":"Sensor","Children":[{"Text":"PC","ImageURL":"images_icon/computer.png","Children":[
              {{H("NVIDIA GeForce RTX 2060", "/gpu-nvidia/0", "nvidia.png",
                  G("Temperatures", "temperature.png", T("GPU Core", "46,0 °C", 0), T("GPU Hot Spot", "59,3 °C", 2)))}},
              {{H("Example NVMe 240GB", "/nvme/1", "hdd.png",
                  G("Temperatures", "temperature.png", T("Composite Temperature", "34,0 °C", 0), T("Temperature #2", "33,9 °C", 2),
                      T("Warning Temperature", "83,0 °C", 10), T("Critical Temperature", "87,0 °C", 11)))}}]}]}
            """;
        var report = LhmParser.Parse(data);
        var na = SensorReading.Missing("%", "x");
        var snap = new HardwareSnapshot(DateTimeOffset.UtcNow, na, na, na, na, na, na, na, na, null, null, new LhmResult(report, "ok", null));
        var sensors = HardwarePlugin.ToJson(snap)["sensors"]!;
        var rows = sensors["temperatures"]!.AsArray();
        Assert.Equal(new[] { 46.0, 34.0 }, rows.Select(r => r!["value"]!.GetValue<double>()).ToArray());
        Assert.Equal("Hot Spot", rows[0]!["extra"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(59.3, rows[0]!["extra"]![0]!["value"]!.GetValue<double>());
        Assert.Null(rows[1]!["extra"]);
        Assert.Equal(34, sensors["summary"]!["hottestDisk"]!.GetValue<double>());
    }

    [Fact]
    public void Snapshot_json_without_lhm_carries_the_hint()
    {
        var na = SensorReading.Missing("%", "x");
        var snap = new HardwareSnapshot(DateTimeOffset.UtcNow, na, na, na, na, na, na, na, na, null, null, new LhmResult(null, "not_running", "Avvia LibreHardwareMonitor"));
        var sensors = HardwarePlugin.ToJson(snap)["sensors"]!.AsObject();
        Assert.Equal("not_running", sensors["status"]!.GetValue<string>());
        Assert.Equal("Avvia LibreHardwareMonitor", sensors["hint"]!.GetValue<string>());
        Assert.Null(sensors["fans"]);
    }
}
