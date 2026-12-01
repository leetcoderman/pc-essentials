using System.Windows;
using System.Windows.Controls;
using PCEssentials.Core;
using PCEssentials.Services;
using PCEssentials.Services.Memory;

namespace PCEssentials.UI;

public sealed partial class SettingsWindow
{
    // ---------------- Memory ----------------

    private UIElement MemoryTab()
    {
        var host = new ContentControl();
        void Build() => host.Content = MemoryPanel(Build);
        Build();
        return host;
    }

    private UIElement MemoryPanel(Action rebuild)
    {
        var p = Panel();
        var m = _s.MemoryCleaner;

        p.Children.Add(Heading("Memory cleaner"));
        p.Children.Add(Note("Frees physical memory the way Mem Reduct does, from the island's Memory page, the tray menu, Spotlight or a shortcut. " +
                            "Windows only lets an administrator do this."));
        if (!MemoryCleaner.CanClean)
        {
            p.Children.Add(new TextBlock
            {
                Text = "PC Essentials is running without administrator rights, so nothing can be cleaned and automatic cleaning stays off until it is restarted as administrator.",
                TextWrapping = TextWrapping.Wrap, Foreground = Ui.B(Ui.Orange), Margin = new Thickness(0, 0, 0, 6),
            });
            var restart = new Button { Content = "Restart as administrator", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 14, 6) };
            restart.Click += (_, _) =>
            {
                if (Startup.RestartAsAdmin()) ((App)System.Windows.Application.Current).Quit();
            };
            p.Children.Add(restart);
        }

