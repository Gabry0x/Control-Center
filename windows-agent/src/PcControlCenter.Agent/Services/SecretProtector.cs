using System.Security.Cryptography;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// Protects secrets at rest: DPAPI (current user) on Windows. Elsewhere (the Linux server) AES-256-GCM with a key kept
/// apart from the data: the file named by PCC_SECRET_KEY_FILE (a Docker secret), or one created for the current user.
/// </summary>
public static class SecretProtector
{
    public const string KeyFileVariable = "PCC_SECRET_KEY_FILE";
    private static readonly byte[] Entropy = "PcControlCenter.Agent.v1"u8.ToArray();
    private static readonly byte[] Magic = "PCC1"u8.ToArray();
    private const int NonceSize = 12, TagSize = 16;

    public static void WriteProtected(string path, byte[] data)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllBytes(path, ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser));
            return;
        }
        var bytes = Encrypt(data, Key(KeyFile));
        // Created owner-only from the start, then moved into place: never readable by others, never half written.
        var temp = path + ".tmp";
        File.Delete(temp);
        using (var stream = new FileStream(temp, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
            stream.Write(bytes);
        File.Move(temp, path, overwrite: true);
    }

    public static byte[] ReadProtected(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (OperatingSystem.IsWindows()) return ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
        // Files written by an older agent on Linux were not encrypted: read as they are, encrypted at the next save.
        return bytes.AsSpan().StartsWith(Magic) ? Decrypt(bytes, Key(KeyFile)) : bytes;
    }

    public static string KeyFile => Environment.GetEnvironmentVariable(KeyFileVariable) is { Length: > 0 } file
        ? file
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "PcControlCenter.key");

    /// <summary>The key is derived from the file's content (at least 32 bytes); a missing file is created.</summary>
    private static byte[] Key(string file)
    {
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            try
            {
                using var stream = new FileStream(file, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
                stream.Write(RandomNumberGenerator.GetBytes(32));
            }
            catch (IOException) when (File.Exists(file)) { } // created meanwhile
        }
        var secret = File.ReadAllBytes(file);
        if (secret.Length < 32) throw new CryptographicException($"The secret key file {file} must hold at least 32 bytes");
        return SHA256.HashData(secret);
    }

    private static byte[] Encrypt(byte[] data, byte[] key)
    {
        var result = new byte[Magic.Length + NonceSize + TagSize + data.Length];
        Magic.CopyTo(result, 0);
        var nonce = result.AsSpan(Magic.Length, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, data, result.AsSpan(Magic.Length + NonceSize + TagSize), result.AsSpan(Magic.Length + NonceSize, TagSize), Entropy);
        return result;
    }

    private static byte[] Decrypt(byte[] bytes, byte[] key)
    {
        if (bytes.Length < Magic.Length + NonceSize + TagSize) throw new CryptographicException("Damaged secret file");
        var data = new byte[bytes.Length - Magic.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(bytes.AsSpan(Magic.Length, NonceSize), bytes.AsSpan(Magic.Length + NonceSize + TagSize), bytes.AsSpan(Magic.Length + NonceSize, TagSize), data, Entropy);
        return data;
    }
}
