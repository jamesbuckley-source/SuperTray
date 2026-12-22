using SuperTray.Core.Models;
using SuperTray.Core.Services;
using Xunit;

namespace SuperTray.Tests;

public sealed class UpdateServiceTests
{
    [Theory]
    [InlineData("v1.1.0", 1, 1, 0, 0)]
    [InlineData("V2.0", 2, 0, 0, 0)]
    [InlineData("1.2.3.4", 1, 2, 3, 4)]
    [InlineData("v1.2.0-rc1", 1, 2, 0, 0)]
    [InlineData("v1.4.2+build.99", 1, 4, 2, 0)]
    [InlineData("  v3.5.1-beta.2+sha123  ", 3, 5, 1, 0)]
    public void TryParseTagVersion_ValidTags_ReturnsNormalizedFourPartVersion(
        string tag,
        int major,
        int minor,
        int build,
        int revision)
    {
        bool parsed = GitHubReleaseParser.TryParseTagVersion(tag, out Version version);

        Assert.True(parsed);
        Assert.Equal(new Version(major, minor, build, revision), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("v")]
    [InlineData("V-beta")]
    [InlineData("1")]
    [InlineData("release-latest")]
    [InlineData("v1.2.3.4.5")]
    [InlineData("v 1.2.0")]
    public void TryParseTagVersion_InvalidTags_ReturnsFalse(string? tag)
    {
        bool parsed = GitHubReleaseParser.TryParseTagVersion(tag, out _);

        Assert.False(parsed);
    }

    [Fact]
    public void IsNewerVersion_NormalizesUndefinedComponents_AndDetectsUpgradesOnly()
    {
        Assert.True(GitHubReleaseParser.IsNewerVersion(new Version(1, 0, 5, 0), new Version(1, 1, 0)));
        Assert.True(GitHubReleaseParser.IsNewerVersion(new Version(1, 0), new Version(1, 0, 0, 1)));

        // 1.1.0.0 vs 1.1.0 should be treated as equal (not newer)
        Assert.False(GitHubReleaseParser.IsNewerVersion(new Version(1, 1, 0, 0), new Version(1, 1, 0)));
        Assert.False(GitHubReleaseParser.IsNewerVersion(new Version(1, 1, 0), new Version(1, 1, 0, 0)));
        Assert.False(GitHubReleaseParser.IsNewerVersion(new Version(1, 1), new Version(1, 1, 0, 0)));

        // Downgrade should return false
        Assert.False(GitHubReleaseParser.IsNewerVersion(new Version(1, 2, 0, 0), new Version(1, 1, 9, 0)));
    }

    [Fact]
    public void ShouldRunScheduledCheck_RespectsAutoCheckFlagAnd24HourInterval()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

        var disabledSettings = new AppSettings
        {
            AutoCheckUpdatesEnabled = false,
            LastUpdateCheckUtc = null,
        };
        Assert.False(GitHubReleaseParser.ShouldRunScheduledCheck(disabledSettings, now));

        var neverCheckedSettings = new AppSettings
        {
            AutoCheckUpdatesEnabled = true,
            LastUpdateCheckUtc = null,
        };
        Assert.True(GitHubReleaseParser.ShouldRunScheduledCheck(neverCheckedSettings, now));

        var checked23h59mAgo = new AppSettings
        {
            AutoCheckUpdatesEnabled = true,
            LastUpdateCheckUtc = now - TimeSpan.FromHours(23) - TimeSpan.FromMinutes(59),
        };
        Assert.False(GitHubReleaseParser.ShouldRunScheduledCheck(checked23h59mAgo, now));

        var checked24h00mAgo = new AppSettings
        {
            AutoCheckUpdatesEnabled = true,
            LastUpdateCheckUtc = now - TimeSpan.FromHours(24),
        };
        Assert.True(GitHubReleaseParser.ShouldRunScheduledCheck(checked24h00mAgo, now));
    }

