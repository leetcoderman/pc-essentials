using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using PCEssentials.Core;
using PCEssentials.Services;
using PCEssentials.Services.Memory;

namespace PCEssentials.UI.Island;

/// Memory cleaner: physical memory, page file and system cache usage, a button that frees memory, what the
/// last clean freed, and a tick for each area a clean covers.
public sealed class MemoryPage : IslandPage
{
    private sealed class Card
    {
        private readonly TextBlock _value = Ui.Text("--", 22, FontWeights.Medium, 0.95);
        private readonly TextBlock _detail = Ui.Text("", 11, FontWeights.Medium, 0.55);
        private readonly Border _meter = new() { Height = 5, Margin = new Thickness(0, 8, 0, 0) };
        public readonly Border Root;

        public Card(string label, string glyph, Color tint)
        {
            _value.FontFamily = Ui.Display;
            Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
            _value.Margin = new Thickness(0, 4, 0, 0);
            var stack = new StackPanel();
            stack.Children.Add(Ui.Columns((Ui.Icon(glyph, 11, tint), Ui.Px(18)), (Ui.Text(label, 10.5, FontWeights.SemiBold, 0.55), Ui.Star)));
            stack.Children.Add(_value);
            stack.Children.Add(_detail);
            stack.Children.Add(_meter);
            Root = Ui.Card(stack, 12, 18);
            Root.Margin = new Thickness(0, 0, 10, 10);
        }

        public void Set(string value, string detail, double fraction, Color tint, Color? valueTint = null)
        {
            _value.Text = value;
            _value.Foreground = Ui.B(valueTint ?? Colors.White, 0.95);
            _detail.Text = detail;
            _meter.Child = Ui.Meter(fraction, tint, double.NaN, 5);
        }
    }

    private const double Gb = 1024.0 * 1024 * 1024;

    private readonly Card _physical = new("PHYSICAL MEMORY", Ui.GMemory, Ui.Purple);
    private readonly Card _pageFile = new("PAGE FILE", Ui.GDisk, Ui.Tan);
    private readonly Card _cache = new("SYSTEM CACHE", Ui.GSystem, Ui.Blue);
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _result = Ui.Text("", 11.5, FontWeights.Medium, 0.6);
    private readonly UniformGrid _regions = new() { Columns = 2, Margin = new Thickness(0, 0, -6, 0) };
    private readonly TextBlock _hint = Ui.Text("", 10.5, null, 0.45);
    private bool _confirming;
    /// A freezing area clicked once; the second click switches it on.
    private MemoryRegion _armed;
    private int _tick;

    public MemoryPage(IslandContext ctx) : base(ctx)
    {
        var cards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        foreach (var c in new[] { _physical, _pageFile, _cache }) cards.Children.Add(c.Root);
        _result.Margin = new Thickness(12, 0, 0, 0);
        _result.TextWrapping = TextWrapping.Wrap;
        var caption = Ui.Text("CLEAN AREAS", 10, FontWeights.SemiBold, 0.45);
        caption.Margin = new Thickness(2, 14, 0, 8);
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.Margin = new Thickness(2, 6, 0, 0);

        var stack = new StackPanel();
        stack.Children.Add(cards);
        stack.Children.Add(Ui.Columns((_actions, Ui.Auto), (_result, Ui.Star)));
        stack.Children.Add(caption);
        stack.Children.Add(_regions);
        stack.Children.Add(_hint);
        Children.Add(stack);

        ctx.MemoryCleaner.Changed += Render;
        ctx.Settings.Changed += () => Dispatcher.BeginInvoke(Render);
        Render();
    }

    public override string Id => "memory";
    public override string Title => "Memory";
    public override string Glyph => Ui.GMemory;
    public override Color Tint => Ui.MemoryColor(Ctx.Settings.MemoryCleaner, Ctx.Monitor.Current.RamLoad, Ui.Purple);

    public override void OnShown() => Render();

    public override void OnHidden()
    {
        _confirming = false;
        _armed = MemoryRegion.None;
    }

    public override void Tick()
    {
        if (++_tick % 6 == 0) RenderUsage();
    }

    private void Render()
    {
        RenderUsage();
        RenderActions();
        RenderRegions();
    }

    private void RenderUsage()
    {
        var s = Ctx.Monitor.Current;
        var m = Ctx.Settings.MemoryCleaner;
        var level = Ui.MemoryColor(m, s.RamLoad, Ui.Purple);
        _physical.Set($"{s.RamUsedGb:0.0} GB", $"{Format.Percent(s.RamLoad)} of {s.RamTotalGb:0} GB", s.RamLoad / 100, level,
            level == Ui.Purple ? null : level);

        var u = s.MemoryUsage;
        if (u.PageFileTotal > 0)
            _pageFile.Set($"{u.PageFileUsed / Gb:0.0} GB", $"{100.0 * u.PageFileUsed / u.PageFileTotal:0}% of {u.PageFileTotal / Gb:0.#} GB",
                (double)u.PageFileUsed / u.PageFileTotal, Ui.Tan);
        else _pageFile.Set("--", "no page file", 0, Ui.Tan);
        _cache.Set($"{u.CacheUsed / Gb:0.0} GB", u.CachePeak > 0 ? $"{100.0 * u.CacheUsed / u.CachePeak:0}% of {u.CachePeak / Gb:0.#} GB peak" : "",
            u.CachePeak > 0 ? (double)u.CacheUsed / u.CachePeak : 0, Ui.Blue);

        _result.Text = ResultText();
    }

