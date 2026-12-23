using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Orbit.App.Platform;
using Orbit.Core;

namespace Orbit.App.UI;

/// <summary>
/// The list of files: details, list or pictures of any size, with groups. It draws only what's on screen, so a folder with
/// a hundred thousand files opens and scrolls like a small one.
/// </summary>
public sealed class FileView : FrameworkElement
{
    private sealed record Group(string Title, int Start, int Count) { public double Y; public int Rows; }

    public Tab? Tab { get; private set; }
    private List<Entry> Items => Tab?.Items ?? Empty;
    private static readonly List<Entry> Empty = new();
    private List<Group> _groups = new();
    private int _cols = 1; private double _cellW, _cellH, _total;
    private double _offset;
    private int _hover = -1, _drop = -1;
    public bool IsActivePane { get; set; }

    public event Action? Scrolled;               // offset or height changed
    public event Action<Entry>? Opened;
    public event Action<Entry>? OpenedInNewTab;
    public event Action? SelectionChanged;
    public event Action<Point>? MenuAsked;
    public event Action<string>? SortAsked;
    public event Action<string, string[], bool>? Dropped; // folder, what, move
    public event Action? PreviewAsked;
    public event Action<int>? SizeAsked;

    public FileView()
    {
        Focusable = true; ClipToBounds = true; AllowDrop = true; FocusVisualStyle = null;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Thumbs.Ready += OnThumb; Themes.Changed += Refresh;
        Unloaded += (_, _) => { Thumbs.Ready -= OnThumb; Themes.Changed -= Refresh; };
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
    }
    private int _thumbQueued;
    private void OnThumb(string path) { if (Interlocked.Exchange(ref _thumbQueued, 1) == 0) Dispatcher.BeginInvoke(async () => { await Task.Delay(60); _thumbQueued = 0; InvalidateVisual(); }, System.Windows.Threading.DispatcherPriority.Background); }

    public void Show(Tab? t) { Tab = t; _hover = -1; _type = ""; Layout_(); Offset = t?.Offset ?? 0; }
    public void Refresh() { Layout_(); Offset = _offset; InvalidateVisual(); }

