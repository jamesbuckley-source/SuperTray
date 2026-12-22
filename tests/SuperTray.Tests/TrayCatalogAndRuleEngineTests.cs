using SuperTray.Core.Models;
using SuperTray.Core.Services;
using Xunit;

namespace SuperTray.Tests;

public sealed class TrayCatalogAndRuleEngineTests
{
    private static readonly Guid LocalAppDataGuid = Guid.Parse("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");

    [Fact]
    public void BuildCatalog_AndEvaluate_AppliesElectronVersionPathRuleAcrossSubkeyChange()
    {
        var folderResolver = new FakeKnownFolderResolver()
            .WithFolder(LocalAppDataGuid, @"C:\Users\Alice\AppData\Local");
        var pathResolver = new KnownFolderPathResolver(folderResolver);

        string newDiscordPath = @"C:\Users\Alice\AppData\Local\Discord\app-1.0.9164\Discord.exe";
        var fileProbe = new FakeFileSystemProbe()
            .WithFixedDrive("C:")
            .WithExistingFile(newDiscordPath, "Discord");

        var processInspector = new FakeProcessInspector()
            .WithRunning(newDiscordPath, "discord.exe");

        var store = new InMemoryTrayRegistryStore()
            .WithRecord(new RawNotifyIconRecord
            {
                SubKeyName = "discord-new-version-subkey",
                RawExecutablePath = @"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Discord\app-1.0.9164\Discord.exe",
                InitialTooltip = "Discord",
                IsPromoted = false,
                HasIsPromotedValue = true
            });

        var settings = new AppSettings
        {
            PinHidePersistenceEnabled = true,
            VisibilityRules = new Dictionary<string, VisibilityRule>
            {
                ["Discord.exe"] = new VisibilityRule
                {
                    NormalizedExeKey = "discord.exe",
                    IsPromoted = true,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    DisplayHint = "Discord"
                }
            }
        };

        var catalogService = new TrayCatalogService(
            store,
            pathResolver,
            new StaleEntryClassifier(pathResolver, fileProbe),
            new AppNameResolver(fileProbe),
            processInspector,
            fileProbe);

        IReadOnlyList<TrayIconEntry> entries = catalogService.BuildCatalog(settings);

        TrayIconEntry discord = Assert.Single(entries);
        Assert.Equal("Discord", discord.AppName);
        Assert.Equal("Discord.exe", discord.ExeName);
        Assert.Equal("discord.exe", discord.NormalizedExeKey);
        Assert.Equal(TrayIconStatus.Running, discord.Status);
        Assert.True(discord.PinnedRuleIsPromoted);
        Assert.False(discord.IsPromoted);

        var ruleEngine = new TrayRuleEngine();
        RuleEvaluationResult eval = ruleEngine.Evaluate(entries, settings);

        Assert.Contains("discord-new-version-subkey", eval.NewlyObservedSubKeys);
        VisibilityChangeAction action = Assert.Single(eval.VisibilityChanges);
        Assert.Equal("discord-new-version-subkey", action.SubKeyName);
        Assert.True(action.TargetIsPromoted);
        Assert.Empty(eval.StaleSubKeysToDelete);
    }

