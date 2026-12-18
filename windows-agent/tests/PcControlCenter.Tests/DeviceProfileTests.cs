using System.Text.Json.Nodes;
using PcControlCenter.Agent.Services;

namespace PcControlCenter.Tests;

public class DeviceProfileTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "pcc-profiles-" + Guid.NewGuid().ToString("N"));
    private static PairedDevice Device(string id, string name) => new(id, name, "hash", DateTimeOffset.UtcNow, null);

    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void A_new_device_gets_the_most_recent_copy_of_another_device_never_its_own()
    {
        var clock = new Clock(DateTimeOffset.Parse("2026-12-18T10:00:00Z"));
        var store = new DeviceProfileStore(TempDir(), clock);
        store.Save(Device("tablet", "Tablet"), new JsonObject { ["theme"] = "DARK" });
        clock.Now = clock.Now.AddHours(1);
        store.Save(Device("oldphone", "Vecchio telefono"), new JsonObject { ["theme"] = "LIGHT" });
        clock.Now = clock.Now.AddHours(1);
        store.Save(Device("phone", "Telefono"), new JsonObject { ["theme"] = "SYSTEM" });

        var latest = store.Latest("phone");
        Assert.NotNull(latest);
        Assert.Equal("Vecchio telefono", latest!.Value.Info.DeviceName);
        Assert.Equal("LIGHT", latest.Value.Profile["theme"]!.GetValue<string>());

        // An unpaired device does not count.
        var fromTablet = store.Latest("phone", id => id != "oldphone");
        Assert.Equal("Tablet", fromTablet!.Value.Info.DeviceName);
    }

    [Fact]
    public void Copies_survive_a_restart_and_are_not_stored_in_plain_text_in_the_index()
    {
        var dir = TempDir();
        new DeviceProfileStore(dir).Save(Device("tablet", "Tablet"), new JsonObject { ["secrets"] = new JsonObject { ["ai_key_GEMINI"] = "AIza-secret-123" } });

        var again = new DeviceProfileStore(dir);
        Assert.Single(again.List());
        Assert.Equal("AIza-secret-123", again.Latest("phone")!.Value.Profile["secrets"]!["ai_key_GEMINI"]!.GetValue<string>());
        Assert.DoesNotContain("AIza-secret-123", File.ReadAllText(Path.Combine(dir, "profiles", "index.json")));
        if (OperatingSystem.IsWindows()) // DPAPI: the copy itself is encrypted too
            Assert.DoesNotContain("AIza-secret-123", File.ReadAllText(Path.Combine(dir, "profiles", "tablet.bin")));
    }

    [Fact]
    public void Unpairing_deletes_the_copy_and_nothing_is_offered_without_another_device()
    {
        var store = new DeviceProfileStore(TempDir());
        Assert.Null(store.Latest("phone"));
        store.Save(Device("phone", "Telefono"), new JsonObject { ["a"] = 1 });
        Assert.Null(store.Latest("phone")); // its own copy is never offered back
        store.Save(Device("tablet", "Tablet"), new JsonObject { ["a"] = 2 });
        store.Remove("tablet");
        Assert.Null(store.Latest("phone"));
        Assert.Single(store.List());
    }

    [Fact]
    public void A_profile_that_is_too_large_is_refused()
    {
        var store = new DeviceProfileStore(TempDir());
        var big = new JsonObject { ["x"] = new string('a', DeviceProfileStore.MaxBytes + 1) };
        Assert.Throws<ArgumentException>(() => store.Save(Device("tablet", "Tablet"), big));
        Assert.Empty(store.List());
    }

    [Fact]
    public void The_invite_link_is_the_same_pairing_link_as_the_PC_QR_code()
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        var devices = new DeviceRegistry(dir);
        var code = devices.CurrentPairingCode();
        var uri = PairingUri.Build("192.168.1.20", 5287, code, "AB12", "100.64.0.9");
        Assert.Equal($"pcc://pair?host=192.168.1.20&port=5287&code={code}&fp=AB12&remote=100.64.0.9", uri);
        Assert.NotNull(devices.Pair(code, "Telefono")); // the invited phone pairs with that code, once
        Assert.Null(devices.Pair(code, "Altro"));
    }
}
