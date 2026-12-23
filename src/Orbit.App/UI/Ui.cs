using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Orbit.App.UI;

/// <summary>Small building blocks. Colours are bound to the theme, so changing it changes everything at once.</summary>
public static class Ui
{
    public static T Res<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }
    public static T At<T>(this T e, int row = 0, int col = 0, int rows = 1, int cols = 1) where T : UIElement { Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetRowSpan(e, rows); Grid.SetColumnSpan(e, cols); return e; }
    public static T Dock<T>(this T e, Dock d) where T : UIElement { DockPanel.SetDock(e, d); return e; }
    public static T M<T>(this T e, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new(l, t, r, b); return e; }
    public static Style S(string k) => (Style)Application.Current.Resources[k];

    public static TextBlock Text(string s, string colour = "text", bool small = false, bool bold = false, bool wrap = false)
    {
        var t = new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        t.Res(TextBlock.ForegroundProperty, "c." + colour).Res(TextBlock.FontSizeProperty, small ? "s.small" : "s.text"); if (bold) t.FontWeight = FontWeights.SemiBold; return t;
    }
    public static TextBlock Title(string s) { var t = Text(s, bold: true); return t.Res(TextBlock.FontSizeProperty, "s.title"); }
    public static TextBlock Head(string s) => Text(s, bold: true).M(0, 18, 0, 6);
    public static TextBlock Note(string s) => Text(s, "sec", small: true, wrap: true).M(0, 0, 0, 8);
    public static TextBlock Glyph(string g, double size = 14, string colour = "sec") => new TextBlock { Text = g, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }.Res(TextBlock.FontFamilyProperty, "f.icon").Res(TextBlock.ForegroundProperty, "c." + colour);

    public static Button Btn(string text, Action click, string? style = null, string? tip = null, string? glyph = null)
    {
        object content = text;
        if (glyph is not null) { var p = new StackPanel { Orientation = Orientation.Horizontal }; var g = new TextBlock { Text = glyph, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 1, text.Length > 0 ? 7 : 0, 0) }; g.Res(TextBlock.FontFamilyProperty, "f.icon"); p.Children.Add(g); p.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }); content = p; }
        var b = new Button { Content = content, ToolTip = tip }; if (style is not null) b.Style = S(style); b.Click += (_, _) => click(); return b;
    }
    public static Button Icon(string glyph, Action click, string tip) { var b = new Button { Content = glyph, Style = S("Icon"), ToolTip = tip }; System.Windows.Automation.AutomationProperties.SetName(b, tip); b.Click += (_, _) => click(); return b; }
    public static CheckBox Check(string text, bool on, Action<bool> set, string? tip = null) { var c = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = on, ToolTip = tip, Margin = new(0, 5, 0, 5) }; c.Click += (_, _) => set(c.IsChecked == true); return c; }

    /// <summary>A button that opens a list to choose from.</summary>
    public static Button Drop<T>(IReadOnlyList<(T value, string label)> options, T now, Action<T> set, double width = 180)
    {
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        string Of(T v) => options.FirstOrDefault(o => EqualityComparer<T>.Default.Equals(o.value, v)).label ?? v?.ToString() ?? "";
        label.Text = Of(now); var d = new DockPanel { Width = width - 24 }; d.Children.Add(Glyph("\uE70D", 9).Dock(System.Windows.Controls.Dock.Right)); d.Children.Add(label);
        var b = new Button { Content = d, Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => { var m = new ContextMenu(); foreach (var (v, l) in options) m.Items.Add(Item(l, () => { now = v; label.Text = l; set(v); }, on: EqualityComparer<T>.Default.Equals(v, now))); Under(m, b); };
        return b;
    }
    public static MenuItem Item(string text, Action? click, string? keys = null, string? glyph = null, bool on = false, bool enabled = true)
    {
        var m = new MenuItem { Header = text.Replace("_", "__"), InputGestureText = keys ?? "", IsChecked = on, IsEnabled = enabled };
        if (glyph is not null) m.Icon = Glyph(glyph, 14);
        if (click is not null) m.Click += (_, _) => click(); return m;
    }
    public static MenuItem Sub(string text, string? glyph, params object[] items) { var m = Item(text, null, null, glyph); foreach (var i in items) m.Items.Add(i); return m; }
    public static void Under(ContextMenu m, FrameworkElement b) { m.PlacementTarget = b; m.Placement = PlacementMode.Bottom; m.VerticalOffset = 2; m.IsOpen = true; }
    public static Border Card(UIElement child, double pad = 18)
    {
        var b = new Border { Child = child, BorderThickness = new(1), Padding = new(pad), Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 4, Opacity = 0.45 } };
        return b.Res(Border.BackgroundProperty, "c.popup").Res(Border.BorderBrushProperty, "c.line2").Res(Border.CornerRadiusProperty, "r.popup");
    }
    public static Border Line(bool vertical = false) => (vertical ? new Border { Width = 1 } : new Border { Height = 1 }).Res(Border.BackgroundProperty, "c.line");
    public static ScrollViewer Scroll(UIElement c) => new() { Content = c, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    public static StackPanel Row(params UIElement[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in c) p.Children.Add(x); return p; }
    public static StackPanel Col(params UIElement[] c) { var p = new StackPanel(); foreach (var x in c) p.Children.Add(x); return p; }
    /// <summary>A label on the left and a control on the right.</summary>
    public static Grid Field(string label, FrameworkElement c, double w = 190) { var g = new Grid { Margin = new(0, 4, 0, 4) }; g.ColumnDefinitions.Add(new() { Width = new(w) }); g.ColumnDefinitions.Add(new()); g.Children.Add(Text(label, wrap: true)); g.Children.Add(c.At(0, 1)); return g; }
    public static Grid SliderField(string label, double min, double max, double now, double step, Func<double, string> show, Action<double> set)
    {
        var v = Text(show(now), "sec").M(12); v.Width = 80; var s = new Slider { Minimum = min, Maximum = max, Value = now, TickFrequency = step, IsSnapToTickEnabled = true, Width = 220, SmallChange = step, LargeChange = step };
        s.ValueChanged += (_, e) => { v.Text = show(e.NewValue); set(e.NewValue); }; return Field(label, Row(s, v));
    }
}

