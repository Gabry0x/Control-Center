using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using PcControlCenter.Plugins.SmartHome;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Packet formats checked against values from the protocols' reference implementations.</summary>
public class SmartHomeProtocolTests
{
    [Fact]
    public void Magic_home_packets_have_the_documented_bytes_and_checksums()
    {
        Assert.Equal(new byte[] { 0x81, 0x8A, 0x8B, 0x96 }, MagicHomeDriver.QueryPacket());
        Assert.Equal(new byte[] { 0x71, 0x23, 0x0F, 0xA3 }, MagicHomeDriver.PowerPacket(true));
        Assert.Equal(new byte[] { 0x71, 0x24, 0x0F, 0xA4 }, MagicHomeDriver.PowerPacket(false));
        // 8-byte RGB(W): 31 R G B W mode 0F cs
        Assert.Equal(new byte[] { 0x31, 0xFF, 0x00, 0x00, 0x00, 0xF0, 0x0F, 0x2F }, MagicHomeDriver.LevelsPacket(false, new Rgb(255, 0, 0), 0, 0, 0xF0));
        Assert.Equal(9 + 0, MagicHomeDriver.LevelsPacket(true, new Rgb(1, 2, 3), 4, 5, 0x0F).Length);

        var status = MagicHomeDriver.ParseStatus(new byte[] { 0x81, 0x25, 0x23, 0x61, 0x21, 0x10, 0x10, 0x20, 0x30, 0x00, 0x09, 0x00, 0x0F, 0x00 });
        Assert.True(status.On);
        Assert.Equal(new Rgb(0x10, 0x20, 0x30), status.Rgb);
        Assert.Equal(0x25, status.Model);

        var d = MagicHomeDriver.ParseDiscovery("192.168.1.23,ACCF23A1B2C3,AK001-ZJ2147");
        Assert.Equal("192.168.1.23", d!.Host);
        Assert.Equal("AC:CF:23:A1:B2:C3", d.Mac);
        Assert.Null(MagicHomeDriver.ParseDiscovery("+ok"));
    }

    [Fact]
    public void Colours_convert_between_rgb_hsv_and_hex()
    {
        Assert.True(Rgb.TryParse("#ff8000", out var orange));
        Assert.Equal("#FF8000", orange.Hex);
        var (h, s, v) = orange.ToHsv();
        Assert.Equal(30, h, 0);
        Assert.Equal(1, s, 2);
        Assert.Equal(1, v, 2);
        Assert.Equal(orange, Rgb.FromHsv(h, s, v));
        Assert.True(Rgb.TryParse("0F0", out var green));
        Assert.Equal(new Rgb(0, 255, 0), green);
        Assert.False(Rgb.TryParse("rosso", out _));
        var warm = Rgb.FromKelvin(2700);
        Assert.True(warm.R == 255 && warm.B < warm.G);
    }

    [Fact]
    public void Klap_session_encrypts_signs_and_decrypts_with_the_sequence_number()
    {
        var local = RandomNumberGenerator.GetBytes(16);
        var remote = RandomNumberGenerator.GetBytes(16);
        var auth = TapoDriver.AuthHashV2("me@example.com", "secret");
        var client = new KlapSession(local, remote, auth);
        var device = new KlapSession(local, remote, auth);
        var start = client.Seq;
        var (body, seq) = client.Encrypt("""{"method":"get_device_info"}""");
        Assert.Equal(start + 1, seq);
        Assert.Equal("""{"method":"get_device_info"}""", device.Decrypt(body, seq));
        // Signature = sha256(ldk-derived sig + seq + ciphertext)
        Assert.Equal(32 + 32, body.Length);
        Assert.Equal(32, SHA256.HashData(Encoding.UTF8.GetBytes("x")).Length);
        Assert.Equal(32, TapoDriver.AuthHashV2("a", "b").Length);
        Assert.Equal(16, TapoDriver.AuthHashV1("a", "b").Length);
    }

