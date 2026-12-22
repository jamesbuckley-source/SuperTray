using SuperTray.Core.Services;
using Xunit;

namespace SuperTray.Tests;

public sealed class AppNameResolverTests
{
    [Fact]
    public void ResolveName_PrefersPeMetadata_ThenCleanedTooltip_ThenExeStem()
    {
        var probe = new FakeFileSystemProbe()
            .WithPeName(@"C:\Apps\Discord.exe", "  Discord  ")
            .WithPeName(@"C:\Apps\BlankPe.exe", "   ")
            .WithPeName(@"C:\Apps\TodoPe.exe", "N/A");

        var resolver = new AppNameResolver(probe);

        Assert.Equal("Discord", resolver.ResolveName(@"C:\Apps\Discord.exe", "Discord Tooltip", "Discord.exe"));
        Assert.Equal("ShareX Capture", resolver.ResolveName(@"C:\Apps\BlankPe.exe", "\r\n  ShareX Capture  \nIdle", "ShareX.exe"));
        Assert.Equal("steam", resolver.ResolveName(@"C:\Apps\TodoPe.exe", "   \n  ", "steam.exe"));
        Assert.Equal("subkey-99", resolver.ResolveName(null, null, null, "subkey-99"));
        Assert.Equal("Unknown App", resolver.ResolveName(null, null, null, null));
    }
}