/// <summary>
/// Pop-ups drawn inside Orbit's own window, over a dimmed background: settings, history, questions. Esc or a click outside
/// closes them, innermost first.
/// </summary>
public sealed class Overlay : Grid
{
    private readonly Stack<(Grid layer, Action? closed, bool sticky, IInputElement? focus)> _open = new();
    public bool Any => _open.Count > 0;
    public Overlay() { Visibility = Visibility.Collapsed; }

    public Action Show(FrameworkElement content, Action? closed = null, bool sticky = false, bool card = true, bool dark = true)
    {
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb((byte)(dark ? 130 : 1), 0, 0, 0)) }; var layer = new Grid();
        layer.Children.Add(dim); FrameworkElement c = card ? Ui.Card(content) : content; c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; if (card) c.Margin = new(24); layer.Children.Add(c);
        KeyboardNavigation.SetTabNavigation(layer, KeyboardNavigationMode.Cycle); KeyboardNavigation.SetControlTabNavigation(layer, KeyboardNavigationMode.None);
        dim.MouseLeftButtonDown += (_, e) => { if (!sticky) Close(layer); e.Handled = true; };
        _open.Push((layer, closed, sticky, Keyboard.FocusedElement)); Children.Add(layer); Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() => { if (!c.IsKeyboardFocusWithin) c.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }, System.Windows.Threading.DispatcherPriority.Input);
        return () => Close(layer);
    }
    private void Close(Grid layer)
    {
        if (!_open.Any(o => o.layer == layer)) return;
        while (_open.TryPop(out var o)) { Children.Remove(o.layer); if (_open.Count == 0) Visibility = Visibility.Collapsed; o.closed?.Invoke(); try { o.focus?.Focus(); } catch { } if (o.layer == layer) break; }
    }
    /// <summary>Closes the one on top. True when there was one.</summary>
    public bool Escape() { if (_open.Count == 0) return false; Close(_open.Peek().layer); return true; }

    public Task<bool> Ask(string title, string text, string yes, bool danger = false, string no = "Cancel", FrameworkElement? more = null)
    {
        var t = new TaskCompletionSource<bool>(); Action close = () => { };
        var go = Ui.Btn(yes, () => { t.TrySetResult(true); close(); }, "Primary"); go.IsDefault = true; if (danger) go.Style = Ui.S("Danger");
        var back = Ui.Btn(no, () => close(), "Answer"); back.MinWidth = 88; go.MinWidth = 88; var row = Ui.Row(back, go.M(14)); row.HorizontalAlignment = HorizontalAlignment.Right; row.Margin = new(4, 0, 4, 4);
        // the ring shows which button Enter presses; the arrow keys move it
        KeyboardNavigation.SetDirectionalNavigation(row, KeyboardNavigationMode.Cycle); var p = Ui.Col(Ui.Title(title).Wrap(), Ui.Text(text, "sec", wrap: true).M(0, 8, 0, more is null ? 18 : 12)); if (more is not null) p.Children.Add(more.M(0, 0, 0, 18)); p.Children.Add(row); p.Width = 440;
        close = Show(p, () => t.TrySetResult(false)); Dispatcher.BeginInvoke(() => go.Focus(), System.Windows.Threading.DispatcherPriority.ContextIdle); return t.Task;
    }
    public Task<string?> AskText(string title, string text, string value, string yes, Func<string, string?>? check = null)
    {
        var t = new TaskCompletionSource<string?>(); Action close = () => { }; var box = new TextBox { Text = value }; var err = Ui.Text("", "bad", small: true, wrap: true).M(0, 6);
        void Go() { string v = box.Text.Trim(); if (check?.Invoke(v) is { } bad) { err.Text = bad; return; } t.TrySetResult(v); close(); }
        var go = Ui.Btn(yes, Go, "Primary"); go.IsDefault = true; var row = Ui.Row(Ui.Btn("Cancel", () => close()), go.M(8)); row.HorizontalAlignment = HorizontalAlignment.Right; row.Margin = new(0, 14, 0, 0);
        var p = Ui.Col(Ui.Title(title), Ui.Text(text, "sec", wrap: true).M(0, 8, 0, 10), box, err, row); p.Width = 440; close = Show(p, () => t.TrySetResult(null));
        Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, System.Windows.Threading.DispatcherPriority.ContextIdle); return t.Task;
    }
}
