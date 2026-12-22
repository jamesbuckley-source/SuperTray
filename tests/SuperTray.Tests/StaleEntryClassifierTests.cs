using SuperTray.Core.Models;
using SuperTray.Core.Services;
using Xunit;

namespace SuperTray.Tests;

public sealed class StaleEntryClassifierTests
{
    private static StaleEntryClassifier CreateClassifier(FakeFileSystemProbe probe)
    {
        var pathResolver = new KnownFolderPathResolver();
        return new StaleEntryClassifier(pathResolver, probe);
    }

    [Fact]
    public void Classify_RunningByFullPathOnFixedDrive_IsRunningAndNotProtected()
    {
        string exePath = @"C:\Program Files\PowerToys\PowerToys.exe";
        var probe = new FakeFileSystemProbe()
            .WithFixedDrive("C:")
            .WithExistingFile(exePath);
        var classifier = CreateClassifier(probe);

        var running = new HashSet<string> { exePath.ToLowerInvariant() };
        (TrayIconStatus status, bool isProtected) = classifier.Classify(exePath, exePath, "PowerToys.exe", running);

        Assert.Equal(TrayIconStatus.Running, status);
        Assert.False(isProtected);
    }

    [Fact]
    public void Classify_MissingExeEvenIfSameExeNameIsRunningElsewhere_IsStaleAndNotProtected()
    {
        string oldPath = @"C:\Users\Alice\AppData\Local\Discord\app-1.0.9163\Discord.exe";
        string newPath = @"C:\Users\Alice\AppData\Local\Discord\app-1.0.9164\Discord.exe";

        var probe = new FakeFileSystemProbe()
            .WithFixedDrive("C:")
            .WithExistingFile(newPath);
        var classifier = CreateClassifier(probe);

        var running = new HashSet<string> { newPath.ToLowerInvariant(), "discord.exe" };
        (TrayIconStatus status, bool isProtected) = classifier.Classify(oldPath, oldPath, "Discord.exe", running);

        Assert.Equal(TrayIconStatus.Stale, status);
        Assert.False(isProtected);
    }

    [Fact]
    public void Classify_SystemPathMatchingExeNameInRunning_IsRunningAndProtected()
    {
        string sysPath = @"C:\Windows\System32\SecurityHealthSystray.exe";
        var probe = new FakeFileSystemProbe().WithFixedDrive("C:");
        var classifier = CreateClassifier(probe);

        var running = new HashSet<string> { "securityhealthsystray.exe" };
        (TrayIconStatus status, bool isProtected) = classifier.Classify(sysPath, sysPath, "SecurityHealthSystray.exe", running);

        Assert.Equal(TrayIconStatus.Running, status);
        Assert.True(isProtected);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\SecurityHealthSystray.exe", @"C:\Windows\System32\SecurityHealthSystray.exe", "SecurityHealthSystray.exe")]
    [InlineData(@"ms-appx://Microsoft.WindowsTerminal/App", @"ms-appx://Microsoft.WindowsTerminal/App", "")]
    [InlineData(@"Microsoft.ScreenSketch_8wekyb3d8bbwe!App", @"Microsoft.ScreenSketch_8wekyb3d8bbwe!App", "")]
    [InlineData(@"C:\Program Files\WindowsApps\App_1.0\app.exe", @"C:\Program Files\WindowsApps\App_1.0\app.exe", "app.exe")]
    [InlineData("", "", "")]
    public void Classify_SystemPackagedOrEmpty_IsSystemOrPackagedAndProtected(string raw, string resolved, string exe)
    {
        var probe = new FakeFileSystemProbe().WithFixedDrive("C:");
        var classifier = CreateClassifier(probe);

        (TrayIconStatus status, bool isProtected) = classifier.Classify(raw, resolved, exe, new HashSet<string>());

        Assert.Equal(TrayIconStatus.SystemOrPackaged, status);
        Assert.True(isProtected);
    }

    [Fact]
    public void Classify_NetworkUncPath_IsInstalledAndProtectedEvenIfOffline()
    {
        string uncPath = @"\\fileserver\apps\SyncTool.exe";
        var probe = new FakeFileSystemProbe().WithFixedDrive("C:");
        var classifier = CreateClassifier(probe);

        (TrayIconStatus status, bool isProtected) = classifier.Classify(uncPath, uncPath, "SyncTool.exe", new HashSet<string>());

        Assert.Equal(TrayIconStatus.Installed, status);
        Assert.True(isProtected);
    }

    [Fact]
    public void Classify_RemovableOrUnreadyDrive_IsInstalledAndProtected()
    {
        string usbPath = @"E:\PortableApps\Keepass\KeePass.exe";
        var probe = new FakeFileSystemProbe().WithFixedDrive("C:"); // E: is NOT a ready fixed drive
        var classifier = CreateClassifier(probe);

        (TrayIconStatus status, bool isProtected) = classifier.Classify(usbPath, usbPath, "KeePass.exe", new HashSet<string>());

        Assert.Equal(TrayIconStatus.Installed, status);
        Assert.True(isProtected);
    }

    [Fact]
    public void Classify_RunningOnRemovableDrive_IsRunningAndProtected()
    {
        string usbPath = @"E:\PortableApps\Keepass\KeePass.exe";
        var probe = new FakeFileSystemProbe()
            .WithFixedDrive("C:")
            .WithExistingFile(usbPath);
        var classifier = CreateClassifier(probe);

        var running = new HashSet<string> { usbPath.ToLowerInvariant(), "keepass.exe" };
        (TrayIconStatus status, bool isProtected) = classifier.Classify(usbPath, usbPath, "KeePass.exe", running);

        Assert.Equal(TrayIconStatus.Running, status);
        Assert.True(isProtected);
    }

    [Fact]
    public void Classify_FixedReadyDriveExistingFile_IsInstalledAndNotProtected()
    {
        string appPath = @"C:\Program Files\ShareX\ShareX.exe";
        var probe = new FakeFileSystemProbe()
            .WithFixedDrive("C:")
            .WithExistingFile(appPath);
        var classifier = CreateClassifier(probe);

        (TrayIconStatus status, bool isProtected) = classifier.Classify(appPath, appPath, "ShareX.exe", new HashSet<string>());

        Assert.Equal(TrayIconStatus.Installed, status);
        Assert.False(isProtected);
    }

    [Fact]
    public void Classify_FixedReadyDriveMissingFile_IsStaleAndNotProtected()
    {
        string missingPath = @"C:\Program Files\UninstalledApp\legacy.exe";
        var probe = new FakeFileSystemProbe().WithFixedDrive("C:");
        var classifier = CreateClassifier(probe);

        (TrayIconStatus status, bool isProtected) = classifier.Classify(missingPath, missingPath, "legacy.exe", new HashSet<string>());

        Assert.Equal(TrayIconStatus.Stale, status);
        Assert.False(isProtected);
    }
}
