using System.Windows.Threading;
using PCEssentials.Core;

namespace PCEssentials.Services.Memory;

/// One finished clean: what it covered, how much physical memory it freed and which areas Windows refused.
public sealed record MemoryCleanResult(DateTime At, CleanSource Source, MemoryRegion Regions, ulong FreedBytes,
    IReadOnlyList<(MemoryRegion Region, int Status)> Failures);

/// Frees physical memory the way Mem Reduct does: empties working sets, the system file cache, the standby
/// and modified page lists and the registry cache, and combines identical pages. On request, on a shortcut,
/// when usage passes a limit or every so many minutes. Cleaning needs administrator rights; without them
/// nothing is cleaned and NeedsAdmin is raised instead.
public sealed class MemoryCleaner : IDisposable
{
    private readonly AppSettings _settings;
    private readonly HardwareMonitor _monitor;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly object _gate = new();
    private bool _privileges;
    /// Counted from when the app started, so "every N minutes" first fires N minutes in.
    private DateTime _lastClean = DateTime.UtcNow;

    public MemoryCleaner(AppSettings settings, HardwareMonitor monitor)
    {
        _settings = settings;
        _monitor = monitor;
        _monitor.Updated += OnSnapshot;
    }

    public static bool CanClean => HardwareMonitor.IsAdmin;

    public bool IsCleaning { get; private set; }
    public MemoryCleanResult? Last { get; private set; }

    /// All three are raised on the UI thread.
    public event Action? Changed;
    public event Action<MemoryCleanResult>? Cleaned;
    public event Action? NeedsAdmin;

    /// The areas ticked in settings that this Windows version can clean.
    public MemoryRegion Selected =>
        MemoryRegions.FromIds(_settings.MemoryCleaner.Regions) & MemoryRegions.SupportedOn(Environment.OSVersion.Version);

    /// The hardware monitor's once-a-second reading doubles as the cleaner's clock, so there is no second poller.
    private void OnSnapshot(HardwareSnapshot snap)
    {
        if (!CanClean || snap.RamTotalGb <= 0) return;
        var m = _settings.MemoryCleaner;
        DateTime last;
        lock (_gate) last = _lastClean;
        if (MemoryCleanPolicy.ShouldAutoClean(m.AutoCleanAbove, m.AutoCleanAbovePercent, m.AutoCleanEvery, m.AutoCleanEveryMinutes,
                snap.RamLoad, DateTime.UtcNow, last))
            Clean(CleanSource.Auto);
    }

    /// Starts a clean of the ticked areas, or of just the ones given. Returns at once: the work runs on a
    /// background thread because purging the standby or modified lists can take a long time. False when a
    /// clean is already running, nothing is ticked, or the app isn't elevated.
    public bool Clean(CleanSource source, MemoryRegion? only = null)
    {
        if (!CanClean)
        {
            if (source != CleanSource.Auto) _ui.BeginInvoke(() => NeedsAdmin?.Invoke());
            return false;
        }
        var regions = (only ?? MemoryCleanPolicy.RegionsFor(source, Selected, _settings.MemoryCleaner.AutoCleanFreezingRegions))
                      & MemoryRegions.SupportedOn(Environment.OSVersion.Version);
        lock (_gate)
        {
            if (IsCleaning) return false;
            if (regions == MemoryRegion.None)
            {
                // An automatic clean with nothing to do still counts, or it would be retried every second.
                if (source == CleanSource.Auto) _lastClean = DateTime.UtcNow;
                return false;
            }
            IsCleaning = true;
        }
        _ui.BeginInvoke(() => Changed?.Invoke());
        Task.Run(() => Run(source, regions));
        return true;
    }

    private void Run(CleanSource source, MemoryRegion regions)
    {
        MemoryCleanResult? result = null;
        try
        {
            if (!_privileges) _privileges = MemoryNative.EnablePrivileges();
            var before = MemoryNative.PhysicalUsedBytes();
            var failures = new List<(MemoryRegion, int)>();
            foreach (var (region, _, name) in MemoryRegions.All)
            {
                if (!regions.HasFlag(region)) continue;
                var status = MemoryNative.Clean(region);
                if (status >= 0) continue;
                failures.Add((region, status));
                Log.Info($"memory clean: {name} failed (0x{status:X8})");
            }
            var freed = MemoryCleanPolicy.Freed(before, MemoryNative.PhysicalUsedBytes());
            result = new MemoryCleanResult(DateTime.Now, source, regions, freed, failures);
            if (_settings.MemoryCleaner.LogResults)
                Log.Info($"memory clean ({source}): freed {Format.Bytes(freed)} from {string.Join(", ", MemoryRegions.Names(regions))}");
        }
        catch (Exception ex) { Log.Error("memory clean", ex); }
        finally
        {
            lock (_gate)
            {
                IsCleaning = false;
                _lastClean = DateTime.UtcNow;
            }
            _ui.BeginInvoke(() =>
            {
                if (result is not null)
                {
                    Last = result;
                    Cleaned?.Invoke(result);
                }
                Changed?.Invoke();
            });
        }
    }

    public void Dispose() => _monitor.Updated -= OnSnapshot;
}
