using System.Text.Json;
using PCEssentials.Core;
using PCEssentials.Services.Memory;
using Xunit;

namespace PCEssentials.Tests;

public class MemoryCleanerTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static bool Auto(bool above = false, int percent = 90, bool every = false, int minutes = 30, double used = 50, double secondsSinceClean = 3600) =>
        MemoryCleanPolicy.ShouldAutoClean(above, percent, every, minutes, used, Now, Now.AddSeconds(-secondsSinceClean));

    // ---------------- regions ----------------

    [Fact]
    public void DefaultsMatchMemReduct()
    {
        // Mem Reduct's REDUCT_MASK_DEFAULT, by its bit values.
        Assert.Equal(0x01 | 0x02 | 0x04 | 0x40 | 0x20 | 0x80, (int)MemoryRegions.Default);
        Assert.Equal(0x08 | 0x10, (int)MemoryRegions.Freezes);
        Assert.Equal(0xFF, (int)MemoryRegions.Everything);
        Assert.Equal(MemoryRegion.None, MemoryRegions.Default & MemoryRegions.Freezes);

        var s = new MemoryCleanerSettings();
        Assert.Equal(MemoryRegions.Default, MemoryRegions.FromIds(s.Regions));
        Assert.False(s.AutoCleanAbove);
        Assert.Equal(90, s.AutoCleanAbovePercent);
        Assert.False(s.AutoCleanEvery);
        Assert.Equal(30, s.AutoCleanEveryMinutes);
        Assert.False(s.AutoCleanFreezingRegions);
        Assert.False(s.HotkeyEnabled);
        Assert.Equal("Ctrl+F1", s.Hotkey);
        Assert.True(s.ConfirmBeforeCleaning);
        Assert.True(s.WarnBeforeFreezingRegions);
        Assert.Equal(70, s.WarningLevel);
        Assert.Equal(90, s.DangerLevel);
        Assert.Equal("#FF8040", s.WarningColor);
        Assert.Equal("#EC1C24", s.DangerColor);
        Assert.True(s.ShowResults);
        Assert.True(s.NotificationSound);
        Assert.False(s.LogResults);
    }

    [Fact]
    public void EveryRegionHasItsOwnIdAndName()
    {
        Assert.Equal(8, MemoryRegions.All.Length);
        Assert.Equal(8, MemoryRegions.All.Select(r => r.Id).Distinct().Count());
        Assert.Equal(8, MemoryRegions.All.Select(r => r.Name).Distinct().Count());
        Assert.Equal(MemoryRegions.Everything, MemoryRegions.All.Aggregate(MemoryRegion.None, (mask, r) => mask | r.Region));
    }

    [Fact]
    public void IdsRoundTripAndUnknownOnesAreIgnored()
    {
        var mask = MemoryRegion.WorkingSet | MemoryRegion.StandbyList | MemoryRegion.RegistryCache;
        Assert.Equal(mask, MemoryRegions.FromIds(MemoryRegions.ToIds(mask)));
        Assert.Equal(MemoryRegion.WorkingSet, MemoryRegions.FromIds(["WORKINGSET", "somethingNewer", ""]));
        Assert.Equal(MemoryRegion.None, MemoryRegions.FromIds(null));
        Assert.Empty(MemoryRegions.ToIds(MemoryRegion.None));
        Assert.Equal(["Working set", "Standby list", "Registry cache"], MemoryRegions.Names(mask));
    }

    [Fact]
    public void OlderWindowsLosesTheNewerRegions()
    {
        Assert.Equal(MemoryRegions.Everything, MemoryRegions.SupportedOn(new Version(10, 0, 26200)));
        Assert.Equal(MemoryRegions.Everything & ~MemoryRegion.CombineMemoryLists, MemoryRegions.SupportedOn(new Version(6, 3)));
        Assert.Equal(MemoryRegions.Everything & ~(MemoryRegion.CombineMemoryLists | MemoryRegion.RegistryCache), MemoryRegions.SupportedOn(new Version(6, 1)));
    }

    // ---------------- automatic cleaning ----------------

    [Fact]
    public void NothingIsCleanedWhileBothTriggersAreOff()
    {
        Assert.False(Auto(used: 100, secondsSinceClean: 100_000));
    }

    [Fact]
    public void UsageAtOrAboveTheLimitCleans()
    {
        Assert.False(Auto(above: true, used: 89.9));
        Assert.True(Auto(above: true, used: 90));
        Assert.True(Auto(above: true, used: 97.2));
        Assert.True(Auto(above: true, percent: 55, used: 55.4));
    }

    [Fact]
    public void TheLimitWaitsOutTheCooldown()
    {
        Assert.False(Auto(above: true, used: 99, secondsSinceClean: 5));
        Assert.False(Auto(above: true, used: 99, secondsSinceClean: MemoryCleanPolicy.CooldownSeconds - 1));
        Assert.True(Auto(above: true, used: 99, secondsSinceClean: MemoryCleanPolicy.CooldownSeconds));
    }

    [Fact]
    public void TheIntervalCleansWhateverTheUsage()
    {
        Assert.False(Auto(every: true, minutes: 30, used: 10, secondsSinceClean: 29 * 60));
        Assert.True(Auto(every: true, minutes: 30, used: 10, secondsSinceClean: 30 * 60));
        // Below the limit, but the interval has passed.
        Assert.True(Auto(above: true, every: true, minutes: 5, used: 40, secondsSinceClean: 5 * 60));
    }

    [Fact]
    public void OutOfRangeValuesAreClamped()
    {
        Assert.Equal(100, MemoryCleanPolicy.ClampPercent(250));
        Assert.Equal(0, MemoryCleanPolicy.ClampPercent(-3));
        Assert.Equal(1, MemoryCleanPolicy.ClampMinutes(0));
        Assert.Equal(1440, MemoryCleanPolicy.ClampMinutes(100_000));
        // A limit above 100 acts as 100, an interval of 0 as one minute.
        Assert.False(Auto(above: true, percent: 250, used: 99));
        Assert.True(Auto(every: true, minutes: 0, secondsSinceClean: 60));
        Assert.False(Auto(every: true, minutes: 0, secondsSinceClean: 59));
    }

    [Fact]
    public void AutomaticCleansSkipTheFreezingRegionsUnlessAllowed()
    {
        var ticked = MemoryRegions.Everything;
        Assert.Equal(ticked & ~MemoryRegions.Freezes, MemoryCleanPolicy.RegionsFor(CleanSource.Auto, ticked, false));
        Assert.Equal(ticked, MemoryCleanPolicy.RegionsFor(CleanSource.Auto, ticked, true));
        Assert.Equal(ticked, MemoryCleanPolicy.RegionsFor(CleanSource.Manual, ticked, false));
        Assert.Equal(ticked, MemoryCleanPolicy.RegionsFor(CleanSource.Hotkey, ticked, false));
        Assert.Equal(MemoryRegion.None, MemoryCleanPolicy.RegionsFor(CleanSource.Auto, MemoryRegions.Freezes, false));
    }

    // ---------------- levels and results ----------------

    [Theory]
    [InlineData(0, MemoryLevel.Normal)]
    [InlineData(69.9, MemoryLevel.Normal)]
    [InlineData(70, MemoryLevel.Warning)]
    [InlineData(89.9, MemoryLevel.Warning)]
    [InlineData(90, MemoryLevel.Danger)]
    [InlineData(100, MemoryLevel.Danger)]
    public void LevelsFollowTheThresholds(double used, MemoryLevel expected)
    {
        Assert.Equal(expected, MemoryCleanPolicy.Level(used, 70, 90));
    }

    [Fact]
    public void DangerWinsWhenTheLevelsCross()
    {
        Assert.Equal(MemoryLevel.Danger, MemoryCleanPolicy.Level(60, 80, 50));
        Assert.Equal(MemoryLevel.Normal, MemoryCleanPolicy.Level(40, 80, 50));
    }

    [Fact]
    public void FreedNeverGoesNegative()
    {
        Assert.Equal(300UL, MemoryCleanPolicy.Freed(1000, 700));
        Assert.Equal(0UL, MemoryCleanPolicy.Freed(700, 1000));
        Assert.Equal(0UL, MemoryCleanPolicy.Freed(700, 700));
    }

    [Fact]
    public void AutoSummaryNamesWhatIsOn()
    {
        Assert.Null(MemoryCleanPolicy.AutoSummary(false, 90, false, 30));
        Assert.Equal("Auto-clean above 90%", MemoryCleanPolicy.AutoSummary(true, 90, false, 30));
        Assert.Equal("Auto-clean every 30 min", MemoryCleanPolicy.AutoSummary(false, 90, true, 30));
        Assert.Equal("Auto-clean above 85% and every 10 min", MemoryCleanPolicy.AutoSummary(true, 85, true, 10));
    }

    // ---------------- settings ----------------

    [Fact]
    public void SettingsRoundTripThroughJson()
    {
        var s = new MemoryCleanerSettings
        {
            Regions = ["workingSet", "standbyList"], AutoCleanAbove = true, AutoCleanAbovePercent = 85, AutoCleanEvery = true,
            AutoCleanEveryMinutes = 10, AutoCleanFreezingRegions = true, HotkeyEnabled = true, Hotkey = "Ctrl+Alt+M",
            ConfirmBeforeCleaning = false, WarnBeforeFreezingRegions = false, WarningLevel = 60, DangerLevel = 80,
            WarningColor = "#112233", DangerColor = "#445566", ColorTaskbarReadout = false, ShowResults = false,
            NotificationSound = false, LogResults = true,
        };
        var back = JsonSerializer.Deserialize<MemoryCleanerSettings>(JsonSerializer.Serialize(s))!;
        Assert.Equal(JsonSerializer.Serialize(s), JsonSerializer.Serialize(back));
        Assert.Equal(MemoryRegion.WorkingSet | MemoryRegion.StandbyList, MemoryRegions.FromIds(back.Regions));
        Assert.Equal("Ctrl+Alt+M", back.Hotkey);
        Assert.Equal(85, back.AutoCleanAbovePercent);
    }

    [Fact]
    public void SettingsSavedBeforeTheCleanerGetItsDefaults()
    {
        var loaded = JsonSerializer.Deserialize<MemoryCleanerSettings>("{}")!;
        Assert.Equal(JsonSerializer.Serialize(new MemoryCleanerSettings()), JsonSerializer.Serialize(loaded));
        // One saved value is kept, the rest stay at their defaults.
        var partial = JsonSerializer.Deserialize<MemoryCleanerSettings>("{\"AutoCleanAbove\":true,\"Regions\":[\"registryCache\"]}")!;
        Assert.True(partial.AutoCleanAbove);
        Assert.Equal(90, partial.AutoCleanAbovePercent);
        Assert.Equal(MemoryRegion.RegistryCache, MemoryRegions.FromIds(partial.Regions));
    }

    [Fact]
    public void TheMemorySectionIsAddedOnceBeforeTheSystemMonitor()
    {
        var island = new IslandSettings { Sections = ["agents", "system", "mixer"] };
        island.ApplyMemorySection();
        Assert.Equal(["agents", "memory", "system", "mixer"], island.Sections);
        Assert.True(island.MemorySectionApplied);

        // Taken off afterwards, it stays off.
        island.Sections.Remove("memory");
        island.ApplyMemorySection();
        Assert.DoesNotContain("memory", island.Sections);

        var noSystem = new IslandSettings { Sections = ["agents"] };
        noSystem.ApplyMemorySection();
        Assert.Equal(["agents", "memory"], noSystem.Sections);

        var fresh = new IslandSettings();
        fresh.ApplyMemorySection();
        Assert.Single(fresh.Sections, id => id == "memory");
        Assert.Equal(fresh.Sections.IndexOf("system") - 1, fresh.Sections.IndexOf("memory"));
    }
}
