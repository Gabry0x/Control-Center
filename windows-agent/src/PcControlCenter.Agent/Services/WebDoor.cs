using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// The password of the server's chooser page (Aurora's browser or Velxio): only its slow hash is kept. Wrong tries lock
/// the door for a minute, sign-ins last twelve hours and are forgotten at a restart.
/// </summary>
public sealed class WebDoor(string dataDirectory, TimeProvider? time = null)
{
    public const int MinLength = 8;
    private const int Iterations = 600_000;
    private static readonly TimeSpan Session = TimeSpan.FromHours(12);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly string _path = Path.Combine(dataDirectory, "web-password.json");
    private readonly object _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private int _wrong;
    private DateTimeOffset _lockedUntil;

    public bool HasPassword => File.Exists(_path);

    public void SetPassword(string password)
    {
        if (password.Length < MinLength) throw new InvalidOperationException($"La password deve avere almeno {MinLength} caratteri");
        var salt = RandomNumberGenerator.GetBytes(16);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(new Saved(salt, Hash(password, salt))));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        lock (_lock) _sessions.Clear();
    }

    /// <summary>A session key for the right password, else null.</summary>
    public string? SignIn(string password)
    {
        // One try at a time: guessing in parallel gains nothing.
        lock (_lock)
        {
            if (_time.GetUtcNow() < _lockedUntil || !HasPassword) return null;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path))!;
            if (!CryptographicOperations.FixedTimeEquals(Hash(password, saved.Salt), saved.Hash))
            {
                if (++_wrong >= 5) { _wrong = 0; _lockedUntil = _time.GetUtcNow().AddMinutes(1); }
                return null;
            }
            _wrong = 0;
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _sessions[key] = _time.GetUtcNow() + Session;
            return key;
        }
    }

    public bool SignedIn(string? key)
    {
        lock (_lock) return key is not null && _sessions.TryGetValue(key, out var until) && until > _time.GetUtcNow();
    }

    private static byte[] Hash(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);

    private sealed record Saved(byte[] Salt, byte[] Hash);
}
