using System.Security.Cryptography;

namespace PcControlCenter.Agent.Services;

/// <summary>Protects secrets at rest: DPAPI (current user) on Windows, owner-only file permissions elsewhere.</summary>
public static class SecretProtector
{
    private static readonly byte[] Entropy = "PcControlCenter.Agent.v1"u8.ToArray();

    public static void WriteProtected(string path, byte[] data)
    {
        var bytes = OperatingSystem.IsWindows() ? ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser) : data;
        File.WriteAllBytes(path, bytes);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public static byte[] ReadProtected(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return OperatingSystem.IsWindows() ? ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser) : bytes;
    }
}
