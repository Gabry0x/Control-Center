using System.Net;
using PcControlCenter.Agent.Services;

namespace PcControlCenter.Tests;

public class RemoteAccessTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "pcc-remote-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("100.64.0.1", true)]
    [InlineData("100.101.102.103", true)]
    [InlineData("100.127.255.254", true)]
    [InlineData("100.63.255.255", false)]
    [InlineData("100.128.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("192.168.1.10", false)]
    [InlineData("fd7a:115c:a1e0::1", true)]
    [InlineData("fd7a:115c:a1e1::1", false)]
    [InlineData("::ffff:100.100.1.1", true)]
    public void Tailscale_ranges_are_recognised(string address, bool expected) =>
        Assert.Equal(expected, RemoteAccess.IsTailscale(IPAddress.Parse(address)));

    [Fact]
    public void Off_by_default_only_the_home_network_is_allowed()
    {
        var remote = new RemoteAccess(TempDir(), () => []);
        Assert.False(remote.Enabled);
        Assert.True(remote.Allows(IPAddress.Parse("192.168.1.20")));
        Assert.False(remote.Allows(IPAddress.Parse("100.100.1.1")));
        Assert.False(remote.Allows(IPAddress.Parse("8.8.8.8")));
    }

    [Fact]
    public void When_on_Tailscale_is_allowed_but_the_rest_of_the_Internet_is_not_and_the_choice_is_kept()
    {
        var dir = TempDir();
        var remote = new RemoteAccess(dir, () => []);
        bool? changed = null;
        remote.Changed += on => changed = on;
        remote.SetEnabled(true);
        Assert.True(changed);
        Assert.True(remote.Allows(IPAddress.Parse("100.100.1.1")));
        Assert.True(remote.Allows(IPAddress.Parse("fd7a:115c:a1e0::5")));
        Assert.False(remote.Allows(IPAddress.Parse("8.8.8.8")));
        Assert.False(remote.Allows(IPAddress.Parse("100.128.0.1")));
        Assert.True(new RemoteAccess(dir, () => []).Enabled); // saved
        remote.SetEnabled(false);
        Assert.False(new RemoteAccess(dir, () => []).Enabled);
    }

    [Fact]
    public void The_Tailscale_adapter_address_is_preferred()
    {
        var remote = new RemoteAccess(TempDir(), () =>
        [
            ("Ethernet", "Realtek", IPAddress.Parse("192.168.1.20")),
            ("Other VPN", "Some VPN", IPAddress.Parse("100.70.0.9")),
            ("Tailscale", "Tailscale Tunnel", IPAddress.Parse("fd7a:115c:a1e0::9")),
            ("Tailscale", "Tailscale Tunnel", IPAddress.Parse("100.99.1.2")),
        ]);
        Assert.Equal("100.99.1.2", remote.TailscaleAddress());
        Assert.Null(new RemoteAccess(TempDir(), () => [("Ethernet", "Realtek", IPAddress.Parse("192.168.1.20"))]).TailscaleAddress());
    }

    [Fact]
    public void Pairing_link_carries_the_away_address_only_when_given()
    {
        Assert.DoesNotContain("remote=", PairingUri.Build("192.168.1.20", 5287, "123456", "AB"));
        Assert.EndsWith("&remote=100.99.1.2", PairingUri.Build("192.168.1.20", 5287, "123456", "AB", "100.99.1.2"));
    }
}
