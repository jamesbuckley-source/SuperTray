using SuperTray.Core.Models;
using SuperTray.Core.Services;
using Xunit;

namespace SuperTray.Tests;

public sealed class TrayFilterEngineTests
{
    private static List<TrayIconEntry> CreateSampleEntries() =>
    [
        new()
        {
            SubKeyName = "1",
            AppName = "Discord",
            ExeName = "Discord.exe",
            ResolvedExecutablePath = @"C:\Users\Alice\AppData\Local\Discord\Discord.exe",
            InitialTooltip = "Discord - Voice Connected",
            IsPromoted = true,
            Status = TrayIconStatus.Running
        },
        new()
        {
            SubKeyName = "2",
            AppName = "ShareX",
            ExeName = "ShareX.exe",
            ResolvedExecutablePath = @"C:\Program Files\ShareX\ShareX.exe",
            InitialTooltip = "ShareX",
            IsPromoted = false,
            Status = TrayIconStatus.Installed
        },
        new()
        {
            SubKeyName = "3",
            AppName = "Alpha Legacy",
            ExeName = "alpha.exe",
            ResolvedExecutablePath = @"D:\OldApps\alpha.exe",
            InitialTooltip = "Old Alpha Tool",
            IsPromoted = false,
            Status = TrayIconStatus.Stale
        },
        new()
        {
            SubKeyName = "4",
            AppName = "Bluetooth",
            ExeName = "",
            ResolvedExecutablePath = "Windows.Bluetooth",
            InitialTooltip = "Bluetooth Devices",
            IsPromoted = true,
            Status = TrayIconStatus.SystemOrPackaged
        }
    ];

    [Fact]
    public void ComputeCounts_ReturnsAccurateBreakdown()
    {
        var engine = new TrayFilterEngine();
        var counts = engine.ComputeCounts(CreateSampleEntries());

        Assert.Equal((4, 2, 2, 1, 1), counts);
    }

    [Theory]
    [InlineData(TrayFilterMode.All, 4)]
    [InlineData(TrayFilterMode.Shown, 2)]
    [InlineData(TrayFilterMode.Hidden, 2)]
    [InlineData(TrayFilterMode.Running, 1)]
    [InlineData(TrayFilterMode.Stale, 1)]
    public void FilterAndSort_AppliesFilterModes(TrayFilterMode mode, int expectedCount)
    {
        var engine = new TrayFilterEngine();
        IReadOnlyList<TrayIconEntry> result = engine.FilterAndSort(
            CreateSampleEntries(),
            searchQuery: null,
            filterMode: mode,
            sortMode: TraySortMode.AppNameAsc);

        Assert.Equal(expectedCount, result.Count);
    }

    [Theory]
    [InlineData("discord", "1")]
    [InlineData("SHAREX.EXE", "2")]
    [InlineData(@"D:\OldApps", "3")]
    [InlineData("devices", "4")]
    public void FilterAndSort_SearchesAcrossAppNameExePathAndTooltipCaseInsensitively(string query, string expectedSubKey)
    {
        var engine = new TrayFilterEngine();
        IReadOnlyList<TrayIconEntry> result = engine.FilterAndSort(
            CreateSampleEntries(),
            query,
            TrayFilterMode.All,
            TraySortMode.AppNameAsc);

        TrayIconEntry match = Assert.Single(result);
        Assert.Equal(expectedSubKey, match.SubKeyName);
    }

    [Fact]
    public void FilterAndSort_OrdersCorrectlyForAllSortModes()
    {
        var engine = new TrayFilterEngine();
        List<TrayIconEntry> sample = CreateSampleEntries();

        Assert.Equal(
            ["Alpha Legacy", "Bluetooth", "Discord", "ShareX"],
            engine.FilterAndSort(sample, null, TrayFilterMode.All, TraySortMode.AppNameAsc).Select(e => e.AppName));

        Assert.Equal(
            ["Bluetooth", "Discord", "Alpha Legacy", "ShareX"],
            engine.FilterAndSort(sample, null, TrayFilterMode.All, TraySortMode.ShownFirst).Select(e => e.AppName));

        Assert.Equal(
            ["Discord", "Alpha Legacy", "Bluetooth", "ShareX"],
            engine.FilterAndSort(sample, null, TrayFilterMode.All, TraySortMode.RunningFirst).Select(e => e.AppName));

        Assert.Equal(
            ["alpha.exe", "Discord.exe", "ShareX.exe", ""],
            engine.FilterAndSort(sample, null, TrayFilterMode.All, TraySortMode.ExeNameAsc).Select(e => e.ExeName));
    }
}
