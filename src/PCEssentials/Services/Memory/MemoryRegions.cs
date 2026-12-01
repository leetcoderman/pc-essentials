namespace PCEssentials.Services.Memory;

/// The memory areas the cleaner can clean, the same eight Mem Reduct 3.5.2 offers.
[Flags]
public enum MemoryRegion
{
    None = 0,
    WorkingSet = 0x01,
    SystemFileCache = 0x02,
    StandbyListLowPriority = 0x04,
    StandbyList = 0x08,
    ModifiedPageList = 0x10,
    CombineMemoryLists = 0x20,
    RegistryCache = 0x40,
    ModifiedFileCache = 0x80,
}

/// Names, settings ids and groupings of the memory areas. No Win32 here, so the tests compile it directly.
public static class MemoryRegions
{
    /// Every area in the order it is listed and cleaned, with the id saved in settings and the name shown.
    public static readonly (MemoryRegion Region, string Id, string Name)[] All =
    [
        (MemoryRegion.WorkingSet, "workingSet", "Working set"),
        (MemoryRegion.SystemFileCache, "systemFileCache", "System file cache"),
        (MemoryRegion.ModifiedPageList, "modifiedPageList", "Modified page list"),
        (MemoryRegion.StandbyList, "standbyList", "Standby list"),
        (MemoryRegion.StandbyListLowPriority, "standbyListLowPriority", "Standby list (without priority)"),
        (MemoryRegion.ModifiedFileCache, "modifiedFileCache", "Modified file cache"),
        (MemoryRegion.RegistryCache, "registryCache", "Registry cache"),
        (MemoryRegion.CombineMemoryLists, "combineMemoryLists", "Combine memory lists"),
    ];

    public const MemoryRegion Everything = MemoryRegion.WorkingSet | MemoryRegion.SystemFileCache | MemoryRegion.StandbyListLowPriority
        | MemoryRegion.StandbyList | MemoryRegion.ModifiedPageList | MemoryRegion.CombineMemoryLists | MemoryRegion.RegistryCache
        | MemoryRegion.ModifiedFileCache;

    /// What is ticked until the user chooses otherwise.
    public const MemoryRegion Default = MemoryRegion.WorkingSet | MemoryRegion.SystemFileCache | MemoryRegion.StandbyListLowPriority
        | MemoryRegion.RegistryCache | MemoryRegion.CombineMemoryLists | MemoryRegion.ModifiedFileCache;

    /// Emptying these two can freeze the PC for up to a minute, so they are off by default, ask before being
    /// switched on, and are left out of automatic cleaning unless that is allowed.
    public const MemoryRegion Freezes = MemoryRegion.StandbyList | MemoryRegion.ModifiedPageList;

    public static string Name(MemoryRegion region) => All.FirstOrDefault(r => r.Region == region).Name ?? region.ToString();

    /// The ids saved in settings as flags. Ids this version doesn't know are ignored.
    public static MemoryRegion FromIds(IEnumerable<string>? ids)
    {
        var mask = MemoryRegion.None;
        if (ids is null) return mask;
        foreach (var id in ids)
            mask |= All.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).Region;
        return mask;
    }

    public static List<string> ToIds(MemoryRegion mask) =>
        All.Where(r => mask.HasFlag(r.Region)).Select(r => r.Id).ToList();

    /// The names of the areas in a mask, in list order.
    public static IEnumerable<string> Names(MemoryRegion mask) =>
        All.Where(r => mask.HasFlag(r.Region)).Select(r => r.Name);

    /// The areas this Windows version can clean: the registry cache needs Windows 8.1 and combining memory lists
    /// needs Windows 10. PC Essentials itself needs Windows 10, so in practice this is everything.
    public static MemoryRegion SupportedOn(Version os)
    {
        var mask = Everything;
        if (os < new Version(6, 3)) mask &= ~MemoryRegion.RegistryCache;
        if (os.Major < 10) mask &= ~MemoryRegion.CombineMemoryLists;
        return mask;
    }
}