    [Theory]
    [InlineData(true, "x64", "SuperTray-MSIX-x64.zip")]
    [InlineData(true, "ARM64", "SuperTray-MSIX-ARM64.zip")]
    [InlineData(false, "x64", "SuperTray-Portable-x64.zip")]
    [InlineData(false, "arm64", "SuperTray-Portable-ARM64.zip")]
    [InlineData(false, "X64", "SuperTray-Portable-x64.zip")]
    public void GetExpectedAssetName_ReturnsExpectedPackageAndArchName(
        bool isPackaged,
        string architecture,
        string expected)
    {
        string actual = GitHubReleaseParser.GetExpectedAssetName(isPackaged, architecture);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ParseLatestReleaseJson_UpdateAvailableWithMatchingAssetAndChecksums_ReturnsPopulatedResult()
    {
        const string json = """
        {
          "tag_name": "v1.2.0",
          "html_url": "https://github.com/jamesbuckley-source/SuperTray/releases/tag/v1.2.0",
          "body": "## Changes\n- Added auto-update support",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "SuperTray-Portable-x64.zip",
              "browser_download_url": "https://github.com/jamesbuckley-source/SuperTray/releases/download/v1.2.0/SuperTray-Portable-x64.zip",
              "size": 12345678
            },
            {
              "name": "SuperTray-MSIX-ARM64.zip",
              "browser_download_url": "https://github.com/jamesbuckley-source/SuperTray/releases/download/v1.2.0/SuperTray-MSIX-ARM64.zip",
              "size": 23456789
            },
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "https://github.com/jamesbuckley-source/SuperTray/releases/download/v1.2.0/SHA256SUMS.txt",
              "size": 256
            }
          ]
        }
        """;

        var current = new Version(1, 0, 5, 0);
        UpdateCheckResult result = GitHubReleaseParser.ParseLatestReleaseJson(json, current, isPackaged: false, "x64");

        Assert.True(result.IsUpdateAvailable);
        Assert.False(result.NoReleasesPublished);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(current, result.CurrentVersion);
        Assert.Equal(new Version(1, 2, 0, 0), result.LatestVersion);
        Assert.Equal("v1.2.0", result.LatestTag);
        Assert.Equal("## Changes\n- Added auto-update support", result.ReleaseNotes);
        Assert.Equal("https://github.com/jamesbuckley-source/SuperTray/releases/tag/v1.2.0", result.ReleasePageUrl);
        Assert.Equal("SuperTray-Portable-x64.zip", result.AssetFileName);
        Assert.Equal("https://github.com/jamesbuckley-source/SuperTray/releases/download/v1.2.0/SuperTray-Portable-x64.zip", result.AssetDownloadUrl);
        Assert.Equal(12345678L, result.AssetSizeBytes);
        Assert.Equal("https://github.com/jamesbuckley-source/SuperTray/releases/download/v1.2.0/SHA256SUMS.txt", result.ChecksumsAssetUrl);
    }

    [Fact]
    public void ParseLatestReleaseJson_SupportsFallbackAssetNamePattern()
    {
        const string json = """
        {
          "tag_name": "v1.3.0",
          "html_url": "https://github.com/jamesbuckley-source/SuperTray/releases/tag/v1.3.0",
          "body": "Release notes",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "SuperTray-v1.3.0-MSIX-ARM64.zip",
              "browser_download_url": "https://example.invalid/SuperTray-v1.3.0-MSIX-ARM64.zip",
              "size": 999
            }
          ]
        }
        """;

        UpdateCheckResult result = GitHubReleaseParser.ParseLatestReleaseJson(
            json,
            new Version(1, 2, 0),
            isPackaged: true,
            "ARM64");

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("SuperTray-v1.3.0-MSIX-ARM64.zip", result.AssetFileName);
        Assert.Equal("https://example.invalid/SuperTray-v1.3.0-MSIX-ARM64.zip", result.AssetDownloadUrl);
        Assert.Equal(999L, result.AssetSizeBytes);
    }

    [Fact]
    public void ParseLatestReleaseJson_AlreadyUpToDate_ReturnsIsUpdateAvailableFalse()
    {
        const string json = """
        {
          "tag_name": "v1.1.0",
          "html_url": "https://github.com/jamesbuckley-source/SuperTray/releases/tag/v1.1.0",
          "body": "Current release",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "SuperTray-Portable-x64.zip",
              "browser_download_url": "https://example.invalid/SuperTray-Portable-x64.zip",
              "size": 500
            }
          ]
        }
        """;

        UpdateCheckResult result = GitHubReleaseParser.ParseLatestReleaseJson(
            json,
            new Version(1, 1, 0, 0),
            isPackaged: false,
            "x64");

        Assert.False(result.IsUpdateAvailable);
        Assert.Null(result.ErrorMessage);
        Assert.False(result.NoReleasesPublished);
        Assert.Equal(new Version(1, 1, 0, 0), result.LatestVersion);
    }

    [Fact]
    public void ParseLatestReleaseJson_MissingMatchingAsset_ReturnsIsUpdateAvailableFalse()
    {
        const string json = """
        {
          "tag_name": "v2.0.0",
          "html_url": "https://github.com/jamesbuckley-source/SuperTray/releases/tag/v2.0.0",
          "body": "ARM64 only",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "SuperTray-Portable-ARM64.zip",
              "browser_download_url": "https://example.invalid/SuperTray-Portable-ARM64.zip",
              "size": 500
            }
          ]
        }
        """;

        UpdateCheckResult result = GitHubReleaseParser.ParseLatestReleaseJson(
            json,
            new Version(1, 0, 0, 0),
            isPackaged: false,
            "x64");

        Assert.False(result.IsUpdateAvailable);
        Assert.Null(result.AssetDownloadUrl);
        Assert.Equal(new Version(2, 0, 0, 0), result.LatestVersion);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ParseLatestReleaseJson_DraftOrPrerelease_IsIgnored(bool draft, bool prerelease)
    {
        string json = $$"""
        {
          "tag_name": "v9.9.9",
          "html_url": "https://github.com/jamesbuckley-source/SuperTray/releases/tag/v9.9.9",
          "body": "Preview",
          "draft": {{draft.ToString().ToLowerInvariant()}},
          "prerelease": {{prerelease.ToString().ToLowerInvariant()}},
          "assets": [
            {
              "name": "SuperTray-Portable-x64.zip",
              "browser_download_url": "https://example.invalid/SuperTray-Portable-x64.zip",
              "size": 500
            }
          ]
        }
        """;

        UpdateCheckResult result = GitHubReleaseParser.ParseLatestReleaseJson(
            json,
            new Version(1, 0, 0, 0),
            isPackaged: false,
            "x64");

        Assert.False(result.IsUpdateAvailable);
        Assert.True(result.NoReleasesPublished);
        Assert.Null(result.ErrorMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{ not valid json")]
    [InlineData("[]")]
    public void ParseLatestReleaseJson_InvalidJson_ReturnsErrorResult(string json)
    {
        var current = new Version(1, 0, 5, 0);
        UpdateCheckResult result = GitHubReleaseParser.ParseLatestReleaseJson(json, current, false, "x64");

        Assert.False(result.IsUpdateAvailable);
        Assert.Equal(current, result.CurrentVersion);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ParseExpectedSha256_HandlesStandardBinaryPathAndInvalidLines()
    {
        const string hash1 = "A1B2C3D4E5F60718293A4B5C6D7E8F90123456789ABCDEF0123456789ABCDEF0";
        const string hash2 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string hash3 = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

        string manifest = $"""
            # SHA256 checksums
            {hash1}  SuperTray-Portable-x64.zip
            {hash2} *SuperTray-MSIX-ARM64.zip
            {hash3}  artifacts/release/SuperTray-Portable-ARM64.zip
            shortbadhash  SuperTray-Broken.zip
            zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz  SuperTray-NonHex.zip
            """;

        Assert.Equal(
            hash1.ToLowerInvariant(),
            GitHubReleaseParser.ParseExpectedSha256(manifest, "SuperTray-Portable-x64.zip"));

        Assert.Equal(
            hash2,
            GitHubReleaseParser.ParseExpectedSha256(manifest, "supertray-msix-arm64.zip"));

        Assert.Equal(
            hash3,
            GitHubReleaseParser.ParseExpectedSha256(manifest, "SuperTray-Portable-ARM64.zip"));

        Assert.Null(GitHubReleaseParser.ParseExpectedSha256(manifest, "SuperTray-Missing.zip"));
        Assert.Null(GitHubReleaseParser.ParseExpectedSha256(manifest, "SuperTray-Broken.zip"));
        Assert.Null(GitHubReleaseParser.ParseExpectedSha256(manifest, "SuperTray-NonHex.zip"));
        Assert.Null(GitHubReleaseParser.ParseExpectedSha256("", "SuperTray-Portable-x64.zip"));
    }

    [Fact]
    public void AppSettingsAndUpdateCheckResultDefaults_AreBackwardCompatible()
    {
        var settings = new AppSettings();
        Assert.True(settings.AutoCheckUpdatesEnabled);
        Assert.Null(settings.LastUpdateCheckUtc);
        Assert.Null(settings.SkippedUpdateVersion);

        var current = new Version(1, 0, 5);
        UpdateCheckResult upToDate = UpdateCheckResult.UpToDate(
            current,
            new Version(1, 0, 5, 0),
            "v1.0.5",
            "https://github.com/jamesbuckley-source/SuperTray/releases/tag/v1.0.5");
        Assert.False(upToDate.IsUpdateAvailable);
        Assert.Equal("v1.0.5", upToDate.LatestTag);
        Assert.Equal("https://github.com/jamesbuckley-source/SuperTray/releases/tag/v1.0.5", upToDate.ReleasePageUrl);

        UpdateCheckResult noReleases = UpdateCheckResult.NoReleases(current);
        Assert.False(noReleases.IsUpdateAvailable);
        Assert.True(noReleases.NoReleasesPublished);

        UpdateCheckResult error = UpdateCheckResult.Error(current, "Network timeout");
        Assert.False(error.IsUpdateAvailable);
        Assert.Equal("Network timeout", error.ErrorMessage);

        Assert.Equal(
            "https://api.github.com/repos/jamesbuckley-source/SuperTray/releases/latest",
            GitHubReleaseParser.LatestReleaseApiUrl);
        Assert.Equal(TimeSpan.FromHours(24), GitHubReleaseParser.DefaultCheckInterval);
    }
}