        p.Children.Add(Heading("Memory regions to be cleaned"));
        foreach (var (region, id, name) in MemoryRegions.All)
        {
            var freezes = MemoryRegions.Freezes.HasFlag(region);
            CheckBox? box = null;
            box = Check(freezes ? name + " *" : name, m.Regions.Contains(id), on =>
            {
                if (on && freezes && m.WarnBeforeFreezingRegions && MessageBox.Show(this,
                        "Switching on \"Standby list\" and \"Modified page list\" may freeze your computer for almost a minute or so. Switch it on anyway?",
                        "Memory cleaner", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    box!.IsChecked = false;
                    return;
                }
                var mask = MemoryRegions.FromIds(m.Regions);
                m.Regions = MemoryRegions.ToIds(on ? mask | region : mask & ~region);
                Changed();
            });
            p.Children.Add(box);
        }
        p.Children.Add(Note("* Emptying these can freeze the PC for up to a minute, so they are off by default and automatic cleaning skips them."));

        p.Children.Add(Heading("Memory management"));
        p.Children.Add(CheckWithNumber("Clean when above: (%)", m.AutoCleanAbove, v => m.AutoCleanAbove = v,
            0, 100, m.AutoCleanAbovePercent, v => m.AutoCleanAbovePercent = v));
        p.Children.Add(CheckWithNumber("Clean every: (min.)", m.AutoCleanEvery, v => m.AutoCleanEvery = v,
            1, 1440, m.AutoCleanEveryMinutes, v => m.AutoCleanEveryMinutes = v));
        p.Children.Add(Check("Allow \"Standby list\" and \"Modified page list\" cleanup when cleaning automatically",
            m.AutoCleanFreezingRegions, v => { m.AutoCleanFreezingRegions = v; Changed(); }));
        p.Children.Add(Note($"Automatic cleaning looks at physical memory once a second. After any clean it waits at least {MemoryCleanPolicy.CooldownSeconds} seconds " +
                            "before the usage limit can start another, so memory that stays full isn't cleaned over and over."));

        p.Children.Add(Heading("Shortcut (global)"));
        p.Children.Add(Check("Clean memory with a shortcut", m.HotkeyEnabled, v => { m.HotkeyEnabled = v; Changed(); _rebindShortcuts(); }));
        p.Children.Add(Labeled("Clean memory", ShortcutBox(() => m.Hotkey, v => m.Hotkey = v), 200));

        p.Children.Add(Heading("Confirmation"));
        p.Children.Add(Check("Confirm memory cleaning start (island button and tray menu)", m.ConfirmBeforeCleaning, v => { m.ConfirmBeforeCleaning = v; Changed(); }));
        p.Children.Add(Check("Warn before switching on \"Standby list\" or \"Modified page list\"", m.WarnBeforeFreezingRegions, v => { m.WarnBeforeFreezingRegions = v; Changed(); }));

        p.Children.Add(Heading("Colour indication"));
        p.Children.Add(Note("The island's Memory page and its icon take these colours once physical memory in use reaches each level."));
        p.Children.Add(Labeled("\"Warning level\" starts at: (%)", NumberBox(0, 100, m.WarningLevel, v => m.WarningLevel = v), 260));
        p.Children.Add(Labeled("\"Danger level\" starts at: (%)", NumberBox(0, 100, m.DangerLevel, v => m.DangerLevel = v), 260));
        p.Children.Add(Labeled("\"Warning level\" colour", ColorBox(() => m.WarningColor, v => m.WarningColor = v, Ui.Orange), 260));
        p.Children.Add(Labeled("\"Danger level\" colour", ColorBox(() => m.DangerColor, v => m.DangerColor = v, Ui.Red), 260));
        p.Children.Add(Check("Colour the taskbar's RAM percentage at these levels too (off: red from 90%, as before)",
            m.ColorTaskbarReadout, v => { m.ColorTaskbarReadout = v; Changed(); }));

        p.Children.Add(Heading("Notifications"));
        p.Children.Add(Check("Show memory cleaning results", m.ShowResults, v => { m.ShowResults = v; Changed(); }));
        p.Children.Add(Check("Enable notifications sound", m.NotificationSound, v => { m.NotificationSound = v; Changed(); }));
        p.Children.Add(Check("Log cleaning results (to pc-essentials.log in the data folder)", m.LogResults, v => { m.LogResults = v; Changed(); }));
        p.Children.Add(Note("Results show in the closed island; when the island is off or can't show them, as a tray notification, whose sound Windows decides."));

        var reset = new Button { Content = "Reset memory cleaner settings", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 12, 0, 0) };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Are you really sure you want to reset all memory cleaner settings?", "Memory cleaner",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _s.MemoryCleaner = new MemoryCleanerSettings();
            Changed();
            _rebindShortcuts();
            rebuild();
        };
        p.Children.Add(reset);
        return p;
    }

    /// A whole number typed into a box, kept inside its range when the box loses focus.
    private TextBox NumberBox(int min, int max, int value, Action<int> set)
    {
        var box = new TextBox { Text = value.ToString(), Width = 70, HorizontalAlignment = HorizontalAlignment.Left };
        box.LostFocus += (_, _) =>
        {
            var parsed = int.TryParse(box.Text.Trim(), out var v) ? Math.Clamp(v, min, max) : value;
            box.Text = parsed.ToString();
            if (parsed == value) return;
            value = parsed;
            set(parsed);
            Changed();
        };
        return box;
    }

    private FrameworkElement CheckWithNumber(string text, bool on, Action<bool> setOn, int min, int max, int value, Action<int> set)
    {
        var number = NumberBox(min, max, value, set);
        number.IsEnabled = on;
        var check = Check(text, on, v => { setOn(v); number.IsEnabled = v; Changed(); });
        var row = Ui.Columns((check, Ui.Px(260)), (number, Ui.Star));
        return row;
    }

    /// A colour as "#RRGGBB" with a swatch and Windows' colour picker.
    private FrameworkElement ColorBox(Func<string> get, Action<string> set, System.Windows.Media.Color fallback)
    {
        var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 8, 0), Background = Ui.B(Ui.ColorOr(get(), fallback)) };
        var box = new TextBox { Text = get(), Width = 90, FontFamily = Ui.Mono, VerticalContentAlignment = VerticalAlignment.Center };
        void Apply(System.Windows.Media.Color c)
        {
            var hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            box.Text = hex;
            swatch.Background = Ui.B(c);
            if (hex == get()) return;
            set(hex);
            Changed();
        }
        box.LostFocus += (_, _) => Apply(Ui.ColorOr(box.Text, Ui.ColorOr(get(), fallback)));
        var pick = new Button { Content = "Pick…", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        pick.Click += (_, _) =>
        {
            var current = Ui.ColorOr(get(), fallback);
            using var dialog = new System.Windows.Forms.ColorDialog { Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B), FullOpen = true };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                Apply(System.Windows.Media.Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B));
        };
        return Ui.Columns((swatch, Ui.Auto), (box, Ui.Auto), (pick, Ui.Auto), (Ui.Spacer(), Ui.Star));
    }
}
