namespace PCEssentials.Services.Memory;

/// What started a clean. Only a manual clean asks for confirmation, and only an automatic one skips the
/// areas that can freeze the PC.
public enum CleanSource { Auto, Manual, Hotkey }

public enum MemoryLevel { Normal, Warning, Danger }

/// The cleaner's decisions, kept apart from Win32 and the UI so they can be tested.
public static class MemoryCleanPolicy
{
    /// The shortest pause between two cleans started by the usage limit. Without it, memory that stays above
    /// the limit after a clean would be cleaned again every second.
    public const int CooldownSeconds = 30;

    public static int ClampPercent(int value) => Math.Clamp(value, 0, 100);

    public static int ClampMinutes(int value) => Math.Clamp(value, 1, 1440);

    /// Whether an automatic clean is due: usage at or above the limit (and the cooldown over), or the
    /// interval since the last clean of any kind has passed.
    public static bool ShouldAutoClean(bool aboveEnabled, int abovePercent, bool everyEnabled, int everyMinutes,
        double usedPercent, DateTime now, DateTime lastClean)
    {
        var since = now - lastClean;
        if (aboveEnabled && (int)usedPercent >= ClampPercent(abovePercent) && since >= TimeSpan.FromSeconds(CooldownSeconds))
            return true;
        return everyEnabled && since >= TimeSpan.FromMinutes(ClampMinutes(everyMinutes));
    }

    /// The areas a clean covers: the ticked ones, less the freezing ones on an automatic clean unless allowed.
    public static MemoryRegion RegionsFor(CleanSource source, MemoryRegion selected, bool allowFreezingOnAuto)
    {
        if (source == CleanSource.Auto && !allowFreezingOnAuto) selected &= ~MemoryRegions.Freezes;
        return selected;
    }

    /// Danger wins when both levels are reached.
    public static MemoryLevel Level(double usedPercent, int warningLevel, int dangerLevel)
    {
        var percent = (int)usedPercent;
        if (percent >= ClampPercent(dangerLevel)) return MemoryLevel.Danger;
        return percent >= ClampPercent(warningLevel) ? MemoryLevel.Warning : MemoryLevel.Normal;
    }

    /// Bytes freed by a clean: zero when usage went up meanwhile.
    public static ulong Freed(ulong usedBefore, ulong usedAfter) => usedAfter < usedBefore ? usedBefore - usedAfter : 0;

    /// "Auto-clean above 90% and every 30 min", or null when both are off.
    public static string? AutoSummary(bool aboveEnabled, int abovePercent, bool everyEnabled, int everyMinutes)
    {
        var parts = new List<string>();
        if (aboveEnabled) parts.Add($"above {ClampPercent(abovePercent)}%");
        if (everyEnabled) parts.Add($"every {ClampMinutes(everyMinutes)} min");
        return parts.Count == 0 ? null : "Auto-clean " + string.Join(" and ", parts);
    }
}
