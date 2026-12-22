using SuperTray.Core.Models;
using SuperTray.Core.Services;
using Xunit;

namespace SuperTray.Tests;

public sealed class SnapshotServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "SuperTrayTests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void CreateSnapshot_AndSerializeRoundTrip_PreservesEntriesAndIconBytes()
    {
        byte[] pngBytes = [137, 80, 78, 71, 13, 10, 26, 10];
        var folderResolver = new FakeKnownFolderResolver()
            .WithFolder(Guid.Parse("F1B32785-6FBA-4FCF-9D55-7B8E7F157091"), @"C:\Users\Alice\AppData\Local");
        var pathResolver = new KnownFolderPathResolver(folderResolver);

        var store = new InMemoryTrayRegistryStore()
            .WithRecord(new RawNotifyIconRecord
            {
                SubKeyName = "sub-1",
                RawExecutablePath = @"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Discord\app-1.0.9163\Discord.exe",
                InitialTooltip = "Discord",
                IsPromoted = true,
                HasIsPromotedValue = true,
                IconGuid = "{11111111-1111-1111-1111-111111111111}",
                Uid = 42,
                LastNotificationAddedTime = 133700000000000000L,
                IconSnapshotPng = pngBytes
            });

        var service = new SnapshotService();
        TraySnapshot snapshot = service.CreateSnapshot(store, pathResolver, "BeforeClean");
        string json = service.Serialize(snapshot);
        TraySnapshot roundTripped = service.Deserialize(json);

        Assert.Equal(1, roundTripped.SchemaVersion);
        Assert.Equal("BeforeClean", roundTripped.Reason);
        TraySnapshotEntry entry = Assert.Single(roundTripped.Entries);
        Assert.Equal("sub-1", entry.SubKeyName);
        Assert.Equal("discord.exe", entry.NormalizedExeKey);
        Assert.Equal(@"C:\Users\Alice\AppData\Local\Discord\app-1.0.9163\Discord.exe", entry.ResolvedExecutablePath);
        Assert.True(entry.IsPromoted);
        Assert.True(entry.HasIsPromotedValue);
        Assert.Equal(42u, entry.Uid);
        Assert.Equal(pngBytes, Convert.FromBase64String(entry.IconSnapshotBase64!));
    }

    [Fact]
    public void SaveAutoBackup_EnforcesRetentionOfTwentyNewestFiles()
    {
        var service = new SnapshotService();
        var createdPaths = new List<string>();
        DateTimeOffset baseTime = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        for (int i = 0; i < 25; i++)
        {
            var snapshot = new TraySnapshot
            {
                CreatedAtUtc = baseTime.AddMinutes(i),
                Reason = $"Backup-{i}"
            };

            string path = service.SaveAutoBackup(snapshot, _tempDir, maxRetention: 20);
            File.SetLastWriteTimeUtc(path, baseTime.AddMinutes(i).UtcDateTime);
            createdPaths.Add(path);
        }

        string[] remainingFiles = Directory.GetFiles(_tempDir, "*.json");
        Assert.Equal(20, remainingFiles.Length);

        for (int i = 0; i < 5; i++)
        {
            Assert.False(File.Exists(createdPaths[i]), $"Expected oldest backup {i} to be pruned.");
        }

        for (int i = 5; i < 25; i++)
        {
            Assert.True(File.Exists(createdPaths[i]), $"Expected recent backup {i} to be retained.");
        }
    }

    [Fact]
    public void RestoreSnapshot_ReconcilesExactUpdatedAndDeletedEntries()
    {
        var pathResolver = new KnownFolderPathResolver();
        var service = new SnapshotService();
        byte[] deletedPng = [1, 2, 3, 4];

        var snapshot = new TraySnapshot
        {
            Entries =
            [
                new TraySnapshotEntry
                {
                    SubKeyName = "exact-match",
                    RawExecutablePath = @"C:\Apps\ShareX\ShareX.exe",
                    ResolvedExecutablePath = @"C:\Apps\ShareX\ShareX.exe",
                    ExeName = "ShareX.exe",
                    NormalizedExeKey = "sharex.exe",
                    IsPromoted = true,
                    HasIsPromotedValue = true
                },
                new TraySnapshotEntry
                {
                    SubKeyName = "discord-old-subkey",
                    RawExecutablePath = @"C:\Users\Alice\AppData\Local\Discord\app-1.0.9163\Discord.exe",
                    ResolvedExecutablePath = @"C:\Users\Alice\AppData\Local\Discord\app-1.0.9163\Discord.exe",
                    ExeName = "Discord.exe",
                    NormalizedExeKey = "discord.exe",
                    IsPromoted = true,
                    HasIsPromotedValue = true
                },
                new TraySnapshotEntry
                {
                    SubKeyName = "deleted-subkey",
                    RawExecutablePath = @"C:\Apps\Removed\removed.exe",
                    ResolvedExecutablePath = @"C:\Apps\Removed\removed.exe",
                    ExeName = "removed.exe",
                    NormalizedExeKey = "removed.exe",
                    InitialTooltip = "Removed App",
                    IsPromoted = false,
                    HasIsPromotedValue = true,
                    IconSnapshotBase64 = Convert.ToBase64String(deletedPng)
                }
            ]
        };

        var store = new InMemoryTrayRegistryStore()
            .WithRecord(new RawNotifyIconRecord
            {
                SubKeyName = "exact-match",
                RawExecutablePath = @"C:\Apps\ShareX\ShareX.exe",
                IsPromoted = false,
                HasIsPromotedValue = true
            })
            .WithRecord(new RawNotifyIconRecord
            {
                SubKeyName = "discord-new-subkey",
                RawExecutablePath = @"C:\Users\Alice\AppData\Local\Discord\app-1.0.9164\Discord.exe",
                IsPromoted = false,
                HasIsPromotedValue = true
            });

        SnapshotRestoreReport report = service.RestoreSnapshot(snapshot, store, pathResolver, restoreDeletedEntries: true);

        Assert.Equal(2, report.UpdatedCount);
        Assert.Equal(1, report.RestoredDeletedCount);
        Assert.Equal(0, report.SkippedCount);

        IReadOnlyList<RawNotifyIconRecord> after = store.ReadAll();
        Assert.Equal(3, after.Count);
        Assert.True(after.Single(r => r.SubKeyName == "exact-match").IsPromoted);
        Assert.True(after.Single(r => r.SubKeyName == "discord-new-subkey").IsPromoted);
        Assert.DoesNotContain(after, r => r.SubKeyName == "discord-old-subkey");

        RawNotifyIconRecord restored = after.Single(r => r.SubKeyName == "deleted-subkey");
        Assert.Equal("Removed App", restored.InitialTooltip);
        Assert.Equal(deletedPng, restored.IconSnapshotPng);
    }

    [Fact]
    public void RestoreSnapshot_WhenRestoreDeletedFalse_SkipsDeletedAndDoesNotStealExactMatch()
    {
        var pathResolver = new KnownFolderPathResolver();
        var service = new SnapshotService();

        var snapshot = new TraySnapshot
        {
            Entries =
            [
                new TraySnapshotEntry
                {
                    SubKeyName = "sub-a",
                    RawExecutablePath = @"C:\Apps\Tool.exe",
                    ExeName = "Tool.exe",
                    NormalizedExeKey = "tool.exe",
                    IsPromoted = true,
                    HasIsPromotedValue = true
                },
                new TraySnapshotEntry
                {
                    SubKeyName = "sub-b",
                    RawExecutablePath = @"C:\Apps\Tool.exe",
                    ExeName = "Tool.exe",
                    NormalizedExeKey = "tool.exe",
                    IsPromoted = false,
                    HasIsPromotedValue = true
                }
            ]
        };

        var store = new InMemoryTrayRegistryStore()
            .WithRecord(new RawNotifyIconRecord
            {
                SubKeyName = "sub-b",
                RawExecutablePath = @"C:\Apps\Tool.exe",
                IsPromoted = true,
                HasIsPromotedValue = true
            });

        SnapshotRestoreReport report = service.RestoreSnapshot(snapshot, store, pathResolver, restoreDeletedEntries: false);

        // sub-b must match sub-b exactly (setting IsPromoted = false), while sub-a is skipped rather than stealing sub-b.
        Assert.Equal(1, report.UpdatedCount);
        Assert.Equal(0, report.RestoredDeletedCount);
        Assert.Equal(1, report.SkippedCount);
        Assert.False(store.ReadAll().Single(r => r.SubKeyName == "sub-b").IsPromoted);
    }
}