    // ---- where everything is ----
    private static double S => Themes.Current.TextSize;
    private double RowH => Themes.Current.RowHeight;
    public double HeadH => Tab?.Spec.View == ViewMode.Details ? RowH + 2 : 0;
    private const double GroupH = 32;
    public double Total => _total;
    public double Page => Math.Max(0, ActualHeight - HeadH);
    public double Offset
    {
        get => _offset;
        set { double v = Math.Max(0, Math.Min(value, Math.Max(0, _total - Page))); bool same = v == _offset; _offset = v; if (Tab is not null) Tab.Offset = v; if (!same) InvalidateVisual(); Scrolled?.Invoke(); }
    }
    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 300 : s.Width, double.IsInfinity(s.Height) ? 300 : s.Height);
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); Layout_(); Offset = _offset; InvalidateVisual(); }

    private void Layout_()
    {
        _groups = new(); double w = Math.Max(50, ActualWidth);
        if (Tab is null) { _total = 0; return; }
        var v = Tab.Spec.View;
        int size = Tab.Spec.IconSize;
        (_cellW, _cellH) = v switch { ViewMode.Details => (w, RowH), ViewMode.List => (Math.Min(w, 180 + S * 6), RowH), _ => (size + 26.0, size + S * 2.7 + 16) };
        _cols = v == ViewMode.Details ? 1 : Math.Max(1, (int)((w - 6) / _cellW));
        if (v != ViewMode.Details) _cellW = Math.Floor((w - 6) / _cols);
        double y = 0; int start = 0; var items = Items;
        if (Tab.Spec.Group.Length == 0) _groups.Add(new("", 0, items.Count));
        else
            for (int i = 1; i <= items.Count; i++)
                if (i == items.Count || Tab.GroupOf(items[i]) != Tab.GroupOf(items[start])) { _groups.Add(new(Tab.GroupOf(items[start]), start, i - start)); start = i; }
        foreach (var g in _groups) { g.Y = y; g.Rows = (g.Count + _cols - 1) / _cols; y += (g.Title.Length > 0 ? GroupH : 0) + g.Rows * _cellH; }
        _total = y + 8;
    }
    private double Top(Group g) => g.Y + (g.Title.Length > 0 ? GroupH : 0);
    private Rect RectOf(int i)
    {
        foreach (var g in _groups)
            if (i < g.Start + g.Count) { int k = i - g.Start; return new((k % _cols) * _cellW + (_cols > 1 ? 3 : 0), HeadH + Top(g) + k / _cols * _cellH - _offset, _cellW, _cellH); }
        return Rect.Empty;
    }
    private int At(Point p)
    {
        if (p.Y < HeadH) return -1;
        double y = p.Y - HeadH + _offset;
        foreach (var g in _groups)
        {
            double t = Top(g); if (y < t || y >= t + g.Rows * _cellH) continue;
            int c = (int)((p.X - (_cols > 1 ? 3 : 0)) / _cellW); if (c < 0 || c >= _cols) return -1;
            int k = (int)((y - t) / _cellH) * _cols + c;
            return k < g.Count ? g.Start + k : -1;
        }
        return -1;
    }
    public void BringIntoView(int i)
    {
        if (i < 0 || i >= Items.Count) return;
        var r = RectOf(i); double top = r.Y - HeadH + _offset;
        if (top < _offset) Offset = top; else if (top + r.Height > _offset + Page) Offset = top + r.Height - Page;
    }
    /// <summary>Where the name of an item is, for renaming it in place.</summary>
    public Rect NameRect(int i)
    {
        var r = RectOf(i);
        return Tab!.Spec.View == ViewMode.Icons ? new Rect(r.X + 4, r.Y + Tab.Spec.IconSize + 8, r.Width - 8, S * 1.6 + 8) : new Rect(r.X + 30, r.Y, Tab.Spec.View == ViewMode.Details ? Math.Max(120, Columns()[0].w - 34) : r.Width - 34, r.Height);
    }

    // ---- columns ----
    private static readonly Dictionary<string, double> Widths = new() { ["folder"] = 170, ["date"] = 128, ["type"] = 104, ["size"] = 82 };
    private List<(string key, string label, double x, double w)> Columns()
    {
        double w = ActualWidth; var keys = new List<string>();
        if (Tab?.Spec.Flat == true) keys.Add("folder");
        keys.AddRange(new[] { "date", "type", "size" });
        // narrow panes drop columns so the name stays readable
        foreach (var k in new[] { "type", "date", "folder", "size" }) if (w - keys.Sum(x => Widths[x]) < 160) keys.Remove(k);
        double name = Math.Max(60, w - keys.Sum(x => Widths[x]) - 4), at = name;
        var l = new List<(string, string, double, double)> { ("name", "Name", 0, name) };
        foreach (var k in keys) { l.Add((k, k switch { "folder" => "Folder", "date" => "Date modified", "type" => Tab?.Path == PathX.ThisPc ? "Space" : "Type", _ => "Size" }, at, Widths[k])); at += Widths[k]; }
        return l;
    }

    // ---- drawing ----
    private static Brush B(string k) => (Brush)Application.Current.Resources["c." + k];
    private static readonly Typeface IconFace = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private Typeface _face = new("Segoe UI"); private double _dpi = 1;
    private readonly Dictionary<string, FormattedText> _glyphs = new();
    private FormattedText Text(string s, Brush b, double w, double size = 0, int lines = 1, bool centre = false, bool bold = false)
    {
        var f = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? new Typeface(_face.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal) : _face, size > 0 ? size : S, b, _dpi)
        { MaxTextWidth = Math.Max(1, w), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis };
        if (centre) f.TextAlignment = TextAlignment.Center;
        return f;
    }
    private void Glyph(DrawingContext d, string g, Brush b, double size, double cx, double cy)
    {
        string k = $"{g}{size:0}{b.GetHashCode()}";
        if (!_glyphs.TryGetValue(k, out var f)) { if (_glyphs.Count > 200) _glyphs.Clear(); _glyphs[k] = f = new FormattedText(g, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, IconFace, size, b, _dpi); }
        d.DrawText(f, new Point(Math.Round(cx - f.Width / 2), Math.Round(cy - f.Height / 2)));
    }

    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight;
        d.DrawRectangle(B("pane"), null, new Rect(0, 0, w, h));
        if (Tab is null) return;
        _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; _face = new Typeface(Themes.FontOf(Themes.Current.Font), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var v = Tab.Spec.View; var cols = v == ViewMode.Details ? Columns() : null;
        d.PushClip(new RectangleGeometry(new Rect(0, HeadH, w, Math.Max(0, h - HeadH))));
        foreach (var g in _groups)
        {
            double y0 = HeadH + g.Y - _offset;
            if (y0 > h || y0 + GroupH + g.Rows * _cellH < 0) continue;
            if (g.Title.Length > 0 && y0 > -GroupH)
            {
                var t = Text(g.Title, B("text"), w - 60, bold: true); d.DrawText(t, new Point(10, y0 + 9));
                d.DrawText(Text(g.Count.ToString("N0"), B("faint"), 80), new Point(18 + t.Width, y0 + 9));
                d.DrawRectangle(B("line"), null, new Rect(10, y0 + GroupH - 3, w - 20, 1));
            }
            double top = HeadH + Top(g) - _offset;
            int r0 = Math.Max(0, (int)((HeadH - top) / _cellH)), r1 = Math.Min(g.Rows - 1, (int)((h - top) / _cellH));
            for (int i = r0 * _cols; i <= Math.Min(g.Count - 1, r1 * _cols + _cols - 1); i++) Draw(d, g.Start + i, v, cols);
        }
        if (_band is { } b && _bandFrom is { }) d.DrawRectangle(new SolidColorBrush(((SolidColorBrush)B("edge")).Color) { Opacity = 0.18 }, new Pen(B("edge"), 1), b);
        d.Pop();
        if (cols is not null)
        {
            d.DrawRectangle(B("bars"), null, new Rect(0, 0, w, HeadH - 1)); d.DrawRectangle(B("line"), null, new Rect(0, HeadH - 1, w, 1));
            foreach (var c in cols)
            {
                bool on = Tab.Spec.Sort == c.key; var t = Text(c.label, B(on ? "text" : "sec"), c.w - 26, S - 1);
                double x = c.x + (c.key == "name" ? 30 : 8); d.DrawText(t, new Point(x, (HeadH - t.Height) / 2));
                if (on) Glyph(d, Tab.Spec.Desc ? "\uE70D" : "\uE70E", B("sec"), 8, x + t.Width + 10, HeadH / 2);
                if (c.x > 0) d.DrawRectangle(B("line"), null, new Rect(c.x, 5, 1, HeadH - 11));
            }
        }
        if (_auto is { } a) { d.DrawEllipse(B("popup"), new Pen(B("line2"), 1), a, 13, 13); Glyph(d, "\uE8CB", B("sec"), 13, a.X, a.Y); }
    }

    private void Draw(DrawingContext d, int i, ViewMode v, List<(string key, string label, double x, double w)>? cols)
    {
        var e = Items[i]; var r = RectOf(i); bool sel = Tab!.Selected.Contains(e.Path), focus = i == Tab.Focus && IsActivePane && IsKeyboardFocusWithin;
        var box = v == ViewMode.Details ? new Rect(2, r.Y, r.Width - 4, r.Height) : new Rect(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4);
        double rad = v == ViewMode.Details ? Math.Min(2, Themes.Current.Corners) : Themes.Current.Corners;
        if (sel) { if (!IsActivePane) d.PushOpacity(0.6); d.DrawRoundedRectangle(B("select"), null, box, rad, rad); if (!IsActivePane) d.Pop(); }
        else if (i == _hover) d.DrawRoundedRectangle(B("hover"), null, box, rad, rad);
        if (i == _drop) d.DrawRoundedRectangle(null, new Pen(B("edge"), 2), Rect.Inflate(box, -1, -1), rad, rad);
        else if (focus && !sel) d.DrawRoundedRectangle(null, new Pen(B("line2"), 1), Rect.Inflate(box, -0.5, -0.5), rad, rad);
        bool dim = Tab.IsCut(e.Path) || e.Hidden; if (dim) d.PushOpacity(0.5);
        string kind = Kinds.Kind(e); var tint = B(PathX.Parent(e.Path) == PathX.ThisPc ? "document" : kind);
        double scale = Themes.Current.IconScale; string shown = Tab.Shown(e);
        if (Tab.Marks is not null && Tab.Marks.TryGetValue(e.Path, out var mark) && mark != Mark.Same)
            d.DrawRoundedRectangle(B(mark switch { Mark.OnlyHere => "good", Mark.Newer => "accent", Mark.Older => "faint", _ => "warn" }), null, new Rect(box.X, box.Y + 3, 3, box.Height - 6), 1.5, 1.5);
        bool pic = Settings.I.Thumbnails && Thumbs.Wants(e);

        if (v == ViewMode.Icons)
        {
            int size = Tab.Spec.IconSize; var area = new Rect(r.X + (r.Width - size) / 2, r.Y + 6, size, size);
            var img = pic ? Thumbs.Get(e, (int)(size * _dpi)) : null;
            if (img is not null) Picture(d, img, area);
            else Glyph(d, Kinds.GlyphOf(e), tint, Math.Min(size * 0.62, 120) * Math.Min(scale, 1.4), area.X + size / 2.0, area.Y + size / 2.0);
            if (img is not null && kind == "video") { d.DrawEllipse(new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), null, new Point(area.Right - 14, area.Bottom - 14), 10, 10); Glyph(d, "\uE768", Brushes.White, 10, area.Right - 13, area.Bottom - 14); }
            d.DrawText(Text(shown, B("text"), r.Width - 12, lines: 2, centre: true), new Point(r.X + 6, area.Bottom + 5));
        }
        else
        {
            double cy = r.Y + r.Height / 2, isz = Math.Min(r.Height - 4, 18 * scale);
            var img = pic ? Thumbs.Get(e, (int)(isz * _dpi)) : null;
            if (img is not null) Picture(d, img, new Rect(r.X + 17 - isz / 2, cy - isz / 2, isz, isz)); else Glyph(d, Kinds.GlyphOf(e), tint, Math.Min(r.Height - 6, 16 * scale), r.X + 17, cy);
            void Cell(string s, double x, double cw, string b, bool right = false) { if (s.Length == 0) return; var t = Text(s, B(b), cw); d.DrawText(t, new Point(right ? x + cw - t.Width : x, cy - t.Height / 2)); }
            if (cols is null) Cell(shown, r.X + 32, r.Width - 38, "text");
            else foreach (var c in cols)
                switch (c.key)
                {
                    case "name": Cell(shown, 32, c.w - 40, "text"); break;
                    case "folder": Cell(Tab.FolderOf(e), c.x + 8, c.w - 14, "sec"); break;
                    case "date": Cell(e.Modified.Year < 1980 ? "" : e.Modified.ToString("yyyy-MM-dd HH:mm"), c.x + 8, c.w - 14, "sec"); break;
                    case "type": Cell(Tab.Path == PathX.ThisPc ? Tab.SpaceOf(e) : Kinds.Type(e), c.x + 8, c.w - 12, "sec"); break;
                    case "size": Cell(Tab.SizeOf(e) is var s && s >= 0 ? Human.Size(s) : "", c.x, c.w - 12, "sec", true); break;
                }
        }
        if (dim) d.Pop();
    }
    private static void Picture(DrawingContext d, ImageSource img, Rect a)
    {
        double k = Math.Min(a.Width / img.Width, a.Height / img.Height); if (a.Width > 40) k = Math.Min(k, Math.Max(1, 48 / Math.Max(img.Width, img.Height)));
        double w = img.Width * k, h = img.Height * k; d.DrawImage(img, new Rect(Math.Round(a.X + (a.Width - w) / 2), Math.Round(a.Y + (a.Height - h) / 2), Math.Max(1, w), Math.Max(1, h)));
    }

    // ---- the mouse ----
    private Point? _press, _bandFrom; private Rect? _band; private int _pressed = -1; private HashSet<string> _bandBase = new(); private bool _dragged;
    private Point? _auto; private Point _autoAt; private bool _autoMoved; private int _autoItem = -1; private string? _resize; private double _resizeFrom;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus(); var p = e.GetPosition(this); int i = At(p);
        if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2 || Tab is null) return;
        if (e.ChangedButton == MouseButton.Middle)
        {
            _auto = _autoAt = p; _autoMoved = false; _autoItem = i; CaptureMouse(); CompositionTarget.Rendering += AutoScroll; Cursor = Cursors.ScrollNS; InvalidateVisual(); e.Handled = true; return;
        }
        if (e.ChangedButton == MouseButton.Left && p.Y < HeadH) { HeaderDown(p); e.Handled = true; return; }
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (e.ChangedButton == MouseButton.Right)
        {
            if (i < 0) Tab.Selected.Clear(); else if (!Tab.Selected.Contains(Items[i].Path)) Pick(i);
            Changed(); return;
        }
        if (e.ClickCount == 2 && i >= 0) { _press = null; Opened?.Invoke(Items[i]); e.Handled = true; return; }
        _press = p; _pressed = i; _dragged = false;
        if (i < 0) { _bandBase = ctrl || shift ? new(Tab.Selected) : new(); if (!ctrl && !shift) Tab.Selected.Clear(); _bandFrom = new(p.X, p.Y + _offset); Changed(); }
        else if (shift) Range(i, ctrl);
        else if (ctrl) { if (!Tab.Selected.Remove(Items[i].Path)) Tab.Selected.Add(Items[i].Path); Tab.Focus = Tab.Anchor = i; Changed(); }
        else if (!Tab.Selected.Contains(Items[i].Path)) Pick(i);
        CaptureMouse(); e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_auto is { } a) { _autoAt = p; if (Math.Abs(p.Y - a.Y) > 6) _autoMoved = true; return; }
        if (_resize is { } rk) { Widths[rk] = Math.Clamp(_resizeFrom - p.X, 50, Math.Max(60, ActualWidth - 180)); InvalidateVisual(); return; }
        if (_press is { } s && e.LeftButton == MouseButtonState.Pressed)
        {
            if (_bandFrom is { } f) { Band(p, f); return; }
            if (!_dragged && (Math.Abs(p.X - s.X) > 5 || Math.Abs(p.Y - s.Y) > 5)) { _dragged = true; _press = null; ReleaseMouseCapture(); DragOut(); }
            return;
        }
        int h = At(p); if (h != _hover) { _hover = h; InvalidateVisual(); ToolTip = h >= 0 && Items[h].Name.Length > 45 ? Items[h].Name : null; }
        Cursor = p.Y < HeadH && Edge(p) is not null ? Cursors.SizeWE : null;
    }
    private void Band(Point p, Point from)
    {
        if (p.Y < HeadH + 10) Offset -= 24; else if (p.Y > ActualHeight - 10) Offset += 24;
        var a = new Point(from.X, from.Y - _offset); _band = new Rect(a, p); var now = new HashSet<string>(_bandBase);
        // only the rows the rectangle crosses are looked at
        double y0 = _band.Value.Top - HeadH + _offset, y1 = _band.Value.Bottom - HeadH + _offset;
        foreach (var g in _groups)
        {
            double t = Top(g); int r0 = Math.Max(0, (int)Math.Floor((y0 - t) / _cellH)), r1 = Math.Min(g.Rows - 1, (int)Math.Floor((y1 - t) / _cellH));
            for (int k = r0 * _cols; k <= Math.Min(g.Count - 1, r1 * _cols + _cols - 1) && r1 >= 0; k++) if (_band.Value.IntersectsWith(RectOf(g.Start + k))) now.Add(Items[g.Start + k].Path);
        }
        Tab!.Selected = now; Changed();
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle && _auto is not null) { int it = _autoItem; bool moved = _autoMoved; EndAuto(); if (!moved && it >= 0 && it < Items.Count && Items[it].IsDir) OpenedInNewTab?.Invoke(Items[it]); e.Handled = true; return; }
        if (e.ChangedButton == MouseButton.Right) { MenuAsked?.Invoke(p); e.Handled = true; return; }
        if (e.ChangedButton != MouseButton.Left) return;
        if (_resize is not null) { _resize = null; ReleaseMouseCapture(); return; }
        // a plain click on one of several selected files leaves just that one
        if (_press is not null && !_dragged && _bandFrom is null && _pressed >= 0 && _pressed < Items.Count && Keyboard.Modifiers == ModifierKeys.None && Tab!.Selected.Count > 1) Pick(_pressed);
        _press = _bandFrom = null; _band = null; ReleaseMouseCapture(); InvalidateVisual();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_auto is not null) EndAuto(); _bandFrom = null; _band = null; _resize = null; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { if (_hover >= 0) { _hover = -1; InvalidateVisual(); } }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) SizeAsked?.Invoke(Math.Sign(e.Delta)); else Offset -= e.Delta / 120.0 * Math.Max(RowH * 3, Tab?.Spec.View == ViewMode.Icons ? _cellH * 0.6 : 0);
        e.Handled = true;
    }
    /// <summary>Middle button held: the further the mouse is from where it went down, the faster it scrolls.</summary>
    private void AutoScroll(object? s, EventArgs e)
    {
        if (_auto is not { } a) return;
        double d = _autoAt.Y - a.Y; if (Math.Abs(d) < 6) return;
        Offset += Math.Sign(d) * Math.Pow(Math.Abs(d) - 6, 1.45) / 14;
    }
    private void EndAuto() { _auto = null; CompositionTarget.Rendering -= AutoScroll; Cursor = null; ReleaseMouseCapture(); InvalidateVisual(); }

    private string? Edge(Point p) { foreach (var c in Columns()) if (c.x > 0 && Math.Abs(p.X - c.x) < 5) return c.key; return null; }
    private void HeaderDown(Point p)
    {
        if (Edge(p) is { } k) { _resize = k; _resizeFrom = p.X + Widths[k]; CaptureMouse(); return; }
        foreach (var c in Columns()) if (p.X >= c.x && p.X < c.x + c.w) SortAsked?.Invoke(c.key);
    }

    // ---- choosing ----
    private void Changed() { SelectionChanged?.Invoke(); InvalidateVisual(); }
    public void Pick(int i) { if (Tab is null || i < 0 || i >= Items.Count) return; Tab.Selected = new() { Items[i].Path }; Tab.Focus = Tab.Anchor = i; Changed(); }
    private void Range(int i, bool add)
    {
        int a = Math.Clamp(Tab!.Anchor, 0, Items.Count - 1); var s = add ? new HashSet<string>(Tab.Selected) : new();
        for (int k = Math.Min(a, i); k <= Math.Max(a, i); k++) s.Add(Items[k].Path);
        Tab.Selected = s; Tab.Focus = i; Changed();
    }
    public void SelectAll() { if (Tab is null) return; Tab.Selected = Items.Select(e => e.Path).ToHashSet(); Changed(); }
    public void Invert() { if (Tab is null) return; Tab.Selected = Items.Select(e => e.Path).Where(p => !Tab.Selected.Contains(p)).ToHashSet(); Changed(); }

    private string _type = ""; private DateTime _typed;
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        if (e.Text.Length == 0 || char.IsControl(e.Text[0]) || Tab is null || Items.Count == 0 || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        if (e.Text == " " && (DateTime.Now - _typed).TotalSeconds > 1) return;
        if ((DateTime.Now - _typed).TotalSeconds > 1) _type = "";
        _typed = DateTime.Now; bool again = _type.Length > 0 && _type.All(c => c == _type[0]) && e.Text == _type[..1]; _type += e.Text;
        string look = again ? e.Text : _type; int from = again || _type.Length == 1 ? Tab.Focus + 1 : Math.Max(0, Tab.Focus);
        for (int k = 0; k < Items.Count; k++) { int i = (from + k) % Items.Count; if (Items[i].Name.StartsWith(look, StringComparison.CurrentCultureIgnoreCase)) { Pick(i); BringIntoView(i); break; } }
        e.Handled = true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Tab is null || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
        int n = Items.Count, f = Math.Clamp(Tab.Focus, 0, Math.Max(0, n - 1)), to = -1;
        int page = Math.Max(1, (int)(Page / _cellH) - 1) * _cols;
        switch (e.Key)
        {
            case Key.Down: to = Down(f, _cols); break;
            case Key.Up: to = Down(f, -_cols); break;
            case Key.Right when _cols > 1: to = f + 1; break;
            case Key.Left when _cols > 1: to = f - 1; break;
            case Key.PageDown when Keyboard.Modifiers != ModifierKeys.Control: to = f + page; break;
            case Key.PageUp when Keyboard.Modifiers != ModifierKeys.Control: to = f - page; break;
            case Key.Home: to = 0; break;
            case Key.End: to = n - 1; break;
            case Key.Enter when n > 0 && Tab.Selected.Count > 0: Opened?.Invoke(Items[f]); e.Handled = true; return;
            case Key.Space when (DateTime.Now - _typed).TotalSeconds > 1:
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && n > 0) { if (!Tab.Selected.Remove(Items[f].Path)) Tab.Selected.Add(Items[f].Path); Changed(); } else PreviewAsked?.Invoke();
                e.Handled = true; return;
            default: return;
        }
        e.Handled = true; if (n == 0) return;
        if (Tab.Selected.Count == 0 && Tab.Focus <= 0 && e.Key is Key.Down or Key.Right && Tab.Selected.Count == 0) to = 0;
        to = Math.Clamp(to, 0, n - 1);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Range(to, false); else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Tab.Focus = to; InvalidateVisual(); } else Pick(to);
        BringIntoView(to);
    }
    /// <summary>One row up or down, staying in the same column across groups.</summary>
    private int Down(int i, int by)
    {
        if (_cols == 1 || _groups.Count <= 1) { int t = i + by; return t >= Items.Count ? (i / _cols < (Items.Count - 1) / _cols ? Items.Count - 1 : i) : t < 0 ? i : t; }
        int gi = _groups.FindIndex(g => i < g.Start + g.Count); if (gi < 0) return i; var g0 = _groups[gi]; int k = i - g0.Start, c = k % _cols, row = k / _cols + Math.Sign(by);
        if (row >= 0 && row < g0.Rows) return g0.Start + Math.Min(row * _cols + c, g0.Count - 1);
        if (by > 0) return gi + 1 < _groups.Count ? _groups[gi + 1].Start + Math.Min(c, _groups[gi + 1].Count - 1) : i;
        if (gi == 0) return i; var u = _groups[gi - 1]; return u.Start + Math.Min((u.Rows - 1) * _cols + c, u.Count - 1);
    }

    // ---- dragging ----
    private void DragOut()
    {
        if (Tab is null || Tab.Selected.Count == 0 || Tab.Path == PathX.ThisPc) return;
        var data = Clips.Data(Tab.Selected.ToArray(), null);
        try { DragDrop.DoDragDrop(this, data, DragDropEffects.Copy | DragDropEffects.Move); } catch (Exception x) { Log.Warn("Dragging didn't work: " + x.Message); }
        _drop = -1; InvalidateVisual();
    }
    private (string folder, int item)? Target(DragEventArgs e)
    {
        int i = At(e.GetPosition(this));
        if (i >= 0 && Items[i].IsDir && !(Tab!.Selected.Contains(Items[i].Path) && e.AllowedEffects.HasFlag(DragDropEffects.Move) && Clips.Read(e.Data).Contains(Items[i].Path))) return (Items[i].Path, i);
        return Tab is null || Tab.Path == PathX.ThisPc ? null : (Tab.Path, -1);
    }
    protected override void OnDragOver(DragEventArgs e)
    {
        var what = Clips.Read(e.Data); var t = what.Length > 0 ? Target(e) : null; e.Handled = true;
        var p = e.GetPosition(this); if (p.Y < HeadH + 24) Offset -= 14; else if (p.Y > ActualHeight - 24) Offset += 14;
        e.Effects = t is null ? DragDropEffects.None : Clips.IsMove(e, what, t.Value.folder) ? DragDropEffects.Move : DragDropEffects.Copy;
        int d = t?.item ?? -1; if (d != _drop) { _drop = d; InvalidateVisual(); }
    }
    protected override void OnDragLeave(DragEventArgs e) { _drop = -1; InvalidateVisual(); }
    protected override void OnDrop(DragEventArgs e)
    {
        _drop = -1; InvalidateVisual(); e.Handled = true; var what = Clips.Read(e.Data); if (what.Length == 0 || Target(e) is not { } t) return;
        bool move = Clips.IsMove(e, what, t.folder);
        if (move && what.All(w => PathX.Same(PathX.Parent(w) ?? "", t.folder))) return; // dropped where it already is
        e.Effects = DragDropEffects.Copy; // Orbit does the moving itself, so the program it came from mustn't
        Dispatcher.BeginInvoke(() => Dropped?.Invoke(t.folder, what, move));
    }
}

