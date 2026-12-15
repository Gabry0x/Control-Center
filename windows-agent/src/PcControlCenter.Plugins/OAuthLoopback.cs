using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace PcControlCenter.Plugins;

/// <summary>
/// Pieces shared by the OAuth logins that open in the PC's browser and come back to a one-shot listener on 127.0.0.1
/// (Spotify, Google): PKCE values, reading the browser's request line and answering it with a small page.
/// </summary>
public static class OAuthLoopback
{
    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>A PKCE verifier and its S256 challenge.</summary>
    public static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string State() => Base64Url(RandomNumberGenerator.GetBytes(16));

    public static async Task<string?> ReadRequestLineAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
            var text = Encoding.ASCII.GetString(buffer, 0, total);
            var end = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (end >= 0) return text[..end];
        }
        return null;
    }

    public static async Task RespondAsync(Stream stream, int code, string body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {code} {(code == 200 ? "OK" : "Error")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        await stream.WriteAsync(bytes, ct);
    }

    /// <summary>The page shown in the browser at the end of the login (<paramref name="message"/> is already HTML-safe).</summary>
    public static string Page(string service, string message) =>
        $"<!doctype html><html lang=\"it\"><meta charset=\"utf-8\"><title>Aurora · {WebUtility.HtmlEncode(service)}</title><body style=\"background:#05060a;color:#e8e6ff;font-family:sans-serif;display:grid;place-items:center;height:100vh;margin:0\"><p style=\"font-size:20px\">{message}</p></body></html>";
}
