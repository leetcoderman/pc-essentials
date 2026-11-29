using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCEssentials.UI.Island;

/// Display colour: one big switch between the NVIDIA colour look from settings and the driver's defaults.
public sealed class ColorPage : IslandPage
{
    private readonly Pressable _tile = new() { Width = 150, Height = 150, CornerRadius = new CornerRadius(16) };
    private readonly TextBlock _glyph = Ui.Icon(Ui.GColor, 30);
    private readonly TextBlock _state = Ui.Text("", 13, FontWeights.SemiBold);
    private readonly TextBlock _detail = Ui.Text("", 10.5, null, 0.5);
    private readonly StackPanel _values = new();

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
        var note = Ui.Text("Right-click the colour icon in the bar to switch it without opening this page. The NVIDIA Control Panel's own sliders do not move.", 11, null, 0.45);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(2, 12, 0, 0);
        right.Children.Add(note);

        Children.Add(Ui.Columns((_tile, Ui.Px(150)), (right, Ui.Star)));
        ctx.DisplayColor.Changed += Render;
        Render();
    }

    public override string Id => "color";
    public override string Title => "Display Colour";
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
    }

    private void Row(string name, string value)
    {
        var row = Ui.Columns((Ui.Text(name, 12.5, FontWeights.Medium, 0.75), Ui.Star), (Ui.Text(value, 12.5, FontWeights.SemiBold), Ui.Auto));
        row.Margin = new Thickness(2, 0, 2, 7);
        _values.Children.Add(row);
    }
}