/// <summary>The clipboard and dragging, shared with File Explorer. Files on a phone travel in Orbit's own format.</summary>
public static class Clips
{
    private const string Own = "Orbit.Paths";
    public static DataObject Data(string[] paths, bool? cut)
    {
        var d = new DataObject(); d.SetData(Own, string.Join("\n", paths));
        var local = paths.Where(PathX.IsLocal).ToArray();
        if (local.Length > 0) { var c = new System.Collections.Specialized.StringCollection(); c.AddRange(local); d.SetFileDropList(c); }
        if (cut is { } m) d.SetData("Preferred DropEffect", new System.IO.MemoryStream(BitConverter.GetBytes(m ? 2 : 5)));
        return d;
    }
    public static string[] Read(IDataObject d)
    {
        try
        {
            if (d.GetDataPresent(Own) && d.GetData(Own) is string s) return s.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] f ? f : Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
    }
    public static bool IsCut(IDataObject d) { try { return d.GetData("Preferred DropEffect") is System.IO.MemoryStream m && m.Length > 0 && (m.ToArray()[0] & 2) != 0; } catch { return false; } }
    /// <summary>Ctrl copies, Shift moves; otherwise like Explorer, a move on the same drive and a copy to another.</summary>
    public static bool IsMove(DragEventArgs e, string[] what, string to)
    {
        if (e.KeyStates.HasFlag(DragDropKeyStates.ControlKey)) return false; if (e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey)) return true;
        return what.Length > 0 && string.Equals(PathX.Root(what[0]), PathX.Root(to), StringComparison.OrdinalIgnoreCase);
    }
    public static HashSet<string> CutNow { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public static event Action? Changed;
    public static bool Put(string[] paths, bool cut)
    {
        for (int i = 0; i < 6; i++) try { Clipboard.SetDataObject(Data(paths, cut), true); CutNow = cut ? new(paths, StringComparer.OrdinalIgnoreCase) : new(); Changed?.Invoke(); return true; } catch { Thread.Sleep(40); }
        return false;
    }
    public static void ClearCut() { if (CutNow.Count == 0) return; CutNow = new(); try { Clipboard.Clear(); } catch { } Changed?.Invoke(); }
}