    [Fact]
    public void Tapo_device_info_becomes_state_with_capabilities()
    {
        var bulb = TapoDriver.ParseInfo(O(("device_on", true), ("brightness", 40), ("hue", 120), ("saturation", 100), ("color_temp", 0)));
        Assert.True(bulb.On);
        Assert.Equal(40, bulb.Brightness);
        Assert.Equal("#00FF00", bulb.Color);
        Assert.Equal("color", bulb.Mode);
        Assert.Contains(Capabilities.Color, bulb.Capabilities);
        var plug = TapoDriver.ParseInfo(O(("device_on", false)));
        Assert.Equal(new[] { Capabilities.Power }, plug.Capabilities);
        Assert.False(plug.On);

        var packet = TapoDriver.DiscoveryPacket("KEY", 1234);
        Assert.Equal(2, packet[0]);
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2)));
        var check = (byte[])packet.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(check.AsSpan(12), 0x5A6B7C8D);
        Assert.Equal(Crc32.Compute(check), BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(12)));
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8)); // standard check value
    }

    [Fact]
    public void Broadlink_packets_round_trip_and_hello_replies_parse()
    {
        var key = Convert.FromHexString("097628343fe99e23765c1513accf8b02");
        var payload = Encoding.ASCII.GetBytes("hello broadlink!!");
        var packet = BroadlinkDriver.BuildPacket(0x5213, 0x6A, 0x8001, new byte[6], 7, key, payload);
        Assert.Equal(0x38 + 32, packet.Length);
        Assert.Equal(new byte[] { 0x5a, 0xa5, 0xaa, 0x55, 0x5a, 0xa5, 0xaa, 0x55 }, packet[..8]);
        var sum = 0xBEAF;
        var zeroed = (byte[])packet.Clone();
        zeroed[0x20] = 0; zeroed[0x21] = 0;
        foreach (var b in zeroed) sum += b;
        Assert.Equal((ushort)sum, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(0x20)));
        Assert.Equal(payload, BroadlinkDriver.Decrypt(key, packet.AsSpan(0x38))[..payload.Length]);
        Assert.True(BroadlinkDriver.UsesLengthPrefix(0x5213));
        Assert.False(BroadlinkDriver.UsesLengthPrefix(0x2737));

        var hello = BroadlinkDriver.HelloPacket(new IPEndPoint(IPAddress.Parse("192.168.1.10"), 5000), new DateTimeOffset(2026, 11, 25, 21, 30, 0, TimeSpan.FromHours(1)));
        Assert.Equal(new byte[] { 10, 1, 168, 192 }, hello[0x18..0x1C]);
        Assert.Equal(6, hello[0x26]);

        var reply = new byte[0x80];
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(0x34), 0x520B);
        new byte[] { 0x66, 0x55, 0x44, 0x33, 0x22, 0x11 }.CopyTo(reply, 0x3A);
        Encoding.UTF8.GetBytes("Salotto").CopyTo(reply, 0x40);
        var found = BroadlinkDriver.ParseHello("192.168.1.40", reply)!;
        Assert.Equal("11:22:33:44:55:66", found.Mac);
        Assert.Equal("Salotto", found.Name);
        Assert.Equal(0x520B, found.DevType);
        Assert.Null(found.Note);

        Assert.Equal(new byte[] { 0x26, 0x00 }, BroadlinkDriver.ParseCode("2600"));
        Assert.Equal(new byte[] { 1, 2, 3 }, BroadlinkDriver.ParseCode("AQID"));
    }

    [Theory]
    [InlineData("3.3")]
    [InlineData("3.4")]
    [InlineData("3.5")]
    public void Tuya_frames_round_trip(string version)
    {
        var key = Encoding.ASCII.GetBytes("0123456789abcdef");
        var json = Encoding.UTF8.GetBytes("""{"dps":{"1":true}}""");
        var frame = TuyaProtocol.Pack(version, key, 5, TuyaProtocol.Control, json);
        Assert.Equal(frame.Length, TuyaProtocol.FrameLength(frame));
        var back = TuyaProtocol.Unpack(version, key, frame);
        Assert.Equal(5u, back.Seq);
        Assert.Equal(TuyaProtocol.Control, back.Cmd);
        Assert.Equal(json, back.Payload);
        if (version != "3.3")
            Assert.Throws<SmartHomeException>(() => TuyaProtocol.Unpack(version, Encoding.ASCII.GetBytes("fedcba9876543210"), frame));
    }

    [Fact]
    public void Tuya_33_replies_with_return_code_and_version_header_are_decoded()
    {
        var key = Encoding.ASCII.GetBytes("0123456789abcdef");
        var cipher = TuyaProtocol.EcbEncrypt(key, Encoding.UTF8.GetBytes("""{"devId":"x","dps":{"1":false}}"""));
        var payload = KlapConcat(new byte[4], Encoding.ASCII.GetBytes("3.3"), new byte[12], cipher);
        var frame = TuyaProtocol.Frame55AA(9, TuyaProtocol.Status, payload, null);
        var f = TuyaProtocol.Unpack("3.3", key, frame);
        Assert.Equal("""{"devId":"x","dps":{"1":false}}""", Encoding.UTF8.GetString(f.Payload));

        // UDP broadcast on 6667: ECB with md5("yGAdlopoPVldABfn")
        var bc = TuyaProtocol.Frame55AA(0, 0x13, KlapConcat(new byte[4], TuyaProtocol.EcbEncrypt(TuyaProtocol.UdpKey,
            Encoding.UTF8.GetBytes("""{"ip":"192.168.1.77","gwId":"bf1234567890abcdef","version":"3.4"}"""))), null);
        var dev = new TuyaDriver(new InMemorySecretVault()).ParseBroadcast(bc, "192.168.1.77")!;
        Assert.Equal("bf1234567890abcdef", dev.TuyaId);
        Assert.Equal("3.4", dev.TuyaVersion);
        Assert.NotNull(dev.Note); // no local key yet
    }

    [Fact]
    public void Tuya_layouts_values_and_cloud_codes_map_to_roles()
    {
        var v2 = TuyaDriver.Layout(new SmartDevice(), O(("20", true), ("21", "colour"), ("22", 500), ("24", "007803e803e8")));
        Assert.Equal("20", v2["power"]);
        Assert.Equal("1000", v2["scale"]);
        var state = TuyaDriver.StateFrom(v2, O(("20", true), ("21", "colour"), ("22", 500), ("24", "007803e801f4")));
        Assert.Equal("#00FF00", state.Color);
        Assert.Equal(50, state.Brightness);
        Assert.Equal("color", state.Mode);
        var v1 = TuyaDriver.Layout(new SmartDevice(), O(("1", true), ("2", "white"), ("3", 255)));
        Assert.Equal("255", v1["scale"]);
        Assert.Equal(100, TuyaDriver.StateFrom(v1, O(("1", true), ("2", "white"), ("3", 255))).Brightness);
        var plug = TuyaDriver.Layout(new SmartDevice(), O(("1", false), ("9", 0)));
        Assert.False(TuyaDriver.IsLightLayout(plug));

        Assert.Equal(10, TuyaDriver.BrightnessToDp(1, 1000));
        Assert.Equal(1000, TuyaDriver.BrightnessToDp(100, 1000));
        Assert.Equal(255, TuyaDriver.BrightnessToDp(100, 255));
        Assert.Equal("007803e801f4", TuyaDriver.EncodeColor(new Rgb(0, 255, 0), 0.5, 1000));
        Assert.Equal(new Rgb(255, 0, 0), TuyaDriver.DecodeColor(TuyaDriver.EncodeColor(new Rgb(255, 0, 0), 1, 255), 255)!.Value.Full);

        var map = TuyaCloud.DpsFromCodes(new JsonArray(O(("code", "switch_led"), ("dp_id", 20)), O(("code", "bright_value_v2"), ("dp_id", 22)), O(("code", "colour_data_v2"), ("dp_id", 24))))!;
        Assert.Equal("20", map["power"]);
        Assert.Equal("22", map["brightness"]);
        Assert.Equal("1000", map["scale"]);
        Assert.Null(TuyaCloud.DpsFromCodes(new JsonArray(O(("code", "battery"), ("dp_id", 3)))));
        Assert.Equal(64, TuyaCloud.Sign("secret", "id", null, "1", "", "GET", "", "/v1.0/token?grant_type=1").Length);
    }

    internal static byte[] KlapConcat(params byte[][] parts) => KlapSession.Concat(parts);
}

