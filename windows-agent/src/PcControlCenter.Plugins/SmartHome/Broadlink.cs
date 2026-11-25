using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Broadlink RM universal remotes (RM mini 3, RM pro, RM4 mini/pro) over the local UDP protocol (port 80): send
/// learned IR/RF codes and learn new ones. The device must be unlocked in the Broadlink app ("Lock device" off).
/// </summary>
public sealed class BroadlinkDriver : ISmartDriver, IRemoteDriver
{
    public const int Port = 80;
    private static readonly byte[] DefaultKey = Convert.FromHexString("097628343fe99e23765c1513accf8b02");
    private static readonly byte[] Iv = Convert.FromHexString("562e17996d093d28ddb3ba695a2e6f58");

    private sealed class Session
    {
        public uint Id;
        public byte[] Key = DefaultKey;
        public ushort Count = (ushort)RandomNumberGenerator.GetInt32(0x8000, 0xFFFF);
    }

    private readonly Dictionary<string, Session> _sessions = new();
    private readonly SemaphoreSlim _lock = new(1, 1);

    public string Provider => Providers.Broadlink;

    /// <summary>RM4 and later models (type codes from 0x5000) prefix commands with their length.</summary>
    public static bool UsesLengthPrefix(int devType) => devType >= 0x5000;

    // ---- packet format (public for tests)

