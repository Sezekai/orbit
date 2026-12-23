using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Orbit.App.UI;

/// <summary>A swatch that opens a picker: a square for how strong and bright, a strip for the hue, and the colour's code.</summary>
public static class ColourPicker
{
    public static Button Swatch(string hex, Action<string> set)
    {
        var fill = new Border { Width = 34, Height = 20, CornerRadius = new(3), Background = new SolidColorBrush(Themes.C(hex)), BorderThickness = new(1) }.Res(Border.BorderBrushProperty, "c.line2"); var code = Ui.Text(hex, "sec", small: true).M(9); code.FontFamily = Themes.Mono; code.Width = 62;
        var b = new Button { Content = Ui.Row(fill, code), Style = Ui.S("Flat"), Padding = new(6, 0, 4, 0) }; b.Click += (_, _) => Open(b, hex, h => { hex = h; fill.Background = new SolidColorBrush(Themes.C(h)); code.Text = h; set(h); }); return b;
    }
    private static void Open(FrameworkElement at, string hex, Action<string> set)
    {
        var (h, s, v) = Hsv(Themes.C(hex)); bool busy = false; const double W = 220, H = 150;
        var hue = new Border { Width = W, Height = H }; var sat = new Border { Width = W, Height = H, Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) }; var val = new Border { Width = W, Height = H, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) }; var dot = new Border { Width = 14, Height = 14, CornerRadius = new(7), BorderThickness = new(2), BorderBrush = Brushes.White, IsHitTestVisible = false };
        var sq = new Canvas { Width = W, Height = H, ClipToBounds = true, Cursor = Cursors.Cross }; foreach (var x in new[] { hue, sat, val, dot }) sq.Children.Add(x);
        var stops = new GradientStopCollection(); for (int i = 0; i <= 6; i++) stops.Add(new(Rgb(i * 60, 1, 1), i / 6.0)); var strip = new Canvas { Width = W, Height = 14, Background = new LinearGradientBrush(stops, 0), Margin = new(0, 10, 0, 10), Cursor = Cursors.SizeWE }; var mark = new Border { Width = 5, Height = 18, Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new(1), IsHitTestVisible = false }; Canvas.SetTop(mark, -2); strip.Children.Add(mark);
        var box = new TextBox { Width = 100, FontFamily = Themes.Mono }; var old = new Border { Width = 40, Height = 26, Background = new SolidColorBrush(Themes.C(hex)), ToolTip = "Before", Cursor = Cursors.Hand }; var now = new Border { Width = 40, Height = 26, ToolTip = "Now" };
        void Show(bool tell) { var c = Rgb(h, s, v); hue.Background = new SolidColorBrush(Rgb(h, 1, 1)); Canvas.SetLeft(dot, s * W - 7); Canvas.SetTop(dot, (1 - v) * H - 7); Canvas.SetLeft(mark, h / 360 * W - 2); now.Background = new SolidColorBrush(c); busy = true; if (!box.IsKeyboardFocused) box.Text = Themes.Hex(c); busy = false; if (tell) set(Themes.Hex(c)); }
        void Drag(FrameworkElement e, Action<Point> go) { e.MouseLeftButtonDown += (_, a) => { e.CaptureMouse(); go(a.GetPosition(e)); a.Handled = true; }; e.MouseMove += (_, a) => { if (e.IsMouseCaptured) go(a.GetPosition(e)); }; e.MouseLeftButtonUp += (_, _) => e.ReleaseMouseCapture(); }
        Drag(sq, p => { s = Math.Clamp(p.X / W, 0, 1); v = 1 - Math.Clamp(p.Y / H, 0, 1); Show(true); }); Drag(strip, p => { h = Math.Clamp(p.X / W, 0, 0.9999) * 360; Show(true); });
        box.TextChanged += (_, _) => { if (busy) return; string t = box.Text.Trim(); if (!t.StartsWith('#')) t = "#" + t; if (Themes.Valid(t)) { (h, s, v) = Hsv(Themes.C(t)); Show(true); } }; old.MouseLeftButtonUp += (_, _) => { (h, s, v) = Hsv(Themes.C(hex)); Show(true); };
        var row = Ui.Row(box, old.M(12), now); var card = Ui.Card(Ui.Col(sq, strip, row), 12); card.Margin = new(10); var pop = new Popup { Child = card, PlacementTarget = at, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true }; card.Res(System.Windows.Documents.TextElement.FontFamilyProperty, "f.ui"); Show(false); pop.IsOpen = true;
    }
    private static (double, double, double) Hsv(Color c) { double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn, h = d == 0 ? 0 : mx == r ? 60 * (((g - b) / d + 6) % 6) : mx == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4); return (h, mx == 0 ? 0 : d / mx, mx); }
    private static Color Rgb(double h, double s, double v) { double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c; var (r, g, b) = ((int)(h / 60) % 6) switch { 0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x) }; byte B(double q) => (byte)Math.Round((q + m) * 255); return Color.FromRgb(B(r), B(g), B(b)); }
}