/// <summary>Drivers against simulated devices on localhost (same protocol code on both ends).</summary>
public class SmartHomeDeviceSimulationTests
{
    [Theory]
    [InlineData("3.3")]
    [InlineData("3.4")]
    [InlineData("3.5")]
    public async Task Tuya_driver_queries_and_controls_a_simulated_light(string version)
    {
        const string localKey = "0123456789abcdef";
        var dps = O(("20", false), ("21", "white"), ("22", 1000), ("23", 0), ("24", "000003e803e8"));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, TuyaDriver.Port);
        listener.Start();
        var server = FakeTuyaDevice(listener, version, Encoding.ASCII.GetBytes(localKey), dps, cts.Token);
        try
        {
            var vault = new InMemorySecretVault();
            vault.Set(SecretKeys.TuyaLocalKey("bf00000000000000000a"), localKey);
            var driver = new TuyaDriver(vault);
            var device = new SmartDevice { Id = "l", Name = "Lampada", Provider = Providers.Tuya, Host = "127.0.0.1", TuyaId = "bf00000000000000000a", TuyaVersion = version };

            var state = await driver.GetStateAsync(device, cts.Token);
            Assert.True(state.Online);
            Assert.False(state.On);
            Assert.Equal(100, state.Brightness);

            await driver.SetColorAsync(device, new Rgb(255, 0, 0), cts.Token);
            Assert.True(dps["20"]!.GetValue<bool>());
            Assert.Equal("colour", dps["21"]!.ToString());
            Assert.Equal("000003e803e8", dps["24"]!.ToString());

            await driver.SetBrightnessAsync(device, 50, cts.Token);
            Assert.Equal("000003e801f4", dps["24"]!.ToString());

            vault.Set(SecretKeys.TuyaLocalKey("bf00000000000000000a"), "ffffffffffffffff");
            await Assert.ThrowsAnyAsync<SmartHomeException>(() => driver.GetStateAsync(device, cts.Token));
        }
        finally
        {
            cts.Cancel();
            listener.Stop();
            try { await server; } catch { }
        }
    }

    private static async Task FakeTuyaDevice(TcpListener listener, string version, byte[] localKey, JsonObject dps, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            var s = client.GetStream();
            var key = localKey;
            byte[]? localNonce = null, remoteNonce = null;
            uint seq = 100;
            try
            {
                while (true)
                {
                    var head = new byte[4];
                    if (await s.ReadAsync(head, ct) < 4) break;
                    var prefix = BinaryPrimitives.ReadUInt32BigEndian(head);
                    var rest = new byte[prefix == TuyaProtocol.Prefix6699 ? 14 : 12];
                    await s.ReadExactlyAsync(rest, ct);
                    var header = KlapSession.Concat(head, rest);
                    var body = new byte[TuyaProtocol.FrameLength(header) - header.Length];
                    await s.ReadExactlyAsync(body, ct);
                    TuyaProtocol.Frame f;
                    try { f = TuyaProtocol.Unpack(version, key, KlapSession.Concat(header, body)); }
                    catch (SmartHomeException) { break; } // wrong key: a real device drops the connection
                    byte[] reply;
                    switch (f.Cmd)
                    {
                        case TuyaProtocol.SessKeyNegStart:
                            localNonce = f.Payload[..16];
                            remoteNonce = RandomNumberGenerator.GetBytes(16);
                            reply = TuyaProtocol.Pack(version, key, seq++, TuyaProtocol.SessKeyNegResp, KlapSession.Concat(remoteNonce, HMACSHA256.HashData(localKey, localNonce)));
                            break;
                        case TuyaProtocol.SessKeyNegFinish:
                            Assert.Equal(HMACSHA256.HashData(localKey, remoteNonce!), f.Payload[..32]);
                            key = TuyaProtocol.SessionKey(version, localKey, localNonce!, remoteNonce!);
                            continue;
                        default:
                            var set = TuyaDriver.ExtractDps(Encoding.UTF8.GetString(f.Payload));
                            if (set is not null && f.Cmd is TuyaProtocol.Control or TuyaProtocol.ControlNew)
                                foreach (var (k, v) in set) dps[k] = v?.DeepClone();
                            var status = new JsonObject { ["devId"] = "bf00000000000000000a", ["dps"] = dps.DeepClone() }.ToJsonString();
                            var payload = Encoding.UTF8.GetBytes(status);
                            reply = version == "3.3" && f.Cmd == TuyaProtocol.DpQuery
                                ? TuyaProtocol.Frame55AA(seq++, f.Cmd, KlapSession.Concat(new byte[4], TuyaProtocol.EcbEncrypt(key, payload)), null)
                                : TuyaProtocol.Pack(version, key, seq++, f.Cmd, payload);
                            break;
                    }
                    await s.WriteAsync(reply, ct);
                }
            }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task Magic_home_driver_reads_and_sets_colour_on_a_simulated_controller()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, MagicHomeDriver.Port);
        listener.Start();
        var received = new List<byte[]>();
        byte r = 0, g = 0, b = 255; var on = true;
        var server = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                using var c = await listener.AcceptTcpClientAsync(cts.Token);
                var s = c.GetStream();
                var buf = new byte[32];
                var n = await s.ReadAsync(buf, cts.Token);
                var p = buf[..n];
                lock (received) received.Add(p);
                if (p[0] == 0x81)
                    await s.WriteAsync(MagicHomeDriver.WithChecksum(0x81, 0x33, on ? (byte)0x23 : (byte)0x24, 0x61, 0x21, 0x10, r, g, b, 0, 9, 0, 0x0F), cts.Token);
                else if (p[0] == 0x31) { r = p[1]; g = p[2]; b = p[3]; }
                else if (p[0] == 0x71) on = p[1] == 0x23;
            }
        });
        try
        {
            var d = new SmartDevice { Id = "mh", Name = "Strip", Provider = Providers.MagicHome, Host = "127.0.0.1" };
            var drv = new MagicHomeDriver();
            var st = await drv.GetStateAsync(d, cts.Token);
            Assert.True(st.On);
            Assert.Equal("#0000FF", st.Color);
            Assert.Equal(100, st.Brightness);

            await drv.SetBrightnessAsync(d, 50, cts.Token);
            await Task.Delay(150); // the controller sends no reply to level changes
            Assert.Equal((0, 0, 128), ((int)r, (int)g, (int)b));
            await drv.SetColorAsync(d, new Rgb(255, 0, 0), cts.Token); // keeps the 50% level
            await Task.Delay(150);
            Assert.Equal((128, 0, 0), ((int)r, (int)g, (int)b));
            await drv.SetPowerAsync(d, false, cts.Token);
            await Task.Delay(100);
            Assert.False(on);
            lock (received) Assert.Contains(received, p => p.SequenceEqual(MagicHomeDriver.PowerPacket(false)));
        }
        finally
        {
            cts.Cancel();
            listener.Stop();
            try { await server; } catch { }
        }
    }

    [Fact]
    public async Task Tapo_driver_does_the_klap_handshake_and_requests_against_a_simulated_plug()
    {
        var port = FreePort();
        using var http = new HttpListener();
        http.Prefixes.Add($"http://127.0.0.1:{port}/");
        http.Start();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var auth = TapoDriver.AuthHashV2("me@example.com", "pw");
        var deviceOn = false;
        var server = Task.Run(async () =>
        {
            byte[]? local = null, remote = null; KlapSession? session = null;
            while (!cts.IsCancellationRequested)
            {
                var ctx = await http.GetContextAsync().WaitAsync(cts.Token);
                using var ms = new MemoryStream();
                await ctx.Request.InputStream.CopyToAsync(ms);
                var body = ms.ToArray();
                byte[] answer = Array.Empty<byte>();
                switch (ctx.Request.Url!.AbsolutePath)
                {
                    case "/app/handshake1":
                        local = body; remote = RandomNumberGenerator.GetBytes(16);
                        answer = KlapSession.Concat(remote, SHA256.HashData(KlapSession.Concat(local, remote, auth)));
                        ctx.Response.Headers.Add("Set-Cookie", "TP_SESSIONID=abc;TIMEOUT=86400");
                        break;
                    case "/app/handshake2":
                        Assert.Equal(SHA256.HashData(KlapSession.Concat(remote!, local!, auth)), body);
                        Assert.Equal("TP_SESSIONID=abc", ctx.Request.Headers["Cookie"]);
                        session = new KlapSession(local!, remote!, auth);
                        break;
                    case "/app/request":
                        var seq = int.Parse(ctx.Request.QueryString["seq"]!);
                        var req = JsonNode.Parse(session!.Decrypt(body, seq))!;
                        if (req["method"]!.ToString() == "set_device_info") deviceOn = req["params"]!["device_on"]!.GetValue<bool>();
                        var result = new JsonObject { ["error_code"] = 0, ["result"] = new JsonObject { ["device_on"] = deviceOn, ["model"] = "P100" } }.ToJsonString();
                        // The device encrypts with the same sequence number.
                        answer = EncryptLike(session, result, seq);
                        break;
                }
                ctx.Response.OutputStream.Write(answer);
                ctx.Response.Close();
            }
        });
        try
        {
            var vault = new InMemorySecretVault();
            vault.Set(SecretKeys.TapoEmail, "me@example.com");
            vault.Set(SecretKeys.TapoPassword, "pw");
            var driver = new TapoDriver(vault);
            var plug = new SmartDevice { Id = "p", Name = "Presa", Provider = Providers.Tapo, Kind = DeviceKinds.Plug, Host = $"127.0.0.1:{port}" };
            Assert.False((await driver.GetStateAsync(plug, cts.Token)).On);
            await driver.SetPowerAsync(plug, true, cts.Token);
            Assert.True((await driver.GetStateAsync(plug, cts.Token)).On);

            vault.Set(SecretKeys.TapoPassword, "wrong");
            driver.Reset();
            var ex = await Assert.ThrowsAsync<SmartHomeException>(() => driver.GetStateAsync(plug, cts.Token));
            Assert.Contains("password", ex.Message);
        }
        finally
        {
            cts.Cancel();
            http.Stop();
            try { await server; } catch { }
        }
    }

    /// <summary>Device side of KLAP: same key/iv, ciphertext after a 32-byte signature for the given sequence.</summary>
    private static byte[] EncryptLike(KlapSession session, string json, int seq)
    {
        // A fresh session object at seq-1 produces exactly the device's reply for seq.
        var field = typeof(KlapSession).GetProperty(nameof(KlapSession.Seq))!;
        var saved = session.Seq;
        field.SetValue(session, seq - 1);
        var (body, _) = session.Encrypt(json);
        field.SetValue(session, saved);
        return body;
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}