    private string ResultText()
    {
        var cleaner = Ctx.MemoryCleaner;
        if (!MemoryCleaner.CanClean) return "Cleaning memory needs administrator rights.";
        if (cleaner.IsCleaning) return "This can take a moment.";
        if (_confirming) return "Are you sure you want to clean the memory?";
        if (cleaner.Last is not { } last) return "Nothing cleaned yet.";
        var text = $"Freed {Format.Bytes(last.FreedBytes)} · {Ui.Ago(last.At)}";
        if (last.Failures.Count > 0)
            text += $" · Windows refused {string.Join(", ", last.Failures.Select(f => MemoryRegions.Name(f.Region)))}";
        return text;
    }

    private void RenderActions()
    {
        var cleaner = Ctx.MemoryCleaner;
        _actions.Children.Clear();
        void Add(FrameworkElement e)
        {
            e.Margin = new Thickness(0, 0, 6, 0);
            _actions.Children.Add(e);
        }
        if (!MemoryCleaner.CanClean)
            Add(Ui.PillButton("Restart as administrator", () => { if (Startup.RestartAsAdmin()) Ctx.Quit(); }, true, Ui.Orange));
        else if (cleaner.IsCleaning)
        {
            var busy = Ui.PillButton("Cleaning…", () => { }, true);
            busy.Opacity = 0.6;
            Add(busy);
        }
        else if (_confirming)
        {
            Add(Ui.PillButton("Clean", () => { _confirming = false; cleaner.Clean(CleanSource.Manual); Render(); }, true, Ui.Purple));
            Add(Ui.PillButton("Cancel", () => { _confirming = false; Render(); }));
        }
        else
        {
            Add(Ui.PillButton("Clean memory", () =>
            {
                if (Ctx.Settings.MemoryCleaner.ConfirmBeforeCleaning) _confirming = true;
                else cleaner.Clean(CleanSource.Manual);
                Render();
            }, true, Ui.Purple));
            // Cleans a single area straight away, whether it is ticked or not.
            Pressable? one = null;
            one = Ui.IconButton(Ui.GChevronDown, "Clean one area only", () => Menus.Show(one!,
                MemoryRegions.All.Select(r => (r.Name, false, (Action)(() => cleaner.Clean(CleanSource.Manual, r.Region))))), Ui.Gray, 28, 10);
            Add(one);
        }
        _result.Text = ResultText();
    }

    private void RenderRegions()
    {
        var m = Ctx.Settings.MemoryCleaner;
        var selected = MemoryRegions.FromIds(m.Regions);
        _regions.Children.Clear();
        foreach (var (region, _, name) in MemoryRegions.All)
        {
            var on = selected.HasFlag(region);
            var freezes = MemoryRegions.Freezes.HasFlag(region);
            var check = Ui.Icon(Ui.GCheck, 11);
            check.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            var row = new Pressable
            {
                Height = 32, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 6),
                Background = Ui.White(_armed == region ? 0.12 : 0.06),
                Child = Ui.Columns((Ui.Text(freezes ? name + " *" : name, 12, FontWeights.Medium, on ? 0.9 : 0.5), Ui.Star), (check, Ui.Auto)),
            };
            row.Click += () => Toggle(region);
            _regions.Children.Add(row);
        }

        if (_armed != MemoryRegion.None)
        {
            _hint.Text = $"Emptying the {MemoryRegions.Name(_armed).ToLowerInvariant()} can freeze the PC for almost a minute. Click it again to switch it on.";
            _hint.Foreground = Ui.B(Ui.Orange);
            return;
        }
        var auto = MemoryCleanPolicy.AutoSummary(m.AutoCleanAbove, m.AutoCleanAbovePercent, m.AutoCleanEvery, m.AutoCleanEveryMinutes) ?? "Auto-clean is off";
        var shortcut = m.HotkeyEnabled && m.Hotkey.Length > 0 ? $" · {m.Hotkey} cleans" : "";
        _hint.Text = $"* can freeze the PC for up to a minute. {auto}{shortcut}. Limits, the shortcut and colours are in Settings → Memory.";
        _hint.Foreground = Ui.White(0.45);
    }

    private void Toggle(MemoryRegion region)
    {
        var m = Ctx.Settings.MemoryCleaner;
        var selected = MemoryRegions.FromIds(m.Regions);
        var switchingOn = !selected.HasFlag(region);
        if (switchingOn && MemoryRegions.Freezes.HasFlag(region) && m.WarnBeforeFreezingRegions && _armed != region)
        {
            _armed = region;
            RenderRegions();
            return;
        }
        _armed = MemoryRegion.None;
        m.Regions = MemoryRegions.ToIds(selected ^ region);
        Ctx.Settings.NotifyChanged();
        RenderRegions();
    }
}
