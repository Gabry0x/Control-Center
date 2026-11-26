using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Tuya local protocol frames (Smart Life / Tuya Smart devices, TCP 6668): 3.3 (AES-ECB + CRC32), 3.4 (session
/// key + HMAC-SHA256) and 3.5 (session key + AES-GCM, 0x6699 frames). Pure functions, tested without devices.
/// </summary>
public static class TuyaProtocol
{
    public const uint Prefix55AA = 0x000055AA, Suffix55AA = 0x0000AA55;
    public const uint Prefix6699 = 0x00006699, Suffix6699 = 0x00009966;

    public const uint SessKeyNegStart = 3, SessKeyNegResp = 4, SessKeyNegFinish = 5;
    public const uint Control = 7, Status = 8, HeartBeat = 9, DpQuery = 10, ControlNew = 13, DpQueryNew = 16;

    /// <summary>Key used by devices to encrypt their UDP broadcasts: md5("yGAdlopoPVldABfn").</summary>
    public static readonly byte[] UdpKey = MD5.HashData("yGAdlopoPVldABfn"u8.ToArray());

    public sealed record Frame(uint Seq, uint Cmd, byte[] Payload);

    public static byte[] EcbEncrypt(byte[] key, byte[] data, bool pad = true)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptEcb(data, pad ? PaddingMode.PKCS7 : PaddingMode.None);
    }

    public static byte[] EcbDecrypt(byte[] key, ReadOnlySpan<byte> data)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        try { return aes.DecryptEcb(data, PaddingMode.PKCS7); }
        catch (CryptographicException) { return aes.DecryptEcb(data, PaddingMode.None); }
    }

    /// <summary>GCM: returns iv(12) + ciphertext + tag(16).</summary>
    public static byte[] GcmEncrypt(byte[] key, byte[] iv, byte[] plaintext, byte[]? aad)
    {
        using var gcm = new AesGcm(key, 16);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];
        gcm.Encrypt(iv, plaintext, cipher, tag, aad);
        return KlapSession.Concat(iv, cipher, tag);
    }

    public static byte[] GcmDecrypt(byte[] key, ReadOnlySpan<byte> ivCipherTag, byte[]? aad)
    {
        using var gcm = new AesGcm(key, 16);
        var iv = ivCipherTag[..12];
        var tag = ivCipherTag[^16..];
        var cipher = ivCipherTag[12..^16];
        var plain = new byte[cipher.Length];
        gcm.Decrypt(iv, cipher, tag, plain, aad);
        return plain;
    }

    private static byte[] VersionHeader(string version) => KlapSession.Concat(Encoding.ASCII.GetBytes(version), new byte[12]);

    /// <summary>Commands sent without the "3.x" + 12 zero bytes header.</summary>
    public static bool NoVersionHeader(uint cmd) => cmd is DpQuery or DpQueryNew or HeartBeat or SessKeyNegStart or SessKeyNegResp or SessKeyNegFinish;

    /// <summary>Builds a client→device frame. <paramref name="key"/> is the local key (3.3) or the session key (3.4/3.5).</summary>
    public static byte[] Pack(string version, byte[] key, uint seq, uint cmd, byte[] json)
    {
        switch (version)
        {
            case "3.5":
            {
                var plain = NoVersionHeader(cmd) ? json : KlapSession.Concat(VersionHeader(version), json);
                var header = new byte[18];
                BinaryPrimitives.WriteUInt32BigEndian(header, Prefix6699);
                BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(6), seq);
                BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(10), cmd);
                BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(14), (uint)(plain.Length + 12 + 16));
                var body = GcmEncrypt(key, RandomNumberGenerator.GetBytes(12), plain, header[4..]);
                var suffix = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(suffix, Suffix6699);
                return KlapSession.Concat(header, body, suffix);
            }
            case "3.4":
            {
                var plain = NoVersionHeader(cmd) ? json : KlapSession.Concat(VersionHeader(version), json);
                var payload = EcbEncrypt(key, plain);
                return Frame55AA(seq, cmd, payload, key);
            }
            default: // 3.3
            {
                var encrypted = EcbEncrypt(key, json);
                var payload = NoVersionHeader(cmd) ? encrypted : KlapSession.Concat(VersionHeader("3.3"), encrypted);
                return Frame55AA(seq, cmd, payload, null);
            }
        }
    }

    /// <summary>55AA frame with CRC32 (hmacKey null) or HMAC-SHA256.</summary>
    public static byte[] Frame55AA(uint seq, uint cmd, byte[] payload, byte[]? hmacKey)
    {
        var footerLen = (hmacKey is null ? 4 : 32) + 4;
        var frame = new byte[16 + payload.Length + footerLen];
        BinaryPrimitives.WriteUInt32BigEndian(frame, Prefix55AA);
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(4), seq);
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(8), cmd);
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(12), (uint)(payload.Length + footerLen));
        payload.CopyTo(frame, 16);
        var signed = frame.AsSpan(0, 16 + payload.Length);
        if (hmacKey is null) BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(16 + payload.Length), Crc32.Compute(signed));
        else HMACSHA256.HashData(hmacKey, signed).CopyTo(frame, 16 + payload.Length);
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(frame.Length - 4), Suffix55AA);
        return frame;
    }

    /// <summary>Total length of the frame starting at <paramref name="header"/> (first 16 or 18 bytes), or -1.</summary>
    public static int FrameLength(ReadOnlySpan<byte> header)
    {
        var prefix = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (prefix == Prefix55AA) return 16 + (int)BinaryPrimitives.ReadUInt32BigEndian(header[12..]);
        if (prefix == Prefix6699) return header.Length >= 18 ? 18 + (int)BinaryPrimitives.ReadUInt32BigEndian(header[14..]) + 4 : -1;
        return -1;
    }

    /// <summary>
    /// Parses and decrypts a device→client frame. Returns the decrypted payload without return code and version
    /// header (JSON for status, raw bytes for the session negotiation).
    /// </summary>
    public static Frame Unpack(string version, byte[] key, byte[] frame)
    {
        var prefix = BinaryPrimitives.ReadUInt32BigEndian(frame);
        if (prefix == Prefix6699)
        {
            var seq = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(6));
            var cmd = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(10));
            var len = (int)BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(14));
            byte[] plain;
            try { plain = GcmDecrypt(key, frame.AsSpan(18, len), frame[4..18]); }
            catch (CryptographicException ex) { throw new SmartHomeException("Tuya: chiave locale errata (decrittazione fallita)", ex); }
            return new Frame(seq, cmd, StripHeaders(plain));
        }
        if (prefix != Prefix55AA) throw new SmartHomeException("Tuya: risposta non riconosciuta");
        {
            var seq = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(4));
            var cmd = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(8));
            var len = (int)BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(12));
            var footer = version == "3.4" ? 36 : 8;
            var payload = frame.AsSpan(16, Math.Max(0, len - footer));
            if (version == "3.4")
            {
                var expected = HMACSHA256.HashData(key, frame.AsSpan(0, 16 + payload.Length));
                if (!expected.AsSpan().SequenceEqual(frame.AsSpan(16 + payload.Length, 32)))
                    throw new SmartHomeException("Tuya: chiave locale errata (firma non valida)");
            }
            // Optional 4-byte return code before the data.
            if (payload.Length >= 4 && payload.Length % 16 is 4 or 3 && payload[0] == 0 && payload[1] == 0 && payload[2] == 0) payload = payload[4..];
            if (payload.Length == 0) return new Frame(seq, cmd, Array.Empty<byte>());
            // Only a length that is not a whole number of AES blocks can carry the plain "3.x" header or plain JSON: an
            // encrypted payload may start with '{' or "3." by chance (1 in 256 replies starts with '{').
            if (payload.Length % 16 == 15 && payload[0] == (byte)'3' && payload[1] == (byte)'.') payload = payload[15..];
            if (payload.Length % 16 != 0 && payload[0] == (byte)'{') return new Frame(seq, cmd, payload.ToArray()); // plain JSON (errors, 3.1)
            if (payload.Length % 16 != 0) throw new SmartHomeException("Tuya: risposta con lunghezza inattesa (versione del protocollo errata?)");
            byte[] plain;
            try { plain = EcbDecrypt(key, payload); }
            catch (CryptographicException ex) { throw new SmartHomeException("Tuya: chiave locale errata", ex); }
            return new Frame(seq, cmd, StripHeaders(plain));
        }
    }

    private static byte[] StripHeaders(byte[] plain)
    {
        var span = plain.AsSpan();
        if (span.Length >= 4 && span[0] == 0 && span[1] == 0 && span[2] == 0) span = span[4..];
        if (span.Length >= 15 && span[0] == (byte)'3' && span[1] == (byte)'.') span = span[15..];
        return span.ToArray();
    }

    /// <summary>Session key of 3.4/3.5 from the two nonces.</summary>
    public static byte[] SessionKey(string version, byte[] localKey, byte[] localNonce, byte[] remoteNonce)
    {
        var x = new byte[16];
        for (var i = 0; i < 16; i++) x[i] = (byte)(localNonce[i] ^ remoteNonce[i]);
        return version == "3.5" ? GcmEncrypt(localKey, localNonce[..12], x, null)[12..28] : EcbEncrypt(localKey, x, pad: false);
    }

    /// <summary>Decrypts a UDP discovery broadcast (port 6666 plain, 6667 ECB, 7000 GCM).</summary>
    public static string? DecodeBroadcast(byte[] data)
    {
        try
        {
            if (data.Length < 20) return null;
            var prefix = BinaryPrimitives.ReadUInt32BigEndian(data);
            if (prefix == Prefix6699)
                return Encoding.UTF8.GetString(Unpack("3.5", UdpKey, data).Payload);
            if (prefix != Prefix55AA) return null;
            var len = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12));
            var payload = data.AsSpan(16, Math.Min(len - 8, data.Length - 24));
            if (payload.Length >= 4 && payload[0] == 0 && payload[1] == 0 && payload[2] == 0) payload = payload[4..];
            if (payload.Length > 0 && payload[0] == (byte)'{') return Encoding.UTF8.GetString(payload);
            return Encoding.UTF8.GetString(EcbDecrypt(UdpKey, payload[..(payload.Length / 16 * 16)]));
        }
        catch (Exception ex) when (ex is CryptographicException or SmartHomeException or ArgumentException) { return null; }
    }
}