/// <summary>The plugin's actions, with drivers replaced by an in-memory fake.</summary>
public class SmartHomePluginTests
{
    private sealed class FakeDriver(string provider) : ISmartDriver, IRemoteDriver
    {
        public readonly Dictionary<string, bool> Power = new();
        public readonly Dictionary<string, string> Colors = new();
        public readonly List<string> Sent = new();
        public string Provider => provider;
        public Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct) =>
            Task.FromResult(new DeviceState { Online = true, On = Power.GetValueOrDefault(d.Id), Capabilities = new[] { Capabilities.Power } });
        public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) { Power[d.Id] = on; return Task.CompletedTask; }
        public Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct) => Task.CompletedTask;
        public Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct) { Colors[d.Id] = color.Hex; return Task.CompletedTask; }
        public Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DiscoveredDevice>>(new[] { new DiscoveredDevice { Provider = provider, Host = "192.168.1.5" } });
        public Task SendAsync(SmartDevice d, byte[] code, CancellationToken ct) { Sent.Add(Convert.ToBase64String(code)); return Task.CompletedTask; }
        public Task<byte[]> LearnAsync(SmartDevice d, string signal, CancellationToken ct) => Task.FromResult(new byte[] { 0x26, 0, 1 });
    }

    private static (TestHost Host, SmartHomeService Service, FakeDriver Lights, FakeDriver Remote, InMemorySecretVault Vault) Setup()
    {
        var lights = new FakeDriver(Providers.MagicHome);
        var tapo = new FakeDriver(Providers.Tapo);
        var remote = new FakeDriver(Providers.Broadlink);
        var vault = new InMemorySecretVault();
        var svc = new SmartHomeService(new SmartDeviceStore(null), vault, new ISmartDriver[] { lights, tapo, remote, new FakeDriver(Providers.Tuya) });
        svc.Save(new SmartDeviceInput { Name = "Striscia LED", Provider = "magichome", Host = "192.168.1.20", Room = "Camera" });
        svc.Save(new SmartDeviceInput { Name = "Lampada", Provider = "magichome", Host = "192.168.1.21", Room = "Salotto" });
        svc.Save(new SmartDeviceInput { Name = "Presa PC", Provider = "tapo", Kind = "plug", Host = "192.168.1.22", Room = "Camera" });
        svc.Save(new SmartDeviceInput { Name = "TV", Provider = "broadlink", Host = "192.168.1.23", Mac = "11:22:33:44:55:66", DevType = 0x520B });
        return (new TestHost(smartHome: svc), svc, lights, remote, vault);
    }

    [Fact]
    public async Task Undo_puts_each_light_back_the_way_it_was()
    {
        var (h, _, lights, _, _) = Setup();
        lights.Power["striscia-led"] = true;
        lights.Power["lampada"] = false;

        var off = await h.Run("smarthome.power", O(("device", "tutte le luci"), ("on", false)));
        Assert.False(lights.Power["striscia-led"]);
        var back = await off.Undo!(default);

        Assert.True(back.IsSuccess, back.Message);
        Assert.True(lights.Power["striscia-led"]);
        Assert.False(lights.Power["lampada"]); // it was already off: it stays off
    }

    [Fact]
    public async Task Power_resolves_names_rooms_and_all_lights_and_toggles()
    {
        var (h, svc, lights, _, _) = Setup();
        Assert.True((await h.Run("smarthome.power", O(("device", "striscia led"), ("on", true)))).IsSuccess);
        Assert.True(lights.Power["striscia-led"]);
        Assert.True((await h.Run("smarthome.power", O(("device", "Striscia LED")))).IsSuccess); // toggle
        Assert.False(lights.Power["striscia-led"]);

        var r = await h.Run("smarthome.power", O(("device", "Camera"), ("on", true)));
        Assert.True(r.IsSuccess, r.Message);
        Assert.True(lights.Power["striscia-led"]);
        Assert.False(lights.Power.ContainsKey("lampada"));

        await h.Run("smarthome.power", O(("device", "tutte le luci"), ("on", true)));
        Assert.True(lights.Power["lampada"]);
        Assert.Equal(ActionStatus.Failed, (await h.Run("smarthome.power", O(("device", "garage")))).Status);
        Assert.Equal(ActionStatus.Failed, (await h.Run("smarthome.power", O(("device", "TV")))).Status);
    }

    [Fact]
    public async Task Colour_is_validated_and_remotes_learn_send_and_delete_buttons()
    {
        var (h, svc, lights, remote, _) = Setup();
        Assert.Equal(ActionStatus.Failed, (await h.Run("smarthome.color", O(("device", "Lampada"), ("color", "blu")))).Status);
        Assert.True((await h.Run("smarthome.color", O(("device", "Lampada"), ("color", "#00f")))).IsSuccess);
        Assert.Equal("#0000FF", lights.Colors["lampada"]);
        Assert.Equal(ActionStatus.Invalid, (await h.Run("smarthome.color_temp", O(("device", "Lampada"), ("kelvin", 9000)))).Status);

        Assert.True((await h.Run("smarthome.remote_learn", O(("device", "TV"), ("button", "Accensione")))).IsSuccess);
        Assert.True((await h.Run("smarthome.remote_add_code", O(("device", "TV"), ("button", "Volume +"), ("code", "260001")))).IsSuccess);
        var r = await h.Run("smarthome.remote_send", O(("device", "TV"), ("button", "accensione"), ("repeat", 2)));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(new[] { "JgAB", "JgAB" }, remote.Sent);
        Assert.Equal(ActionStatus.Failed, (await h.Run("smarthome.remote_send", O(("device", "TV"), ("button", "Netflix")))).Status);

        var list = (await h.Run("smarthome.devices", O(("state", false)))).Data!.AsArray();
        var tv = list.Single(d => d!["name"]!.ToString() == "TV")!;
        Assert.Equal(2, tv["buttons"]!.AsArray().Count);
        Assert.Null(tv["buttons"]![0]!["code"]); // codes stay on the PC
        Assert.True((await h.Run("smarthome.remote_delete", O(("device", "TV"), ("button", "Volume +")))).IsSuccess);
        Assert.Single(svc.Devices.Single(d => d.Name == "TV").Buttons);
    }

    [Fact]
    public void Device_input_is_validated_and_secrets_never_leave_the_vault()
    {
        var (_, svc, _, _, vault) = Setup();
        Assert.Throws<ArgumentException>(() => svc.Save(new SmartDeviceInput { Name = "X", Provider = "hue", Host = "192.168.1.30" }));
        Assert.Throws<ArgumentException>(() => svc.Save(new SmartDeviceInput { Name = "X", Provider = "tapo", Host = "lampada.local" }));
        Assert.Throws<ArgumentException>(() => svc.Save(new SmartDeviceInput { Name = "Lampada", Provider = "tapo", Host = "192.168.1.30" }));
        Assert.Throws<ArgumentException>(() => svc.Save(new SmartDeviceInput { Name = "T", Provider = "tuya", Host = "192.168.1.31", TuyaId = "abc", LocalKey = "short" }));

        var tuya = svc.Save(new SmartDeviceInput { Name = "Presa Tuya", Provider = "tuya", Kind = "plug", Host = "192.168.1.31", TuyaId = "bfabc", LocalKey = "0123456789abcdef" });
        Assert.Equal("0123456789abcdef", vault.Get(SecretKeys.TuyaLocalKey("bfabc")));
        var json = svc.ToJson(tuya, null).ToJsonString();
        Assert.DoesNotContain("0123456789abcdef", json);
        Assert.Contains("\"hasLocalKey\":true", json);

        svc.SetTapoAccount(new TapoAccountInput("gabry@example.com", "hunter2"));
        var accounts = svc.Accounts().ToJsonString();
        Assert.DoesNotContain("hunter2", accounts);
        Assert.DoesNotContain("gabry@", accounts);
        Assert.Contains("\"configured\":true", accounts);

        Assert.True(svc.Remove(tuya.Id));
        Assert.Null(vault.Get(SecretKeys.TuyaLocalKey("bfabc")));
    }

    [Fact]
    public async Task Discovery_marks_devices_already_added()
    {
        var (_, svc, _, _, _) = Setup();
        svc.Save(new SmartDeviceInput { Name = "Nuova", Provider = "tapo", Host = "192.168.1.5" });
        var found = await svc.DiscoverAsync(CancellationToken.None);
        Assert.Equal(4, found.Count);
        Assert.Equal("nuova", found.Single(f => f.Provider == Providers.Tapo).AddedAs);
        Assert.Null(found.Single(f => f.Provider == Providers.MagicHome).AddedAs);
    }

    [Fact]
    public void Plugin_is_active_with_its_permissions_and_ai_tools()
    {
        var (h, _, _, _, _) = Setup();
        var info = h.Plugins.Get("com.pcc.smarthome");
        Assert.Equal(PluginStatus.Active, info.Status);
        var tools = h.Engine.GetDescriptors().Where(d => d.Category == "smarthome" && d.AiToolName is not null).Select(d => d.AiToolName).ToList();
        Assert.Contains("set_smart_device_power", tools);
        Assert.Contains("press_remote_button", tools);
        Assert.DoesNotContain(h.Engine.GetDescriptors(), d => d.Type == "smarthome.remote_learn" && d.AiToolName is not null);
    }
}

public class TuyaCiphertextEdgeCaseTests
{
    [Theory]
    [InlineData("3.3")]
    [InlineData("3.4")]
    public void Encrypted_payloads_starting_with_a_brace_or_version_bytes_are_still_decrypted(string version)
    {
        // Find keys whose ciphertext starts with '{' and with "3.", which the old parser took for plain text.
        var json = System.Text.Encoding.UTF8.GetBytes("""{"dps":{"1":true}}""");
        foreach (var first in new[] { (byte)'{', (byte)'3' })
        {
            byte[]? frame = null; byte[]? key = null;
            for (var i = 0; i < 200_000 && frame is null; i++)
            {
                key = System.Text.Encoding.ASCII.GetBytes(i.ToString("D16"));
                var f = TuyaProtocol.Pack(version, key, 1, TuyaProtocol.Status, json);
                var p = version == "3.3" ? f.AsSpan(16 + 15) : f.AsSpan(16); // 3.3 status carries the plain version header
                if (p[0] == first && (first != (byte)'3' || p[1] == (byte)'.')) frame = f;
            }
            Assert.NotNull(frame);
            Assert.Equal(json, TuyaProtocol.Unpack(version, key!, frame!).Payload);
        }
    }
}
