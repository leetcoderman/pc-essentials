using System.Runtime.InteropServices;

namespace PCEssentials.Services;

/// A monitor plugged into the PC, whether or not Windows is using it.
public sealed record ConnectedDisplay(long Adapter, uint Target, string Name, bool Active, string GdiName);

/// Turns connected monitors on and off the way Settings > Display's "Disconnect this display" and
/// "Extend desktop to this display" do. Windows keeps each arrangement it has seen, so a monitor that comes
/// back gets its old place, resolution and refresh rate.
public static class DisplaySwitch
{
    public static List<ConnectedDisplay> List()
    {
        var result = new List<ConnectedDisplay>();
        foreach (var group in AllPaths().Where(p => p.Target.Available != 0).GroupBy(p => (p.Target.Adapter, p.Target.Id)))
        {
            var active = group.Where(p => (p.Flags & PathActive) != 0).ToList();
            var name = new TargetName { Type = 2, Size = Marshal.SizeOf<TargetName>(), Adapter = group.Key.Adapter, Id = group.Key.Id };
            var friendly = DisplayConfigGetDeviceInfo(ref name) == 0 ? name.Friendly : "";
            var gdi = "";
            if (active.Count > 0)
            {
                var source = new SourceName { Type = 1, Size = Marshal.SizeOf<SourceName>(), Adapter = active[0].Source.Adapter, Id = active[0].Source.Id };
                if (DisplayConfigGetDeviceInfo(ref source) == 0) gdi = source.GdiName;
            }
            result.Add(new ConnectedDisplay(group.Key.Adapter, group.Key.Id, friendly, active.Count > 0, gdi));
        }
        // A steady order, so a monitor keeps its number while others go on and off.
        result = [.. result.OrderBy(d => d.Adapter).ThenBy(d => d.Target)];
        // Two of the same model would otherwise read the same.
        return result.Select((d, i) => d with { Name = d.Name.Length == 0 || result.Count(o => o.Name == d.Name) > 1 ? $"{(d.Name.Length == 0 ? "Display" : d.Name)} ({i + 1})" : d.Name }).ToList();
    }

    /// Turns one monitor on or off. False when Windows refuses, or when it is the only one left on.
    /// With dryRun, Windows only says whether it would accept the change.
    public static bool SetActive(ConnectedDisplay display, bool on, bool dryRun = false)
    {
        var all = AllPaths();
        bool IsIt(PathInfo p) => p.Target.Adapter == display.Adapter && p.Target.Id == display.Target;
        var wanted = all.Where(p => (p.Flags & PathActive) != 0 && !IsIt(p)).ToList();
        if (on)
        {
            // A monitor needs a source of its own; sharing one would mirror another screen.
            var free = all.Where(p => IsIt(p) && !wanted.Any(w => w.Source.Adapter == p.Source.Adapter && w.Source.Id == p.Source.Id)).ToList();
            if (free.Count == 0) return false;
            wanted.Add(free[0]);
        }
        if (wanted.Count == 0) return false;

        var paths = wanted.ToArray();
        for (var i = 0; i < paths.Length; i++)
        {
            paths[i].Flags |= PathActive;
            paths[i].Source.ModeIndex = paths[i].Target.ModeIndex = InvalidMode;
        }
        var how = dryRun ? Validate : Apply;
        // First ask for the arrangement Windows remembers for this set of monitors; failing that, let it choose.
        var status = SetDisplayConfig((uint)paths.Length, paths, 0, IntPtr.Zero, how | TopologySupplied | AllowPathOrderChanges);
        if (status != 0)
            status = SetDisplayConfig((uint)paths.Length, paths, 0, IntPtr.Zero, how | UseSuppliedConfig | AllowChanges | (dryRun ? 0 : SaveToDatabase));
        return status == 0;
    }

    private static PathInfo[] AllPaths()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(AllPathsFlag, out var pathCount, out var modeCount) != 0) break;
            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            var status = QueryDisplayConfig(AllPathsFlag, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (status == 0) return paths[..(int)pathCount];
            if (status != 122) break; // anything but "buffer too small": the set of displays changed between the two calls
        }
        return [];
    }

    private const uint AllPathsFlag = 1, PathActive = 1, InvalidMode = 0xFFFFFFFF;
    private const uint TopologySupplied = 0x10, UseSuppliedConfig = 0x20, Validate = 0x40, Apply = 0x80,
        SaveToDatabase = 0x200, AllowChanges = 0x400, AllowPathOrderChanges = 0x2000;

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct SourceInfo { public long Adapter; public uint Id, ModeIndex, Status; }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TargetInfo
    {
        public long Adapter;
        public uint Id, ModeIndex, Technology, Rotation, Scaling, RefreshNumerator, RefreshDenominator, ScanLines;
        public int Available;
        public uint Status;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PathInfo { public SourceInfo Source; public TargetInfo Target; public uint Flags; }

    [StructLayout(LayoutKind.Sequential, Size = 64)] private struct ModeInfo { public uint Type, Id; public long Adapter; }

    [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)]
    private struct TargetName
    {
        public int Type, Size;
        public long Adapter;
        public uint Id, Flags, Technology;
        public ushort Manufacturer, Product;
        public uint Connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Friendly;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Path;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public int Type, Size;
        public long Adapter;
        public uint Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName;
    }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [In, Out] PathInfo[] paths, ref uint modeCount, [In, Out] ModeInfo[] modes, IntPtr topology);
    [DllImport("user32.dll")] private static extern int SetDisplayConfig(uint pathCount, [In] PathInfo[] paths, uint modeCount, IntPtr modes, uint flags);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref TargetName request);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref SourceName request);
}
