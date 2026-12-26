using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PcControlCenter.Agent.Api;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Browser;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Macros;
using PcControlCenter.Core.Security;

namespace PcControlCenter.Tests;

/// <summary>Aurora on the Linux server: the main PC does what only it can, and nothing breaks while it is off.</summary>
public class ServerModeTests
{
    private static string Temp() => Directory.CreateTempSubdirectory("pcc-server").FullName;

    private static ActionTypeDescriptor Type(string type, string plugin) =>
        new() { Type = type, Title = type, Category = "test", PluginId = plugin };

    private sealed class FakePc : HttpMessageHandler
    {
        public bool Off;
        public bool AsksConfirmation;
        public List<(string Path, string Body, string? Token)> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Off) throw new HttpRequestException("off");
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((path, body, request.Headers.Authorization?.Parameter));
            object answer = path switch
            {
                "/api/v1/pair" => new { token = "pc-token", agent = new { name = "PC-finto" } },
                "/api/v1/network/wake" => new { macs = new[] { "02:00:00:00:00:02" } },
                "/api/v1/actions/types" => new[] { Type("audio.mute", "com.pcc.audio"), Type("web.open", "com.pcc.web"), Type("web.search", "com.pcc.web"), Type("reminders.set", "com.pcc.reminders") },
                "/api/v1/actions/execute" => AsksConfirmation && !body.Contains("\"confirmationToken\":\"t1\"")
                    ? new ActionResult { Status = ActionStatus.ConfirmationRequired, ConfirmationToken = "t1", Message = "Sicuro?" }
                    : ActionResult.Ok("fatto sul PC"),
                _ => new { },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(answer, JsonOptions.Default), Encoding.UTF8, "application/json") };
        }
    }

    private static async Task<(MainPc Pc, FakePc Fake)> Linked()
    {
        var fake = new FakePc();
        var pc = new MainPc(Temp(), fake);
        await pc.LinkAsync("192.0.2.10", 5287, "123456", "AB", default);
        return (pc, fake);
    }

    [Fact]
    public async Task Linked_pc_actions_run_there_with_its_token_and_server_modules_stay_here()
    {
        var (pc, fake) = await Linked();
        Assert.Equal("PC-finto", pc.Settings!.Name);
        Assert.True(await pc.RefreshCatalogAsync(default));
        Assert.Equal(new[] { "audio.mute", "web.open" }, pc.Catalog.Select(d => d.Type));

        var engine = new ActionEngine(new DefaultSourcePolicy(new()), new ConfirmationService(), new InMemoryAuditLog());
        engine.SetRemote(pc.Handlers());
        var result = await engine.ExecuteAsync(new ActionRequest { Action = new ActionDefinition { Type = "audio.mute" } });
        Assert.Equal("fatto sul PC", result.Message);
        Assert.Equal("pc-token", fake.Calls.Last().Token);
    }

    [Fact]
    public async Task With_the_pc_off_its_actions_are_still_known_and_say_so()
    {
        var fake = new FakePc();
        var dir = Temp();
        var pc = new MainPc(dir, fake);
        await pc.LinkAsync("192.0.2.10", 5287, "123456", "AB", default);
        await pc.RefreshCatalogAsync(default);

        // A restart with the PC off: the actions are remembered.
        fake.Off = true;
        var again = new MainPc(dir, fake);
        Assert.Contains(again.Catalog, d => d.Type == "audio.mute");
        var result = await again.ExecuteAsync(new ActionDefinition { Type = "audio.mute" }, ActionSource.Ai, false, default);
        Assert.Equal(MainPc.OffMessage, result.Message);
        Assert.False(result.IsSuccess);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public async Task A_confirmation_asked_by_the_pc_needs_the_users_yes(bool alreadyConfirmed, bool yes, bool runs)
    {
        var (pc, fake) = await Linked();
        fake.AsksConfirmation = true;
        pc.Confirm = (_, _) => Task.FromResult(yes);
        var result = await pc.ExecuteAsync(new ActionDefinition { Type = "audio.mute" }, ActionSource.Ai, alreadyConfirmed, default);
        Assert.Equal(runs, result.IsSuccess);
    }

    [Theory]
    [InlineData("accendi il pc", "wake_pc")]
    [InlineData("accendi il computer fisso", "wake_pc")]
    [InlineData("fammi vedere le schede", "show_browser_on_pc")]
    [InlineData("mostrami il carrello sul PC", "show_browser_on_pc")]
    public void Asking_for_the_server_tools_offers_them_to_the_model(string request, string tool)
    {
        var schema = new System.Text.Json.Nodes.JsonObject();
        var all = new[] { new PcControlCenter.Core.Ai.AiToolDefinition(tool, "x", "t.t", false, RiskLevel.Safe, "system", schema) };
        Assert.Contains(ToolSelector.Select(all, request, Array.Empty<string>()), t => t.Name == tool);
        Assert.Null(IntentRouter.Route(request));
    }

    [Fact]
    public async Task Macros_wait_for_the_pc()
    {
        var engine = new ActionEngine(new DefaultSourcePolicy(new()), new ConfirmationService(), new InMemoryAuditLog());
        engine.Register(new MacroRunHandler(new PcMacroStore(Path.Combine(Temp(), "macros.json"))) { Unavailable = _ => Task.FromResult<string?>(MainPc.OffMessage) });
        var result = await engine.ExecuteAsync(new ActionRequest { Action = new ActionDefinition { Type = "macro.run", Parameters = new() { ["macro"] = "x" } } });
        Assert.Equal(MainPc.OffMessage, result.Message);
    }

    [Fact]
    public async Task Linked_by_tailscale_address_the_pc_itself_says_which_card_to_wake()
    {
        var pc = new MainPc(Temp(), new FakePc());
        var linked = await pc.LinkAsync("100.64.0.10", 5287, "123456", "AB", default);
        Assert.Equal("02:00:00:00:00:02", linked.Mac);
    }

    [Fact]
    public void The_wired_card_in_use_is_woken_and_the_packet_goes_to_the_home_network()
    {
        NetworkCard Card(string name, NetworkInterfaceType type, bool gateway, int n) => new(name, name, type, gateway, $"02:00:00:00:00:0{n}");
        Assert.Equal(new[] { "02:00:00:00:00:03", "02:00:00:00:00:01" }, NetworkCards.WakeAddresses(new[]
        {
            Card("Ethernet 2", NetworkInterfaceType.Ethernet, false, 1),
            Card("vEthernet (WSL)", NetworkInterfaceType.Ethernet, true, 2),
            Card("Ethernet", NetworkInterfaceType.Ethernet, true, 3),
            Card("Wi-Fi", NetworkInterfaceType.Wireless80211, true, 4),
            Card("Tailscale", NetworkInterfaceType.Unknown, false, 5),
        }));

        Assert.Equal(new[] { "255.255.255.255", "192.168.1.255" }, MainPc.Broadcasts(new[]
        {
            (IPAddress.Parse("192.168.1.20"), IPAddress.Parse("255.255.255.0")),
            (IPAddress.Parse("100.64.0.2"), IPAddress.Parse("255.255.255.255")),
        }).Select(a => a.ToString()));
    }

    [Fact]
    public void Wake_on_lan_packet_and_address_of_the_pc()
    {
        var packet = MainPc.MagicPacket("02:00:00:00:00:01");
        Assert.Equal(102, packet.Length);
        Assert.All(packet.Take(6), b => Assert.Equal(0xFF, b));
        Assert.Equal(1, packet[^1]);
        Assert.Throws<FormatException>(() => MainPc.MagicPacket("02:00"));

        var arp = Path.Combine(Temp(), "arp");
        File.WriteAllText(arp, "IP address HW type Flags HW address Mask Device\n192.0.2.10 0x1 0x2 02:00:00:00:00:01 * eth0\n");
        Assert.Equal("02:00:00:00:00:01", MainPc.MacOf("192.0.2.10", arp));
        Assert.Null(MainPc.MacOf("192.0.2.11", arp));
    }

    [Fact]
    public void Secrets_are_encrypted_outside_windows_and_old_plain_files_still_open()
    {
        if (OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Temp(), "secret.bin");
        SecretProtector.WriteProtected(path, "chiave-finta-di-prova"u8.ToArray());
        var stored = File.ReadAllBytes(path);
        Assert.DoesNotContain("chiave-finta", Encoding.UTF8.GetString(stored));
        Assert.Equal("chiave-finta-di-prova"u8.ToArray(), SecretProtector.ReadProtected(path));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

        stored[^1] ^= 1;
        File.WriteAllBytes(path, stored);
        Assert.ThrowsAny<CryptographicException>(() => SecretProtector.ReadProtected(path));

        File.WriteAllText(path, "vecchio");
        Assert.Equal("vecchio"u8.ToArray(), SecretProtector.ReadProtected(path));
    }

    [Fact]
    public void Live_view_serves_only_its_own_files()
    {
        var root = Temp();
        var web = Directory.CreateDirectory(Path.Combine(root, "novnc")).FullName;
        File.WriteAllText(Path.Combine(web, "vnc.html"), "x");
        File.WriteAllText(Path.Combine(root, "segreto"), "x");
        var view = new LiveView(web, 5900);
        Assert.True(view.Available);
        Assert.NotNull(view.FileFor("vnc.html"));
        Assert.Null(view.FileFor("../segreto"));
        Assert.Null(view.FileFor(Path.Combine(root, "segreto")));
        Assert.NotEqual(view.NewLink(), view.NewLink());
    }

    [Fact]
    public async Task A_browser_nobody_uses_is_closed_on_the_server()
    {
        if (Environment.GetEnvironmentVariable("PCC_BROWSER") is not { Length: > 0 } exe) return;
        var watching = true;
        var launcher = new CdpBrowserLauncher(Temp(), () => exe)
        {
            ExtraArguments = ["--headless=new", "--no-sandbox"],
            CloseAfterIdle = TimeSpan.FromMilliseconds(400),
            InUse = () => watching,
        };
        var browser = await launcher.LaunchAsync(default);
        browser.KeepOpen = true;
        await browser.DisposeAsync();
        await Task.Delay(1200);
        await using (var again = await launcher.LaunchAsync(default)) // still there while somebody watches
        {
            Assert.Same(browser, again);
            again.KeepOpen = true;
        }
        watching = false;
        await Task.Delay(1500);
        await using var fresh = await launcher.LaunchAsync(default);
        Assert.NotSame(browser, fresh);
    }
}
