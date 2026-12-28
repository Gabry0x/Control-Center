using System.Net;
using System.Text;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Tests;

public class MeRgbwTests
{
    private const string Advert = "ffff000000000000000001" + "00"; // type 1 at byte 8 after the company id

    private sealed class Bridge(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<string> Writes = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("1", request.Headers.GetValues("X-Mergbw").Single());
                Writes.Add(Uri.UnescapeDataString(request.RequestUri!.Query));
            }
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Text(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8) };

    private static readonly SmartDevice Light = new()
    { Id = "esagoni", Name = "Esagoni", Provider = Providers.MeRgbw, Host = "192.168.1.40", Mac = "AA:BB:CC:00:00:01", DevType = 1 };

    private static string Hex(byte[] b) => Convert.ToHexString(b);

    [Fact] // frames captured from the app, published by the ha-mergbw-ble project
    public void Frames_match_the_captured_ones()
    {
        Assert.Equal("5501FF0601A3", Hex(MeRgbwDriver.PowerFrame(true)));
        Assert.Equal("5501FF0600A4", Hex(MeRgbwDriver.PowerFrame(false)));
        Assert.Equal("5503FF09007803E83C", Hex(MeRgbwDriver.ColorFrame(1, new Rgb(0, 255, 0))));
        Assert.Equal("5505FF0703E8B4", Hex(MeRgbwDriver.BrightnessFrame(1, 100)));
    }

    [Fact]
    public void Lamps_take_rgb_and_a_percentage()
    {
        Assert.Equal(new byte[] { 0x55, 0x03, 0xFF, 0x08, 255, 0, 0 }, MeRgbwDriver.ColorFrame(5, new Rgb(128, 0, 0))[..7]);
        Assert.Equal(new byte[] { 0x55, 0x05, 0xFF, 0x06, 40 }, MeRgbwDriver.BrightnessFrame(5, 40)[..5]);
    }

    [Fact]
    public void Discovery_reads_the_bridge_reply()
    {
        var found = MeRgbwDriver.ParseDiscovery(IPAddress.Parse("192.168.1.40"),
            "{\"mergbw\":1,\"lights\":[{\"mac\":\"AA:BB:CC:00:00:01\",\"name\":\"Hexagon Light\",\"adv\":\"" + Advert + "\"},{\"mac\":\"no\",\"name\":\"\",\"adv\":\"\"}]}").Single();
        Assert.Equal("MeRGBW 0001", found.Name);
        Assert.Equal(1, found.DevType);
        Assert.Empty(MeRgbwDriver.ParseDiscovery(IPAddress.Loopback, "not json"));
        Assert.Equal(5, MeRgbwDriver.TypeFromAdvert("ffff0000000000000000" + "05"));
    }

    [Fact]
    public async Task Commands_go_through_the_bridge_and_the_state_remembers_them()
    {
        var bridge = new Bridge(r => r.Method == HttpMethod.Get ? Text("{\"lights\":[{\"mac\":\"AA:BB:CC:00:00:01\"}]}") : Text("ok"));
        var driver = new MeRgbwDriver(new HttpClient(bridge));
        Assert.Null((await driver.GetStateAsync(Light, default)).On);

        await driver.SetColorAsync(Light, new Rgb(0, 255, 0), default);
        await driver.SetBrightnessAsync(Light, 40, default);

        Assert.Contains("data=5501FF0601A3,5503FF09007803E83C", bridge.Writes[0]);
        var state = await driver.GetStateAsync(Light, default);
        Assert.True(state.Online && state.On == true);
        Assert.Equal(40, state.Brightness);
        Assert.Equal("#00FF00", state.Color);
    }

    [Fact]
    public async Task Bridge_problems_are_explained()
    {
        var driver = new MeRgbwDriver(new HttpClient(new Bridge(_ => Text("La luce non si collega", HttpStatusCode.BadGateway))));
        var ex = await Assert.ThrowsAsync<SmartHomeException>(() => driver.SetPowerAsync(Light, true, default));
        Assert.Equal("La luce non si collega", ex.Message);
        var down = new MeRgbwDriver(new HttpClient(new Bridge(_ => throw new HttpRequestException("refused"))));
        await Assert.ThrowsAsync<SmartHomeException>(() => down.GetStateAsync(Light, default));
    }

    [Fact]
    public async Task Lights_behind_the_same_bridge_stay_separate()
    {
        var found = new[] { "01", "02" }.Select(n => new DiscoveredDevice
        { Provider = Providers.MeRgbw, Host = "192.168.1.40", Mac = "AA:BB:CC:00:00:" + n, Name = "MeRGBW 00" + n, DevType = 1 }).ToArray();
        var svc = new SmartHomeService(new SmartDeviceStore(null), new InMemorySecretVault(), new ISmartDriver[] { new Finder(found) });

        await svc.SyncAsync(default);
        await svc.SyncAsync(default);

        Assert.Equal(new[] { "MeRGBW 0001", "MeRGBW 0002" }, svc.Devices.Select(d => d.Name).Order());
        Assert.Throws<ArgumentException>(() => svc.Save(new SmartDeviceInput { Name = "x", Provider = Providers.MeRgbw, Host = "192.168.1.40" }));
    }

    private sealed class Finder(DiscoveredDevice[] found) : ISmartDriver
    {
        public string Provider => Providers.MeRgbw;
        public Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct) => Task.FromResult(new DeviceState());
        public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) => Task.CompletedTask;
        public Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct) => Task.CompletedTask;
        public Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct) => Task.CompletedTask;
        public Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct) => Task.FromResult<IReadOnlyList<DiscoveredDevice>>(found);
    }
}