    [Fact]
    public void Evaluate_NewIconPolicies_OnlyApplyWhenNoPinRuleExists()
    {
        var entries = new List<TrayIconEntry>
        {
            new() { SubKeyName = "new-auto", NormalizedExeKey = "foo.exe", IsPromoted = false, Status = TrayIconStatus.Installed },
            new() { SubKeyName = "known-subkey", NormalizedExeKey = "bar.exe", IsPromoted = false, Status = TrayIconStatus.Installed },
            new() { SubKeyName = "new-with-rule", NormalizedExeKey = "baz.exe", IsPromoted = true, Status = TrayIconStatus.Installed }
        };

        var settings = new AppSettings
        {
            PinHidePersistenceEnabled = true,
            NewIconDefaultPolicy = NewIconPolicy.AutoShow,
            KnownSubKeys = new HashSet<string> { "known-subkey" },
            VisibilityRules = new Dictionary<string, VisibilityRule>
            {
                ["baz.exe"] = new VisibilityRule { NormalizedExeKey = "baz.exe", IsPromoted = false }
            }
        };

        var engine = new TrayRuleEngine();
        RuleEvaluationResult result = engine.Evaluate(entries, settings);

        Assert.Equal(2, result.NewlyObservedSubKeys.Count);
        Assert.Contains("new-auto", result.NewlyObservedSubKeys);
        Assert.Contains("new-with-rule", result.NewlyObservedSubKeys);
        Assert.DoesNotContain("known-subkey", result.NewlyObservedSubKeys);

        Assert.Equal(2, result.VisibilityChanges.Count);
        Assert.Contains(result.VisibilityChanges, c => c.SubKeyName == "new-auto" && c.TargetIsPromoted);
        Assert.Contains(result.VisibilityChanges, c => c.SubKeyName == "new-with-rule" && !c.TargetIsPromoted);
    }

    [Fact]
    public void Evaluate_AutoHidePolicy_EmitsHideActionForNewIcon()
    {
        var entries = new List<TrayIconEntry>
        {
            new() { SubKeyName = "new-icon", NormalizedExeKey = "newapp.exe", IsPromoted = true, Status = TrayIconStatus.Running }
        };

        var settings = new AppSettings
        {
            NewIconDefaultPolicy = NewIconPolicy.AutoHide
        };

        RuleEvaluationResult result = new TrayRuleEngine().Evaluate(entries, settings);

        VisibilityChangeAction action = Assert.Single(result.VisibilityChanges);
        Assert.Equal("new-icon", action.SubKeyName);
        Assert.False(action.TargetIsPromoted);
    }

    [Fact]
    public void Evaluate_SafeAutoClean_DeletesOnlyUnprotectedStaleEntries()
    {
        var entries = new List<TrayIconEntry>
        {
            new() { SubKeyName = "stale-safe", NormalizedExeKey = "old.exe", Status = TrayIconStatus.Stale, IsProtectedFromAutoClean = false },
            new() { SubKeyName = "stale-protected", NormalizedExeKey = "weird.exe", Status = TrayIconStatus.Stale, IsProtectedFromAutoClean = true },
            new() { SubKeyName = "system-entry", NormalizedExeKey = "sys.exe", Status = TrayIconStatus.SystemOrPackaged, IsProtectedFromAutoClean = true },
            new() { SubKeyName = "installed-unc", NormalizedExeKey = "unc.exe", Status = TrayIconStatus.Installed, IsProtectedFromAutoClean = true },
            new() { SubKeyName = "running-entry", NormalizedExeKey = "run.exe", Status = TrayIconStatus.Running, IsProtectedFromAutoClean = false }
        };

        var settings = new AppSettings { AutoCleanStaleEnabled = true };
        RuleEvaluationResult result = new TrayRuleEngine().Evaluate(entries, settings);

        string toDelete = Assert.Single(result.StaleSubKeysToDelete);
        Assert.Equal("stale-safe", toDelete);
    }

    [Fact]
    public void Evaluate_WhenPinHidePersistenceDisabled_DoesNotEnforcePinnedRules()
    {
        var entries = new List<TrayIconEntry>
        {
            new() { SubKeyName = "known", NormalizedExeKey = "discord.exe", IsPromoted = false, Status = TrayIconStatus.Running }
        };

        var settings = new AppSettings
        {
            PinHidePersistenceEnabled = false,
            KnownSubKeys = new HashSet<string> { "known" },
            VisibilityRules = new Dictionary<string, VisibilityRule>
            {
                ["discord.exe"] = new VisibilityRule { NormalizedExeKey = "discord.exe", IsPromoted = true }
            }
        };

        RuleEvaluationResult result = new TrayRuleEngine().Evaluate(entries, settings);

        Assert.Empty(result.VisibilityChanges);
    }
}
