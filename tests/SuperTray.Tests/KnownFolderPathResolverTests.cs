using SuperTray.Core.Services;
using Xunit;

namespace SuperTray.Tests;

public sealed class KnownFolderPathResolverTests
{
    private static readonly Guid LocalAppDataGuid = Guid.Parse("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");
    private static readonly Guid SystemGuid = Guid.Parse("1AC14E77-02E7-4E5D-B744-2EB1AE5198B7");
    private static readonly Guid ProgramFilesX86Guid = Guid.Parse("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E");

    [Fact]
    public void ResolvePath_ExpandsKnownFolderGuid_UsingResolver()
    {
        var folderResolver = new FakeKnownFolderResolver()
            .WithFolder(LocalAppDataGuid, @"C:\Users\Alice\AppData\Local\");
        var resolver = new KnownFolderPathResolver(folderResolver);

        string resolved = resolver.ResolvePath(
            "{f1b32785-6fba-4fcf-9d55-7b8e7f157091}\\Discord\\app-1.0.9163\\Discord.exe");

        Assert.Equal(@"C:\Users\Alice\AppData\Local\Discord\app-1.0.9163\Discord.exe", resolved);
    }

    [Fact]
    public void ResolvePath_FallsBackToEnvironmentVariables_WhenKnownFolderResolverReturnsNull()
    {
        var env = new Dictionary<string, string>
        {
            ["SystemRoot"] = @"C:\Windows",
            ["ProgramFiles(x86)"] = @"C:\Program Files (x86)",
            ["LOCALAPPDATA"] = @"C:\Users\Bob\AppData\Local"
        };
        var resolver = new KnownFolderPathResolver(new FakeKnownFolderResolver(), env);

        Assert.Equal(
            @"C:\Windows\System32\SecurityHealthSystray.exe",
            resolver.ResolvePath($"{{{SystemGuid}}}\\SecurityHealthSystray.exe"));

        Assert.Equal(
            @"C:\Program Files (x86)\Steam\steam.exe",
            resolver.ResolvePath($"{{{ProgramFilesX86Guid}}}\\Steam\\steam.exe"));

        Assert.Equal(
            @"C:\Users\Bob\AppData\Local\Programs\Microsoft VS Code\Code.exe",
            resolver.ResolvePath(@"{5CD7AEE2-2219-4A67-B85D-6C9CE15660CB}\Microsoft VS Code\Code.exe"));
    }

    [Fact]
    public void ResolvePath_ExpandsPercentEnvVars_AndTrimsOuterQuotes()
    {
        var env = new Dictionary<string, string>
        {
            ["LOCALAPPDATA"] = @"%USERPROFILE%\AppData\Local",
            ["USERPROFILE"] = @"C:\Users\Alice"
        };
        var resolver = new KnownFolderPathResolver(environmentVariables: env);

        string resolved = resolver.ResolvePath("\"%LOCALAPPDATA%\\Slack\\slack.exe\"");

        Assert.Equal(@"C:\Users\Alice\AppData\Local\Slack\slack.exe", resolved);
    }

    [Fact]
    public void ResolvePath_HandlesNullWhitespaceAndUnknownGuid()
    {
        var resolver = new KnownFolderPathResolver(new FakeKnownFolderResolver());

        Assert.Equal(string.Empty, resolver.ResolvePath(null));
        Assert.Equal(string.Empty, resolver.ResolvePath("   "));
        Assert.Equal(
            @"{00000000-0000-0000-0000-000000000001}\custom\app.exe",
            resolver.ResolvePath(@"{00000000-0000-0000-0000-000000000001}\custom\app.exe"));
    }

    [Theory]
    [InlineData(@"C:\Users\Alice\AppData\Local\Discord\app-1.0.9163\Discord.exe", "Discord.exe")]
    [InlineData(@"C:/Program Files/Tools/TrayTool.EXE", "TrayTool.EXE")]
    [InlineData("\"C:\\Apps\\My App\\helper.exe\"", "helper.exe")]
    [InlineData(@"Microsoft.ScreenSketch_8wekyb3d8bbwe!App", "")]
    [InlineData(@"ms-appx://Microsoft.Windows.Photos/App", "")]
    [InlineData("", "")]
    public void ExtractExeName_HandlesSeparatorsAndNonExeIdentifiers(string input, string expected)
    {
        var resolver = new KnownFolderPathResolver();

        Assert.Equal(expected, resolver.ExtractExeName(input));
    }

    [Fact]
    public void ComputeNormalizedExeKey_MatchesElectronVersionUpdates_AndFallsBackForAumidOrSubkey()
    {
        var resolver = new KnownFolderPathResolver();

        string v1Key = resolver.ComputeNormalizedExeKey(
            "Discord.exe",
            @"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Discord\app-1.0.9163\Discord.exe",
            @"C:\Users\Alice\AppData\Local\Discord\app-1.0.9163\Discord.exe",
            "subkey-1");

        string v2Key = resolver.ComputeNormalizedExeKey(
            "Discord.exe",
            @"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Discord\app-1.0.9164\Discord.exe",
            @"C:\Users\Alice\AppData\Local\Discord\app-1.0.9164\Discord.exe",
            "subkey-2");

        Assert.Equal("discord.exe", v1Key);
        Assert.Equal(v1Key, v2Key);

        Assert.Equal(
            "microsoft.windowsterminal_8wekyb3d8bbwe!app",
            resolver.ComputeNormalizedExeKey("", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "999"));

        Assert.Equal(
            "subkey-only-id",
            resolver.ComputeNormalizedExeKey("", "", "", "SubKey-Only-ID"));
    }

    [Theory]
    [InlineData(@"C:\Windows\explorer.exe", true)]
    [InlineData(@"C:\Windows\System32\SecurityHealthSystray.exe", true)]
    [InlineData(@"C:\Windows\SysWOW64\OneDriveSetup.exe", true)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.Paint_1.0\mspaint.exe", true)]
    [InlineData(@"%SystemRoot%\System32\taskmgr.exe", true)]
    [InlineData(@"C:\Program Files\PowerToys\PowerToys.exe", false)]
    public void IsWindowsSystemPath_DetectsSystemLocations(string path, bool expected)
    {
        var resolver = new KnownFolderPathResolver();

        Assert.Equal(expected, resolver.IsWindowsSystemPath(path));
    }

    [Theory]
    [InlineData("ms-appx://Microsoft.Windows.Photos/Assets/Logo.png", "", true)]
    [InlineData(@"shell:AppsFolder\Microsoft.BingWeather_8wekyb3d8bbwe!App", "", true)]
    [InlineData("Microsoft.ScreenSketch_8wekyb3d8bbwe!App", "Microsoft.ScreenSketch_8wekyb3d8bbwe!App", true)]
    [InlineData(@"C:\Program Files\WindowsApps\Pkg_1.0\app.exe", @"C:\Program Files\WindowsApps\Pkg_1.0\app.exe", true)]
    [InlineData("Windows.SystemToast.SecurityAndMaintenance", "Windows.SystemToast.SecurityAndMaintenance", true)]
    [InlineData(@"C:\Users\Alice\AppData\Local\Missing\app.exe", @"C:\Users\Alice\AppData\Local\Missing\app.exe", false)]
    [InlineData(@"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Missing\app.exe", "", false)]
    public void IsPackagedOrAumidPath_DetectsStoreAndAumidEntries(string raw, string resolved, bool expected)
    {
        var resolver = new KnownFolderPathResolver();

        Assert.Equal(expected, resolver.IsPackagedOrAumidPath(raw, resolved));
    }

    [Theory]
    [InlineData(@"\\nas\tools\tray.exe", true)]
    [InlineData(@"\\?\UNC\server\share\tray.exe", true)]
    [InlineData(@"C:\Tools\tray.exe", false)]
    [InlineData(@"\\?\C:\Tools\tray.exe", false)]
    public void IsNetworkUncPath_DetectsUncPaths(string path, bool expected)
    {
        var resolver = new KnownFolderPathResolver();

        Assert.Equal(expected, resolver.IsNetworkUncPath(path));
    }
}
