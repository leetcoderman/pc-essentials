using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCEssentials.UI.Island;

/// Display: one big switch between the NVIDIA colour look from settings and the driver's defaults, and a tick
/// per connected monitor to turn it on or off.
public sealed class ColorPage : IslandPage
{
    private readonly Pressable _tile = new() { Width = 150, Height = 150, CornerRadius = new CornerRadius(16) };
    private readonly TextBlock _glyph = Ui.Icon(Ui.GColor, 30);
    private readonly TextBlock _state = Ui.Text("", 13, FontWeights.SemiBold);
    private readonly TextBlock _detail = Ui.Text("", 10.5, null, 0.5);
    private readonly StackPanel _values = new();
    private readonly StackPanel _displays = new();

    public ColorPage(IslandContext ctx) : base(ctx)
    {
        var tileStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _glyph.Margin = new Thickness(0, 0, 0, 10);
        _state.HorizontalAlignment = HorizontalAlignment.Center;
        _detail.HorizontalAlignment = HorizontalAlignment.Center;
        tileStack.Children.Add(_glyph);
        tileStack.Children.Add(_state);
        tileStack.Children.Add(_detail);
        _tile.Child = tileStack;
        _tile.Click += ctx.DisplayColor.Toggle;
        _tile.VerticalAlignment = VerticalAlignment.Top;

        var right = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        right.Children.Add(_values);
        _displays.Margin = new Thickness(0, 10, 0, 0);
        right.Children.Add(_displays);
        var note = Ui.Text("The palette on a display picks the one the colour switch acts on. Right-click the display icon in the bar to switch the colour without opening this page. The NVIDIA Control Panel's own sliders do not move.", 11, null, 0.45);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(2, 8, 0, 0);
        right.Children.Add(note);
        // Windows reports a monitor going on or off from another thread, a moment after it is asked for.
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Render);

        var panelLabel = Ui.Text("NVIDIA Control Panel", 11.5, FontWeights.Medium, 0.8);
        panelLabel.HorizontalAlignment = HorizontalAlignment.Center;
        panelLabel.VerticalAlignment = VerticalAlignment.Center;
        var panel = new Pressable
        {
            Height = 36, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 8, 0, 0), Background = Ui.White(0.06),
            Child = panelLabel, ToolTip = "Open the NVIDIA Control Panel",
            Visibility = ctx.DisplayColor.Available ? Visibility.Visible : Visibility.Collapsed,
        };
        panel.Click += OpenNvidiaControlPanel;
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        left.Children.Add(_tile);
        left.Children.Add(panel);

        Children.Add(Ui.Columns((left, Ui.Px(150)), (right, Ui.Star)));
        ctx.DisplayColor.Changed += Render;
        Render();
    }

    public override string Id => "color";
    public override string Title => "Display";
    public override string Glyph => Ui.GColor;
    public override Color Tint => Ctx.DisplayColor.IsOn ? Ui.Rose : Ui.Mint;

    public override void OnShown() => Render();

    private void Render()
    {
        var d = Ctx.DisplayColor;
        var c = Ctx.Settings.DisplayColor;
        var on = d.IsOn;
        var tint = on ? Ui.Rose : Ui.Mint;
        _tile.SetRestBackground(Ui.B(tint, 0.16));
        _glyph.Foreground = Ui.B(tint);
        _state.Text = !d.Available ? "No NVIDIA GPU" : on ? "Enhanced" : "Default";
        _state.Foreground = Ui.B(tint);
        _detail.Text = !d.Available ? "" : on ? "Click for defaults" : "Click to enhance";

        _values.Children.Clear();
        var caption = Ui.Text((d.TargetLabel ?? "Display not connected").ToUpperInvariant(), 10, FontWeights.SemiBold, 0.45);
        caption.Margin = new Thickness(2, 0, 0, 8);
        _values.Children.Add(caption);
        Row("Brightness", on ? $"{c.Brightness}%" : "50%");
        Row("Contrast", on ? $"{c.Contrast}%" : "50%");
        Row("Gamma", (on ? c.Gamma : 1).ToString("0.00"));
        Row("Digital vibrance", on ? $"{c.Vibrance}%" : "50%");

        _displays.Children.Clear();
        var heading = Ui.Text("DISPLAYS IN USE", 10, FontWeights.SemiBold, 0.45);
        heading.Margin = new Thickness(2, 0, 0, 8);
        _displays.Children.Add(heading);
        var all = Services.DisplaySwitch.List();
        var target = d.TargetGdiName;
        foreach (var display in all)
        {
            var check = Ui.Icon(Ui.GCheck, 12);
            check.Visibility = display.Active ? Visibility.Visible : Visibility.Hidden;
            var name = Ui.Text(display.Name, 12.5, FontWeights.Medium, display.Active ? 0.9 : 0.45);
            // The palette marks the display the colour switch acts on; on another display it moves the switch there.
            var isTarget = display.Active && display.GdiName.Length > 0 && display.GdiName == target;
            var pick = new Pressable
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 8, 0),
                Background = isTarget ? Ui.B(tint, 0.2) : Brushes.Transparent,
                Child = Ui.Icon(Ui.GColor, 14, isTarget ? tint : Colors.White, isTarget ? 1 : 0.4),
                ToolTip = isTarget ? "The colour switch acts on this display" : "Click to move the colour switch to this display",
                Visibility = d.Available && display.Active && display.GdiName.Length > 0 ? Visibility.Visible : Visibility.Collapsed,
            };
            if (!isTarget) pick.Click += () => d.SetTarget(display.GdiName);
            var row = new Pressable
            {
                Height = 40, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 0, 6),
                Background = Ui.White(0.06),
                Child = Ui.Columns((Ui.Icon(Ui.GSystem, 14, Colors.White, display.Active ? 0.7 : 0.35), Ui.Auto), (Ui.Spacer(10), Ui.Auto), (name, Ui.Star), (pick, Ui.Auto), (check, Ui.Auto)),
            };
            // The last screen still on stays on.
            var only = display.Active && all.Count(d => d.Active) == 1;
            row.ToolTip = only ? "The only display in use" : display.Active ? "Click to turn this display off" : "Click to turn this display on";
            if (!only) row.Click += () => { Services.DisplaySwitch.SetActive(display, !display.Active); Render(); };
            _displays.Children.Add(row);
        }
    }

    /// The panel is a Store app on current drivers; older ones install it as a program instead.
    private static void OpenNvidiaControlPanel()
    {
        try
        {
            var classic = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "Control Panel Client", "nvcplui.exe");
            if (System.IO.File.Exists(classic))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(classic) { UseShellExecute = true });
            else
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", @"shell:AppsFolder\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel") { UseShellExecute = false });
        }
        catch (Exception ex) { Core.Log.Error("nvidia control panel", ex); }
    }

    private void Row(string name, string value)
    {
        var row = Ui.Columns((Ui.Text(name, 12.5, FontWeights.Medium, 0.75), Ui.Star), (Ui.Text(value, 12.5, FontWeights.SemiBold), Ui.Auto));
        row.Margin = new Thickness(2, 0, 2, 7);
        _values.Children.Add(row);
    }
}