    public static byte[] Encrypt(byte[] key, byte[] payload)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        var padded = new byte[(payload.Length + 15) / 16 * 16];
        payload.CopyTo(padded, 0);
        return aes.EncryptCbc(padded, Iv, PaddingMode.None);
    }

    public static byte[] Decrypt(byte[] key, ReadOnlySpan<byte> data)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        var len = data.Length / 16 * 16;
        return aes.DecryptCbc(data[..len], Iv, PaddingMode.None);
    }

    private static ushort Checksum(ReadOnlySpan<byte> data)
    {
        var sum = 0xBEAF;
        foreach (var b in data) sum += b;
        return (ushort)(sum & 0xFFFF);
    }

    public static byte[] BuildPacket(int devType, ushort command, ushort count, byte[] macReversed, uint id, byte[] key, byte[] payload)
    {
        var header = new byte[0x38];
        Convert.FromHexString("5aa5aa555aa5aa55").CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0x24), (ushort)devType);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0x26), command);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0x28), count);
        macReversed.CopyTo(header, 0x2A);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x30), id);
        var padded = new byte[(payload.Length + 15) / 16 * 16];
        payload.CopyTo(padded, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0x34), Checksum(padded));
        var packet = KlapSession.Concat(header, Encrypt(key, padded));
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0x20), Checksum(packet));
        return packet;
    }

    private static byte[] MacReversed(SmartDevice d)
    {
        var hex = (d.Mac ?? "").Replace(":", "").Replace("-", "");
        var mac = hex.Length == 12 ? Convert.FromHexString(hex) : new byte[6];
        Array.Reverse(mac);
        return mac;
    }

    private async Task<byte[]> ExchangeAsync(SmartDevice d, Session s, ushort command, byte[] payload, CancellationToken ct)
    {
        s.Count = (ushort)((s.Count + 1) | 0x8000);
        var packet = BuildPacket(d.DevType ?? 0x2737, command, s.Count, MacReversed(d), s.Id, s.Key, payload);
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        var target = new IPEndPoint(IPAddress.Parse(d.Host), Port);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await udp.SendAsync(packet, target, ct).ConfigureAwait(false);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                var r = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                var resp = r.Buffer;
                if (resp.Length < 0x38) throw new SmartHomeException("Broadlink: risposta troppo corta");
                var error = BinaryPrimitives.ReadInt16LittleEndian(resp.AsSpan(0x22));
                if (error != 0) throw new BroadlinkError(error);
                return Decrypt(s.Key, resp.AsSpan(0x38));
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }
        throw new SmartHomeException($"Broadlink {d.Host} non risponde (spento, indirizzo cambiato o bloccato nell'app Broadlink?)");
    }

    public sealed class BroadlinkError(short code) : SmartHomeException(code switch
    {
        -7 => "Broadlink: autenticazione scaduta",
        -5 or -10 => "Broadlink: nessun segnale ricevuto",
        _ => $"Broadlink: errore {code}",
    })
    {
        public short Code { get; } = code;
    }

    private async Task<Session> AuthAsync(SmartDevice d, CancellationToken ct)
    {
        lock (_sessions) if (_sessions.TryGetValue(d.Id, out var cached)) return cached;
        var payload = new byte[0x50];
        for (var i = 0x04; i < 0x14; i++) payload[i] = 0x31;
        payload[0x1E] = 0x01;
        payload[0x2D] = 0x01;
        Encoding.ASCII.GetBytes("Test 1").CopyTo(payload, 0x30);
        var s = new Session();
        var resp = await ExchangeAsync(d, s, 0x65, payload, ct).ConfigureAwait(false);
        if (resp.Length < 0x14) throw new SmartHomeException("Broadlink: autenticazione non riuscita. Il dispositivo è bloccato nell'app Broadlink?");
        s.Id = BinaryPrimitives.ReadUInt32LittleEndian(resp);
        s.Key = resp[0x04..0x14];
        lock (_sessions) _sessions[d.Id] = s;
        return s;
    }

    /// <summary>Runs an RM command (0x6A packet), re-authenticating once if needed. Returns the command's data.</summary>
    private async Task<byte[]> CommandAsync(SmartDevice d, uint command, byte[] data, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var s = await AuthAsync(d, ct).ConfigureAwait(false);
                var lengthPrefix = UsesLengthPrefix(d.DevType ?? 0);
                byte[] packet;
                if (lengthPrefix)
                {
                    packet = new byte[6 + data.Length];
                    BinaryPrimitives.WriteUInt16LittleEndian(packet, (ushort)(data.Length + 4));
                    BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(2), command);
                    data.CopyTo(packet, 6);
                }
                else
                {
                    packet = new byte[4 + data.Length];
                    BinaryPrimitives.WriteUInt32LittleEndian(packet, command);
                    data.CopyTo(packet, 4);
                }
                try
                {
                    var resp = await ExchangeAsync(d, s, 0x6A, packet, ct).ConfigureAwait(false);
                    if (!lengthPrefix) return resp.Length > 4 ? resp[4..] : Array.Empty<byte>();
                    var len = BinaryPrimitives.ReadUInt16LittleEndian(resp);
                    var end = Math.Min(resp.Length, len + 2);
                    return end > 6 ? resp[6..end] : Array.Empty<byte>();
                }
                catch (BroadlinkError e) when (e.Code == -7 && attempt == 0)
                {
                    lock (_sessions) _sessions.Remove(d.Id);
                }
            }
        }
        finally { _lock.Release(); }
    }

    public async Task SendAsync(SmartDevice d, byte[] code, CancellationToken ct) => await CommandAsync(d, 0x02, code, ct).ConfigureAwait(false);

    public async Task<byte[]> LearnAsync(SmartDevice d, string signal, CancellationToken ct)
    {
        if (signal == "rf") return await LearnRfAsync(d, ct).ConfigureAwait(false);
        await CommandAsync(d, 0x03, Array.Empty<byte>(), ct).ConfigureAwait(false);
        return await PollCodeAsync(d, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false)
               ?? throw new SmartHomeException("Nessun segnale IR ricevuto in 30 secondi. Punta il telecomando verso il Broadlink e premi il tasto.");
    }

    /// <summary>RF (RM pro/RM4 pro): hold the button until the frequency is found, then press it once more.</summary>
    private async Task<byte[]> LearnRfAsync(SmartDevice d, CancellationToken ct)
    {
        await CommandAsync(d, 0x19, Array.Empty<byte>(), ct).ConfigureAwait(false);
        var found = false;
        var until = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < until && !found)
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
            var r = await CommandAsync(d, 0x1A, Array.Empty<byte>(), ct).ConfigureAwait(false);
            found = r.Length > 0 && r[0] == 1;
        }
        if (!found)
        {
            try { await CommandAsync(d, 0x1E, Array.Empty<byte>(), ct).ConfigureAwait(false); } catch (SmartHomeException) { }
            throw new SmartHomeException("Frequenza RF non trovata: tieni premuto il tasto del telecomando vicino al Broadlink (serve un modello Pro).");
        }
        await CommandAsync(d, 0x1B, Array.Empty<byte>(), ct).ConfigureAwait(false);
        return await PollCodeAsync(d, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false)
               ?? throw new SmartHomeException("Frequenza trovata ma nessun codice RF ricevuto: premi di nuovo il tasto, brevemente.");
    }

    private async Task<byte[]?> PollCodeAsync(SmartDevice d, TimeSpan window, CancellationToken ct)
    {
        var until = DateTime.UtcNow + window;
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
            try
            {
                var data = await CommandAsync(d, 0x04, Array.Empty<byte>(), ct).ConfigureAwait(false);
                if (data.Length > 0 && data.Any(b => b != 0)) return TrimTrailingZeros(data);
            }
            catch (BroadlinkError) { /* nothing learned yet */ }
        }
        return null;
    }

    private static byte[] TrimTrailingZeros(byte[] data)
    {
        var end = data.Length;
        while (end > 0 && data[end - 1] == 0) end--;
        return data[..end];
    }

    // ---- ISmartDriver: a remote has no on/off state of its own.

    public async Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct)
    {
        await AuthAsync(d, ct).ConfigureAwait(false);
        return new DeviceState { Online = true, Capabilities = new[] { Capabilities.Buttons } };
    }

    private static SmartHomeException NotALight() => new("Un telecomando Broadlink non ha accensione o colore propri: usa i suoi tasti.");
    public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) => throw NotALight();
    public Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct) => throw NotALight();
    public Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct) => throw NotALight();
    public Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct) => throw NotALight();

    public static byte[] HelloPacket(IPEndPoint local, DateTimeOffset now)
    {
        var p = new byte[0x30];
        var offsetHours = (int)now.Offset.TotalHours;
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(0x08), offsetHours);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x0C), (ushort)now.Year);
        p[0x0E] = (byte)now.Minute;
        p[0x0F] = (byte)now.Hour;
        p[0x10] = (byte)(now.Year % 100);
        p[0x11] = (byte)(((int)now.DayOfWeek + 6) % 7 + 1); // ISO weekday 1..7
        p[0x12] = (byte)now.Day;
        p[0x13] = (byte)now.Month;
        var ip = local.Address.GetAddressBytes();
        Array.Reverse(ip);
        ip.CopyTo(p, 0x18);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x1C), (ushort)local.Port);
        p[0x26] = 6;
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x20), Checksum(p));
        return p;
    }

    public async Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct)
    {
        var replies = await Net.BroadcastAsync(Port, local => HelloPacket(local, DateTimeOffset.Now), window, ct).ConfigureAwait(false);
        return replies.Select(r => ParseHello(r.From.Address.ToString(), r.Data)).OfType<DiscoveredDevice>().DistinctBy(d => d.Host).ToList();
    }

    public static DiscoveredDevice? ParseHello(string host, byte[] r)
    {
        if (r.Length < 0x40) return null;
        var devType = BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(0x34));
        var mac = r[0x3A..0x40];
        Array.Reverse(mac);
        var nameBytes = r.AsSpan(0x40);
        var zero = nameBytes.IndexOf((byte)0);
        var name = Encoding.UTF8.GetString(zero >= 0 ? nameBytes[..zero] : nameBytes).Trim();
        var locked = r[^1] != 0;
        return new DiscoveredDevice
        {
            Provider = Providers.Broadlink, Host = host, Mac = string.Join(":", mac.Select(b => b.ToString("X2"))),
            DevType = devType, Model = $"0x{devType:X4}", Name = string.IsNullOrEmpty(name) ? "Broadlink" : name, Kind = DeviceKinds.Remote,
            Note = locked ? "bloccato: disattiva \"Blocca dispositivo\" nell'app Broadlink" : null,
        };
    }

    /// <summary>Accepts codes as base64 or hex (as exported by other apps).</summary>
    public static byte[] ParseCode(string code)
    {
        var s = code.Trim();
        if (s.Length % 2 == 0 && s.All(Uri.IsHexDigit)) return Convert.FromHexString(s);
        try { return Convert.FromBase64String(s); }
        catch (FormatException) { throw new SmartHomeException("Codice non valido: usa base64 o esadecimale."); }
    }
}
