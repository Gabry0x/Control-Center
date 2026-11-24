using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

public class AppIconTests
{
    private sealed class FakeIcons : IAppIconService
    {
        public List<string> Asked { get; } = new();
        public bool IsSupported => true;
        public byte[]? GetPng(string path, int size) { Asked.Add(path); return path.EndsWith("tool.exe") ? new byte[] { 1, 2, 3 } : null; }
    }

    [Fact]
    public async Task Icon_of_an_alias_target_is_returned_as_png_without_the_path()
    {
        var exe = Path.Combine(Directory.CreateTempSubdirectory("pcc-icon-").FullName, "tool.exe");
        File.WriteAllBytes(exe, Array.Empty<byte>());
        var icons = new FakeIcons();
        var h = new TestHost(appIcons: icons);
        h.Plugins.Configure("com.pcc.applications", O(("customApps", O(("mytool", exe)))));

        var r = await h.Run("application.icon", O(("application", "mytool")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(Convert.ToBase64String(new byte[] { 1, 2, 3 }), r.Data!["png"]!.ToString());
        Assert.Null(r.Data!["path"]);
        Assert.Contains(exe, icons.Asked);
    }

    [Fact]
    public async Task Unknown_app_or_no_desktop_support_fails_cleanly()
    {
        Assert.Equal(ActionStatus.Failed, (await new TestHost(appIcons: new FakeIcons()).Run("application.icon", O(("application", "zzz-not-an-app")))).Status);
        Assert.Equal(ActionStatus.Failed, (await new TestHost().Run("application.icon", O(("application", "notepad")))).Status);
    }
}
