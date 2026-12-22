using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Security;

namespace PcControlCenter.Tests;

/// <summary>Secrets never reach a model through tool results, and the audit log stays bounded.</summary>
public class SensitiveRedactionTests
{
    // Built at run time: no string in this file has the shape of a real key.
    private static readonly string FakeKey = "sk-" + new string('a', 30);

    [Theory]
    [InlineData("la password del wifi è Gatto2024!", "Gatto2024")]
    [InlineData("{\"client_secret\": \"abc123XYZ789\"}", "abc123XYZ789")]
    [InlineData("Authorization: Bearer abcdefgh12345678ijkl", "abcdefgh12345678")]
    [InlineData("pin: 4821", "4821")]
    public void Named_secrets_are_hidden(string text, string secret)
    {
        var clean = SensitiveData.Redact(text);
        Assert.DoesNotContain(secret, clean);
        Assert.Contains("[oscurato]", clean);
    }

    [Theory]
    [InlineData("La password è sbagliata, riprova")]
    [InlineData("Riunione alle 18 nella sala 4, codice fiscale da portare")]
    [InlineData("tokens: 1200")]
    public void Ordinary_text_is_left_alone(string text) => Assert.Equal(text, SensitiveData.Redact(text));

    [Fact]
    public void Only_tool_and_system_messages_are_rewritten_and_the_originals_stay()
    {
        var messages = new[]
        {
            new JsonObject { ["role"] = "system", ["content"] = "nota: chiave " + FakeKey },
            new JsonObject { ["role"] = "user", ["content"] = "salva la chiave " + FakeKey },
            new JsonObject { ["role"] = "tool", ["content"] = "email: ecco " + FakeKey },
        };
        var sent = SensitiveData.RedactForModel(messages);
        Assert.DoesNotContain(FakeKey, sent[0]["content"]!.ToString());
        Assert.Contains(FakeKey, sent[1]["content"]!.ToString());
        Assert.DoesNotContain(FakeKey, sent[2]["content"]!.ToString());
        Assert.Contains(FakeKey, messages[2]["content"]!.ToString());
    }

    [Fact]
    public void Audit_log_keeps_at_most_two_files()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(dir, "audit.jsonl");
            var log = new JsonlAuditLog(path, maxBytes: 500);
            for (var i = 0; i < 40; i++)
                log.Record(new AuditEntry(DateTimeOffset.UtcNow, "c" + i, ActionSource.User, "t", "n", ActionStatus.Succeeded, "ok", 0, null, null));
            Assert.Equal(2, Directory.GetFiles(dir).Length);
            Assert.True(new FileInfo(path).Length < 1500);
        }
        finally { Directory.Delete(dir, true); }
    }
}
