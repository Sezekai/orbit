using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Orbit.App.Platform;
using Orbit.Core;

namespace Orbit.App.UI;

/// <summary>
/// The list of files: details, list or pictures of any size, with groups. It draws only what's on screen, so a folder with
/// a hundred thousand files opens and scrolls like a small one.
/// </summary>
public sealed class FileView : FrameworkElement
{
    /// <summary>Rows of pictures are as tall as their tallest picture and longest name, so <c>Ys</c> says where each starts and <c>Pic</c> how tall its pictures are.</summary>
    private sealed record Group(string Title, int Start, int Count) { public double Y; public int Rows; public double[]? Ys; public double[]? Pic; }

    public Tab? Tab { get; private set; }
    private List<Entry> Items => Tab?.Items ?? Empty;
    private static readonly List<Entry> Empty = new();
    private List<Group> _groups = new();
    private int _cols = 1; private double _cellW, _cellH, _total;
    private double _offset, _side, _sideMost;
    private int _hover = -1, _drop = -1;
    public bool IsActivePane { get; set; }

    public event Action? Scrolled;               // offset or height changed
    public event Action<Entry>? Opened;
    public event Action<Entry>? OpenedInNewTab;
    public event Action? SelectionChanged;
    public event Action<Point>? MenuAsked;
    public event Action? HeadMenuAsked;
    public event Action<string>? SortAsked;
    public event Action<string, string[], bool>? Dropped; // folder, what, move
    public event Action? PreviewAsked;
    public event Action<int>? SizeAsked;

    public FileView()
    {
        Focusable = true; ClipToBounds = true; AllowDrop = true; FocusVisualStyle = null;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display); RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); ToolTipService.SetIsEnabled(this, false);
        void Hook() { Unhook(); Thumbs.Ready += OnReady; Folders.Ready += OnFolder; Folders.AllIn += OnAllIn; Themes.Changed += Refresh; }
        void Unhook() { Thumbs.Ready -= OnReady; Folders.Ready -= OnFolder; Folders.AllIn -= OnAllIn; Themes.Changed -= Refresh; }
        Hook(); Loaded += (_, _) => { Hook(); InvalidateVisual(); }; Unloaded += (_, _) => { Unhook(); HideTip(); Thumbs.Leave(this); Folders.Leave(this); _seenItems = null; };
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual(); _tipTimer.Tick += (_, _) => { _tipTimer.Stop(); ShowTip(); }; _sharp.Tick += (_, _) => { _sharp.Stop(); RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); };
    }
    private int _redraw;
    /// <summary>Many pictures arriving together make one redraw, and clicks and keys go first.</summary>
    private void OnReady(string path) { _came.Enqueue(path); if (Interlocked.Exchange(ref _redraw, 1) == 0) Dispatcher.BeginInvoke(async () => { await Task.Delay(50); _redraw = 0; Shaped(); InvalidateVisual(); }, DispatcherPriority.Background); }
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _came = new();
    private void OnFolder(string path) { OnReady(path); if (_tipFor?.Path == path) Dispatcher.BeginInvoke(FillTip); }
    private void OnAllIn(object who) { if (who == this) Dispatcher.BeginInvoke(() => { if (Tab?.Spec.Sort is "size" or "items") Tab.Resort(); }); }

    public void Show(Tab? t) { Tab = t; _hover = -1; _type = ""; _side = 0; HideTip(); Layout_(); Offset = t?.Offset ?? 0; InvalidateVisual(); }
    public void Refresh() { Layout_(); Offset = _offset; InvalidateVisual(); }

    // ---- where everything is ----
    private double S => Themes.Current.NameSize;
    private double _dpi = 1;
    /// <summary>For the pictures the build takes at another scaling than its own screen's.</summary>
    public static double? ForceDpi { get; set; }
    /// <summary>Everything sits on whole pixels, so every line and gap is the same at any scaling (at 125%, a 26 high row is 32.5 pixels).</summary>
    private double Px(double v) => Math.Round(v * _dpi) / _dpi;
    private double One => 1 / _dpi;
    private double RowH => Px(Math.Max(Themes.Current.RowHeight, S + 6));
    public double HeadH => Tab?.Spec.View == ViewMode.Details ? RowH + Px(4) : 0;
    private double LineH => Px(S * 1.36);
    private const double GroupH = 32, Pad = 4, Least = 6;
    public double Total => _total;
    public double Page => Math.Max(0, ActualHeight - HeadH);
    public double Offset
    {
        get => _offset;
        set { double v = Px(Math.Max(0, Math.Min(value, Math.Max(0, _total - Page)))); bool same = v == _offset; _offset = v; if (Tab is not null) Tab.Offset = v; if (!same) { HideTip(); InvalidateVisual(); } Scrolled?.Invoke(); }
    }
    /// <summary>Sideways, only in details and only after a column was made wider than the pane.</summary>
    public double Side { get => _side; set { double v = Px(Math.Clamp(value, 0, _sideMost)); if (v == _side) return; _side = v; InvalidateVisual(); Scrolled?.Invoke(); } }
    public double SideMost => _sideMost;
    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 300 : s.Width, double.IsInfinity(s.Height) ? 300 : s.Height);
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); Layout_(); Offset = _offset; InvalidateVisual(); }
    protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Refresh(); }

    private void Layout_()
    {
        Face(); _groups = new(); double w = Math.Max(50, ActualWidth); _sideMost = 0;
        if (Tab is null) { _total = 0; return; }
        var v = Tab.Spec.View; var items = Items; int size = Tab.Spec.IconSize;
        double room = w - Edge_ * 2; double gapY = 0;
        // as many as fit, and what's left over is shared out between them, so there's never an empty strip at the end
        if (v == ViewMode.Icons) { _boxW = Px(Math.Max(size + Pad * 2, 74)); Measure(_boxW); Shapes(); _cols = Math.Max(1, (int)(room / (_boxW + Least))); _cellW = Math.Max(_boxW, room / _cols); gapY = Px(Math.Clamp(_cellW - _boxW, Least, 16) + 2); _cellH = Px(size) + LineH * 2 + Px(Pad * 2) + gapY; }
        else if (v == ViewMode.List)
        {
            Measure(0); _cellH = RowH; double want = Math.Clamp(_longest + RowH + 24, 150, 460);
            if (Tab.Spec.Widths.TryGetValue("list", out double own)) { _cellW = Math.Clamp(own, 90, Math.Max(90, room)); _cols = Math.Max(1, (int)((room + 1) / _cellW)); } else { _cols = Math.Max(1, (int)Math.Round(room / want)); _cellW = room / _cols; }
            _boxW = _cellW - Px(8);
        }
        else { (_cellW, _cellH, _boxW, _cols) = (w, RowH, w, 1); Columns(); _side = Math.Min(_side, _sideMost); }
        double y = v == ViewMode.Details ? 0 : Px(3); int start = 0;
        if (Tab.Spec.Group.Length == 0) _groups.Add(new("", 0, items.Count));
        else
            for (int i = 1; i <= items.Count; i++)
                if (i == items.Count || Tab.GroupOf(items[i]) != Tab.GroupOf(items[start])) { _groups.Add(new(Tab.GroupOf(items[start]), start, i - start)); start = i; }
        foreach (var g in _groups)
        {
            g.Y = y; g.Rows = (g.Count + _cols - 1) / _cols;
            if (v == ViewMode.Icons)
            {
                g.Ys = new double[g.Rows + 1]; g.Pic = new double[g.Rows]; double at = 0;
                for (int r = 0; r < g.Rows; r++)
                {
                    int lines = 1; double tall = 0; for (int k = r * _cols, end = Math.Min(g.Count, k + _cols); k < end; k++) { int i = g.Start + k; lines = Math.Max(lines, _lines[i]); tall = Math.Max(tall, High(i, size)); }
                    g.Pic[r] = Px(tall); g.Ys[r] = at; at += Px(Pad) + g.Pic[r] + Px(Pad) + lines * LineH + gapY;
                }
                g.Ys[g.Rows] = at;
            }
            y += (g.Title.Length > 0 ? GroupH : 0) + Tall(g);
        }
        _total = y + 6;
    }
    private double Tall(Group g) => g.Ys is { } y ? y[g.Rows] : g.Rows * _cellH;
    private double RowTop(Group g, int r) => g.Ys is { } y ? y[r] : r * _cellH;
    /// <summary>The row at a height inside a group; below 0 or past the last when it's outside.</summary>
    private int RowAt(Group g, double y)
    {
        if (y < 0) return -1; if (g.Ys is not { } ys) return (int)(y / _cellH); if (y >= ys[g.Rows]) return g.Rows;
        int k = Array.BinarySearch(ys, y); return k >= 0 ? k : ~k - 1;
    }
    private const double Edge_ = 3;
    private double Left => Tab?.Spec.View != ViewMode.Details ? Px(Edge_) : 0;
    private double _boxW;

    // ---- how tall each picture is ----
    /// <summary>For every file: how tall its picture is beside the size asked for, and the most pixels it has. Below zero while it isn't known.</summary>
    private float[] _high = Array.Empty<float>(); private int[] _most = Array.Empty<int>(); private List<Entry>? _shaped; private string _shapedFor = ""; private float _guess; private readonly Dictionary<string, int> _index = new();
    private double High(int i, double size)
    {
        double h = _high[i] < 0 ? _guess > 0 ? _guess : 1 : _high[i]; if (_most[i] == int.MaxValue) return h * size; return h * Math.Min(size, Math.Max(_most[i] * One, 48)); // a tiny picture isn't blown up
    }
    private void Shapes()
    {
        var items = Items; string k = $"{items.Count}|{Settings.I.Thumbnails}|{Themes.Current.WindowsFolders}|{Tab!.Spec.IconSize * _dpi > 64}"; if (ReferenceEquals(items, _shaped) && k == _shapedFor) return; _shaped = items; _shapedFor = k; _index.Clear(); _guess = 0;
        if (_high.Length < items.Count) { _high = new float[items.Count + 64]; _most = new int[items.Count + 64]; } for (int i = 0; i < items.Count; i++) { _index[items[i].Path] = i; ShapeOne(i); }
    }
    private bool ShapeOne(int i)
    {
        var e = Items[i]; float h; int most = int.MaxValue; bool pic = (Settings.I.Thumbnails || e.IsDir) && Thumbs.Wants(e, (int)(Tab!.Spec.IconSize * _dpi)); var s = pic ? Thumbs.ShapeOf(e) : null;
        if (pic && s is { High: > 0 } g) { h = g.High; most = g.Most; if (e.IsDir) h = Math.Min(h, 0.9f); else _guess = Math.Max(_guess, h); } else if (pic && s is null && !e.IsDir) h = -1; else h = (float)FileArt.High(e);
        if (Tab!.Path == PathX.ThisPc) { h = 0.84f; most = int.MaxValue; } if (_high[i] == h && _most[i] == most) return false; _high[i] = h; _most[i] = most; return true;
    }
    /// <summary>Pictures have come in: rows get the height they need, and what's being looked at stays where it is.</summary>
    private void Shaped()
    {
        bool any = false; float was = _guess; while (_came.TryDequeue(out var p)) if (ReferenceEquals(_shaped, Items) && _index.TryGetValue(p, out int i) && i < Items.Count) any |= ShapeOne(i);
        if ((any || was != _guess) && Tab?.Spec.View == ViewMode.Icons) Hold(FirstSeen(), () => { });
    }
    /// <summary>The first row whose top can be seen.</summary>
    private int FirstSeen() { foreach (var g in _groups) for (int r = Math.Max(0, RowAt(g, _offset - Top(g))); r < g.Rows; r++) if (Top(g) + RowTop(g, r) >= _offset - 1) return g.Start + r * _cols; return CellAt(new Point(Left + 5, HeadH + 5)); }
    private void Hold(int i, Action change)
    {
        double was = i >= 0 && i < Items.Count ? RectOf(i).Y : 0; change(); Layout_(); if (i >= 0 && i < Items.Count && _offset > 0) { double now = RectOf(i).Y, at = _offset; _offset = -1; Offset = Math.Max(0, at + now - was); } else Offset = _offset; InvalidateVisual();
    }
    private double Top(Group g) => g.Y + (g.Title.Length > 0 ? GroupH : 0);
    private Group? GroupOf(int i) { foreach (var g in _groups) if (i < g.Start + g.Count) return g; return null; }
    private Rect RectOf(int i)
    {
        if (GroupOf(i) is not { } g) return Rect.Empty; int k = i - g.Start, r = k / _cols; double t = RowTop(g, r);
        double x0 = Px(k % _cols * _cellW + Left), x1 = Px((k % _cols + 1) * _cellW + Left); return new(x0, Px(HeadH + Top(g) + t - _offset), _cols == 1 && Tab?.Spec.View == ViewMode.Details ? _cellW : x1 - x0, (g.Ys is { } y ? y[r + 1] : t + _cellH) - t);
    }
    /// <summary>The part of its cell a file really takes up: around the picture and its name. The rest is empty space.</summary>
    private Rect BoxOf(int i)
    {
        var r = RectOf(i); if (r.IsEmpty) return r; if (Tab!.Spec.View == ViewMode.Details) return new(Px(2), r.Y, Math.Max(1, r.Width - Px(4)), r.Height - One); if (Tab.Spec.View == ViewMode.List) return new(r.X, r.Y, Math.Max(1, r.Width - Px(8)), r.Height - One);
        double low = PicBottom(i), top = low - Px(High(i, Tab.Spec.IconSize)) - Px(Pad); return new(Px(r.X + (r.Width - _boxW) / 2), top, _boxW, low + Px(Pad) + _lines[i] * LineH + Px(2) - top);
    }
    private int CellAt(Point p)
    {
        if (p.Y < HeadH) return -1; double y = p.Y - HeadH + _offset;
        foreach (var g in _groups)
        {
            double t = Top(g); if (y < t || y >= t + Tall(g)) continue;
            int c = (int)((p.X - Left) / _cellW); if (c < 0 || c >= _cols || p.X < Left) return -1;
            int k = RowAt(g, y - t) * _cols + c; return k >= 0 && k < g.Count ? g.Start + k : -1;
        }
        return -1;
    }
    /// <summary>The file here, or -1 over empty space.</summary>
    internal int At(Point p) { int i = CellAt(p); if (i < 0) return -1; if (Tab!.Spec.View == ViewMode.Details) return i; var b = BoxOf(i); b.Height += One; return b.Contains(p) ? i : -1; }
    internal (int cols, double left, double right, double gap) Spread() { var a = BoxOf(0); var z = BoxOf(Math.Min(_cols, Items.Count) - 1); return (_cols, a.X, ActualWidth - z.Right, _cols > 1 ? BoxOf(1).X - a.Right : 0); }
    internal Rect Place(int i) => BoxOf(i); internal double PicTop(int i) => BoxOf(i).Y + Px(Pad);
    public void BringIntoView(int i)
    {
        if (i < 0 || i >= Items.Count) return;
        var r = RectOf(i); double top = r.Y - HeadH + _offset;
        if (top < _offset) Offset = top; else if (top + r.Height > _offset + Page) Offset = top + r.Height - Page;
    }
    /// <summary>Where the name of an item is, for renaming it in place.</summary>
    public Rect NameRect(int i)
    {
        var r = BoxOf(i); if (Tab!.Spec.View == ViewMode.Icons) { double y = PicBottom(i); return new Rect(r.X + 2, y + 2, r.Width - 4, LineH + 8); }
        return new Rect(r.X + RowH + 8 - _side, r.Y, Tab.Spec.View == ViewMode.Details ? Math.Max(120, Columns()[0].w - RowH - 10) : r.Width - RowH - 10, r.Height);
    }
    private double PicBottom(int i) { var g = GroupOf(i)!; return RectOf(i).Y + Px(Pad) + g.Pic![(i - g.Start) / _cols]; }
    /// <summary>Changes the size or the view while whatever is under the mouse (or first on screen) stays where it is.</summary>
    public void Zoom(Action change)
    {
        var m = Mouse.GetPosition(this); int i = IsMouseOver ? CellAt(m) : -1; if (i < 0) i = CellAt(new Point(Left + 5, HeadH + 5));
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.LowQuality); _sharp.Stop(); _sharp.Start(); HideTip(); Hold(i, change);
    }
    private readonly DispatcherTimer _sharp = new() { Interval = TimeSpan.FromMilliseconds(220) };

    // ---- names: up to three lines, broken the way File Explorer breaks them ----
    private const int MostLines = 3;
    private Typeface _face = new("Segoe UI"); private readonly float[] _adv = new float[65536]; private string _faceKey = "";
    private byte[] _lines = Array.Empty<byte>(); private List<Entry>? _measured; private string _measuredFor = ""; private double _longest;
    private readonly Dictionary<(string, Brush, int, int), FormattedText> _texts = new(); private readonly Dictionary<(string, Brush, int), FormattedText[]> _names = new(); private readonly Dictionary<string, FormattedText> _glyphs = new();
    private void Face()
    {
        _dpi = ForceDpi ?? VisualTreeHelper.GetDpi(this).PixelsPerDip; string k = $"{Themes.Current.Font}|{S}|{_dpi}"; if (k == _faceKey) return;
        _faceKey = k; _face = new Typeface(Themes.FontOf(Themes.Current.Font), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal); Array.Clear(_adv); _texts.Clear(); _names.Clear(); _glyphs.Clear(); _measured = null;
    }
    private FormattedText Raw(string s, Brush b, double size = 0, bool bold = false) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? new Typeface(_face.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal) : _face, size > 0 ? size : S, b, null, TextFormattingMode.Ideal, _dpi);
    private float Adv(string s, int i)
    {
        char c = s[i]; if (char.IsLowSurrogate(c) && i > 0) return 0; if (char.IsHighSurrogate(c) && i + 1 < s.Length) return (float)Raw(s.Substring(i, 2), Brushes.White).WidthIncludingTrailingWhitespace;
        float a = _adv[c]; if (a == 0) _adv[c] = a = Math.Max(0.01f, (float)Raw(c.ToString(), Brushes.White).WidthIncludingTrailingWhitespace); return a;
    }
    /// <summary>Breaks after a space where it can, and anywhere in a long word. Gives where each line ends.</summary>
    private int Break(string s, double w, Span<int> ends)
    {
        int n = 0, start = 0, space = -1; double at = 0, after = 0;
        for (int i = 0; i < s.Length; i++)
        {
            double a = Adv(s, i); if (at + a > w && i > start && s[i] != ' ')
            {
                if (n == ends.Length - 1) { ends[n++] = s.Length; return n; }
                if (space >= start) { ends[n++] = start = space + 1; at = after; } else { ends[n++] = start = i; at = 0; }
                space = -1; after = 0;
            }
            at += a; if (space >= 0) after += a; if (s[i] == ' ') { space = i; after = 0; }
        }
        ends[n++] = s.Length; return n;
    }
    private void Measure(double w)
    {
        var items = Items; string k = $"{_faceKey}|{w}|{Tab!.Spec.Extensions}|{items.Count}"; if (ReferenceEquals(items, _measured) && k == _measuredFor) return; _measured = items; _measuredFor = k; _names.Clear();
        if (w == 0) { double m = 0; for (int i = 0; i < Math.Min(items.Count, 20000); i++) { string s = Tab.Shown(items[i]); double x = 0; for (int c = 0; c < s.Length; c++) x += Adv(s, c); m = Math.Max(m, x); } _longest = m; return; }
        if (_lines.Length < items.Count) _lines = new byte[items.Count + 64]; Span<int> e = stackalloc int[MostLines]; for (int i = 0; i < items.Count; i++) _lines[i] = (byte)Break(Tab.Shown(items[i]), w - 4, e);
    }
    private FormattedText[] NameLines(string s, Brush b, double w)
    {
        var k = (s, b, (int)(w * 8)); if (_names.TryGetValue(k, out var t)) return t; if (_names.Count > 1500) _names.Clear();
        Span<int> e = stackalloc int[MostLines]; int n = Break(s, w - 4, e); t = new FormattedText[n]; int from = 0;
        for (int i = 0; i < n; i++) { t[i] = Raw(s[from..e[i]].Trim(), b); if (i == n - 1) { t[i].MaxTextWidth = w; t[i].MaxLineCount = 1; t[i].Trimming = TextTrimming.CharacterEllipsis; } from = e[i]; }
        return _names[k] = t;
    }
    /// <summary>One line, kept for the next time it's drawn: making text is the slow part of drawing a list.</summary>
    private FormattedText Text(string s, Brush b, double w, double size = 0, bool bold = false)
    {
        var k = (s, b, (int)(w * 4), (int)(size * 8) * 2 + (bold ? 1 : 0)); if (_texts.TryGetValue(k, out var f)) return f; if (_texts.Count > 5000) _texts.Clear();
        f = Raw(s, b, size, bold); f.MaxTextWidth = Math.Max(1, w); f.MaxLineCount = 1; f.Trimming = TextTrimming.CharacterEllipsis; return _texts[k] = f;
    }

    // ---- columns ----
    private static readonly Dictionary<string, double> Usual = new() { ["name"] = 380, ["folder"] = 170, ["date"] = 122, ["type"] = 104, ["size"] = 74, ["items"] = 56 };
    public static readonly (string key, string label)[] AllColumns = { ("date", "Date modified"), ("type", "Type"), ("size", "Size"), ("items", "Items") };
    private string Label(string k) => k switch { "name" => "Name", "folder" => "Folder", "date" => "Date modified", "type" => Tab?.Path == PathX.ThisPc ? "Space" : "Type", "items" => "Items", _ => "Size" };
    /// <summary>
    /// The columns as wide as they were made, with empty space after them. In a pane too narrow for them they're squeezed to
    /// fit; the list only scrolls sideways when a column was dragged past the edge of a pane this wide.
    /// </summary>
    private List<(string key, string label, double x, double w)> Columns()
    {
        double room = ActualWidth; var sp = Tab!.Spec; var keys = new List<string> { "name" }; if (sp.Flat) keys.Add("folder"); keys.AddRange(sp.Columns.Where(k => k != "items" || !sp.Flat && Tab.Path != PathX.ThisPc));
        var w = keys.ToDictionary(k => k, k => Math.Max(k == "name" ? 80 : 36, sp.Widths.GetValueOrDefault(k, Usual[k]))); double all = w.Values.Sum(); _sideMost = 0;
        if (all > room && sp.WideAt > 0 && room >= sp.WideAt - 2) _sideMost = Px(all - room);
        else if (all > room)
        {
            foreach (var k in new[] { "type", "items", "folder", "date", "size" }) { if (room - (all - w["name"]) >= 150 || !w.ContainsKey(k)) continue; all -= w[k]; w.Remove(k); keys.Remove(k); }
            w["name"] = Math.Max(60, Math.Min(w["name"], room - (all - w["name"])));
        }
        double at = -Math.Min(_side, _sideMost); var l = new List<(string, string, double, double)>(); foreach (var k in keys) { double cw = Px(w[k]); l.Add((k, Label(k), at, cw)); at += cw; } return l;
    }
    /// <summary>The column whose right edge is here.</summary>
    private string? Edge(Point p) { if (Tab?.Spec.View == ViewMode.List) { int c = (int)Math.Round((p.X - Left + Px(4)) / _cellW); return c >= 1 && c <= _cols && p.Y < Total - _offset && Math.Abs(p.X - Left + Px(4) - c * _cellW) < 4 ? "list" + c : null; } if (Tab?.Spec.View != ViewMode.Details) return null; foreach (var c in Columns()) if (Math.Abs(p.X - c.x - c.w) < 5) return c.key; return null; }
    internal void SetWidth(string k, double w)
    {
        if (k.StartsWith("list")) { Tab!.Spec.Widths["list"] = Math.Clamp(w, 90, Math.Max(90, ActualWidth - Edge_ * 2)); Layout_(); Offset = _offset; InvalidateVisual(); return; }
        var sp = Tab!.Spec; foreach (var c in Columns()) sp.Widths[c.key] = c.w; sp.Widths[k] = Math.Max(k == "name" ? 80 : 36, w);
        double all = Columns0(); sp.WideAt = all > ActualWidth + 1 ? ActualWidth : 0; Columns(); _side = Math.Min(_side, _sideMost); InvalidateVisual(); Scrolled?.Invoke();
    }
    private double Columns0() { var sp = Tab!.Spec; return new[] { "name" }.Concat(sp.Flat ? new[] { "folder" } : Array.Empty<string>()).Concat(sp.Columns).Sum(k => sp.Widths.GetValueOrDefault(k, Usual[k])); }
    /// <summary>As wide as the longest thing in it (a double click on its edge).</summary>
    private void FitColumn(string k)
    {
        double m = Text(Label(k), B("sec"), 900).Width + 24; foreach (var e in Items.Take(3000)) { string s = Cell(e, k); double x = 0; for (int c = 0; c < s.Length; c++) x += Adv(s, c); m = Math.Max(m, x + (k == "name" ? RowH + 18 : 22)); } SetWidth(k, Math.Min(m, 1400));
    }
    private string Cell(Entry e, string k) => k switch
    {
        "name" => Tab!.Shown(e), "folder" => Tab!.FolderOf(e), "date" => e.Modified.Year < 1980 ? "" : e.Modified.ToString("yyyy-MM-dd HH:mm"), "type" => Tab!.Path == PathX.ThisPc ? Tab.SpaceOf(e) : Kinds.Type(e),
        "items" => Tab!.ItemsOf(e) is var n && n >= 0 ? n.ToString("N0", CultureInfo.InvariantCulture) : "", _ => Tab!.SizeOf(e) is var z && z >= 0 ? Human.Size(z) : e.IsDir && Tab.Spec.Sizes && Tab.Path != PathX.ThisPc && Folders.Can(e.Path) ? "…" : "",
    };

    // ---- drawing ----
    private static Brush B(string k) => (Brush)Application.Current.Resources["c." + k];
    private static readonly Typeface IconFace = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private void Glyph(DrawingContext d, string g, Brush b, double size, double cx, double cy)
    {
        string k = $"{g}{size:0}{b.GetHashCode()}";
        if (!_glyphs.TryGetValue(k, out var f)) { if (_glyphs.Count > 200) _glyphs.Clear(); _glyphs[k] = f = new FormattedText(g, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, IconFace, size, b, _dpi); }
        d.DrawText(f, new Point(Px(cx - f.Width / 2), Px(cy - f.Height / 2)));
    }

    private List<(Entry, int)> _miss = new(); private readonly List<string> _dirs = new(); private List<Entry>? _seenItems; private string _seenKey = ""; private string[] _allDirs = Array.Empty<string>();
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight;
        d.DrawRectangle(B("pane"), null, new Rect(0, 0, w, h));
        if (Tab is null) return;
        var v = Tab.Spec.View; var cols = v == ViewMode.Details ? Columns() : null; _miss = new(); _dirs.Clear(); int first = -1, last = -1;
        d.PushClip(new RectangleGeometry(new Rect(0, HeadH, w, Math.Max(0, h - HeadH))));
        foreach (var g in _groups)
        {
            double y0 = Px(HeadH + g.Y - _offset);
            if (y0 > h || y0 + GroupH + Tall(g) < 0) continue;
            if (g.Title.Length > 0 && y0 > -GroupH)
            {
                var t = Text(g.Title, B("text"), w - 60, S + 1, true); d.DrawText(t, new Point(10, y0 + 9));
                d.DrawText(Text(g.Count.ToString("N0"), B("faint"), 80), new Point(18 + t.Width, y0 + 9));
                d.DrawRectangle(B("line"), null, new Rect(10, y0 + GroupH - 3, w - 20, One));
            }
            double top = HeadH + Top(g) - _offset; int r0 = Math.Max(0, RowAt(g, HeadH - top)), r1 = Math.Min(g.Rows - 1, RowAt(g, h - top));
            for (int i = r0 * _cols; i <= Math.Min(g.Count - 1, r1 * _cols + _cols - 1); i++) { if (first < 0) first = g.Start + i; last = g.Start + i; Draw(d, g.Start + i, v, cols); }
        }
        if (v == ViewMode.List && _edge is { } ek && int.TryParse(ek[4..], out int en)) d.DrawRectangle(B("line2"), null, new Rect(Px(Left + en * _cellW - 4), 0, One, h));
        if (_band is { } b && _bandFrom is { }) d.DrawRectangle(new SolidColorBrush(((SolidColorBrush)B("edge")).Color) { Opacity = 0.18 }, new Pen(B("edge"), 1), b);
        d.Pop();
        if (cols is not null) DrawHead(d, cols, w);
        if (_auto is { } a) { d.DrawEllipse(B("popup"), new Pen(B("line2"), 1), a, 13, 13); Glyph(d, "\uE8CB", B("sec"), 13, a.X, a.Y); }
        Loading(first, last, v);
    }
    /// <summary>Asks for what's on screen first (top to bottom), then the next screenful, then the rest of the folder.</summary>
    private void Loading(int first, int last, ViewMode v)
    {
        int px = v == ViewMode.Icons ? (int)(Tab!.Spec.IconSize * _dpi) : (int)(RowH * _dpi);
        if (Settings.I.Thumbnails)
        {
            if (last >= 0) for (int i = last + 1, n = Math.Min(Items.Count, last + 1 + (last - first + 1)); i < n; i++) { var e = Items[i]; if (!Thumbs.Wants(e, px)) continue; Thumbs.Peek(e, px, out bool ok); if (!ok) _miss.Add((e, px)); }
            Thumbs.See(this, _miss.ToArray()); if (!Tab!.Loading) Thumbs.Rest(this, Items, px);
        }
        if (Tab!.Path == PathX.ThisPc || !Folders.Can(Tab.Path)) { if (_seenItems is not null) { _seenItems = null; Folders.Leave(this); } return; }
        bool sizes = Tab.Spec.Sizes && (v == ViewMode.Details || Tab.Spec.Sort == "size"); string k = $"{first}|{last}|{sizes}|{Tab.Loading}"; if (ReferenceEquals(_seenItems, Items) && k == _seenKey) return;
        if (!ReferenceEquals(_seenItems, Items)) _allDirs = Items.Where(e => e.IsDir && !e.IsLink).Select(e => e.Path).ToArray(); _seenItems = Items; _seenKey = k; Folders.See(this, _dirs.ToArray(), _allDirs, sizes);
    }
    private void DrawHead(DrawingContext d, List<(string key, string label, double x, double w)> cols, double w)
    {
        d.DrawRectangle(B("bars"), null, new Rect(0, 0, w, HeadH - One)); d.DrawRectangle(B("line"), null, new Rect(0, HeadH - One, w, One));
        foreach (var c in cols)
        {
            bool on = Tab!.Spec.Sort == c.key; if (_headDrag == c.key && _headMoved) d.DrawRectangle(B("hover"), null, new Rect(c.x, 0, c.w, HeadH - One));
            d.PushClip(new RectangleGeometry(new Rect(c.x, 0, Math.Max(0, c.w), HeadH))); var t = Text(c.label, B(on ? "text" : "sec"), Math.Max(8, c.w - 22)); double x = c.x + (c.key == "name" ? RowH + 8 : 8); d.DrawText(t, new Point(Px(x), Px((HeadH - t.Height) / 2)));
            if (on) Glyph(d, Tab.Spec.Desc ? "\uE70D" : "\uE70E", B("sec"), 8, x + t.Width + 10, HeadH / 2); d.Pop();
            d.DrawRectangle(B("line2"), null, new Rect(c.x + c.w - One, Px(4), One, HeadH - Px(9)));
        }
        if (_headMoved && _headDrag is not null) d.DrawRectangle(B("edge"), null, new Rect(DropX(cols), 0, 2, HeadH));
    }

    private void Draw(DrawingContext d, int i, ViewMode v, List<(string key, string label, double x, double w)>? cols)
    {
        var e = Items[i]; var r = RectOf(i); bool sel = Tab!.Selected.Contains(e.Path), focus = i == Tab.Focus && IsActivePane && IsKeyboardFocusWithin, pc = Tab.Path == PathX.ThisPc;
        var box = BoxOf(i);
        double rad = v == ViewMode.Icons ? Themes.Current.Corners : Math.Min(2, Themes.Current.Corners);
        if (sel) { if (!IsActivePane) d.PushOpacity(0.6); d.DrawRoundedRectangle(B("select"), null, box, rad, rad); if (!IsActivePane) d.Pop(); }
        else if (i == _hover) d.DrawRoundedRectangle(B("hover"), null, box, rad, rad);
        if (i == _drop) d.DrawRoundedRectangle(null, new Pen(B("edge"), 2), Rect.Inflate(box, -1, -1), rad, rad);
        else if (focus) d.DrawRoundedRectangle(null, new Pen(B(sel ? "edge" : "line2"), One), Rect.Inflate(box, -One / 2, -One / 2), rad, rad);
        bool dim = Tab.IsCut(e.Path) || e.Hidden; if (dim) d.PushOpacity(0.5);
        string kind = Kinds.Kind(e), shown = Tab.Shown(e); double scale = Themes.Current.IconScale; if (e.IsDir && !pc) _dirs.Add(e.Path);
        if (Tab.Marks is not null && Tab.Marks.TryGetValue(e.Path, out var mark) && mark != Mark.Same)
            d.DrawRoundedRectangle(B(mark switch { Mark.OnlyHere => "good", Mark.Newer => "accent", Mark.Older => "faint", _ => "warn" }), null, new Rect(box.X, box.Y + 3, 3, Math.Max(1, box.Height - 6)), 1.5, 1.5);
        ImageSource? img = null; bool sharp = true; int px = v == ViewMode.Icons ? (int)(Tab.Spec.IconSize * _dpi) : (int)(RowH * _dpi); bool pic = Thumbs.Wants(e, px) && (Settings.I.Thumbnails || e.IsDir);
        if (pic) { img = Thumbs.Peek(e, px, out sharp); if (!sharp) _miss.Add((e, px)); }

        if (v == ViewMode.Icons)
        {
            double size = Px(Tab.Spec.IconSize), bottom = PicBottom(i), high = bottom - r.Y - Px(Pad); var area = new Rect(Px(box.X + (box.Width - size) / 2), bottom - high, size, high); Rect at = area;
            if (img is not null) at = Picture(d, img, area, e.IsDir || !sharp, true);
            else if (!pc && FileArt.Draw(d, e, new Rect(area.X, bottom - size, size, size), true, !e.IsDir || Full(e))) { }
            else Glyph(d, Kinds.GlyphOf(e), B(pc ? "document" : kind), size * 0.74, area.X + size / 2, area.Bottom - size * 0.42);
            if (img is not null && Papers.IsCover(e.Ext) && size >= 90) FileArt.Tag(d, e.Ext, at, size);
            if (img is not null && kind == "video") { double q = Math.Clamp(size * 0.09, 7, 14); var c = new Point(area.Right - q - 4, area.Bottom - q - 4); d.DrawEllipse(Shade, null, c, q, q); Glyph(d, "\uE768", Brushes.White, q, c.X + 1, c.Y); }
            double y = Px(bottom + Pad); foreach (var t in NameLines(shown, B("text"), box.Width)) { double x = t.MaxTextWidth > 0 ? Math.Min(t.Width, box.Width) : t.Width; d.DrawText(t, new Point(Px(box.X + (box.Width - x) / 2), y)); y += LineH; }
        }
        else
        {
            double cy = r.Y + r.Height / 2, isz = Px(Math.Min(r.Height - 3, 17 * scale)), left = cols is null ? r.X : cols[0].x, ix = left + 6 + isz / 2;
            if (img is not null) Picture(d, img, new Rect(Px(ix - isz / 2), Px(cy - isz / 2), isz, isz), e.IsDir || !sharp, false);
            else if (!pc && FileArt.Draw(d, e, new Rect(ix - isz / 2, cy - isz / 2, isz, isz), false, !e.IsDir || Full(e))) { }
            else Glyph(d, Kinds.GlyphOf(e), B(pc ? "document" : kind), Math.Min(r.Height - 6, 15 * scale), ix, cy);
            double tx = isz + 14;
            if (cols is null) { var t = Text(shown, B("text"), Math.Max(8, box.Width - tx - 6)); d.DrawText(t, new Point(Px(left + tx), Px(cy - t.Height / 2))); }
            else foreach (var c in cols)
            {
                string s = Cell(e, c.key); if (s.Length == 0 || c.x > ActualWidth || c.x + c.w < 0) continue; bool right = c.key is "size" or "items"; double x = c.key == "name" ? c.x + tx : c.x + 8, cw = c.key == "name" ? c.w - tx - 6 : c.w - 16; if (cw < 6) continue;
                var t = Text(s, B(c.key == "name" ? "text" : "sec"), cw); d.DrawText(t, new Point(Px(right ? c.x + c.w - 10 - t.Width : x), Px(cy - t.Height / 2)));
            }
        }
        if (dim) d.Pop();
    }
    private static readonly Brush Shade = Frozen(Color.FromArgb(170, 0, 0, 0)); private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static bool Full(Entry e) => Folders.Of(e.Path) is not { Items: 0 };
    private Rect Picture(DrawingContext d, ImageSource img, Rect a, bool grow, bool bottom)
    {
        double k = Math.Min(a.Width / img.Width, a.Height / img.Height); if (!grow && bottom) k = Math.Min(k, Math.Max(One, 48 / Math.Max(img.Width, img.Height))); // a tiny picture isn't blown up
        double w = Math.Max(One, Px(img.Width * k)), h = Math.Max(One, Px(img.Height * k)); var to = new Rect(Px(a.X + (a.Width - w) / 2), bottom ? a.Bottom - h : Px(a.Y + (a.Height - h) / 2), w, h); d.DrawImage(img, to); return to;
    }

    // ---- resting on something shows what it is ----
    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse }; private readonly DispatcherTimer _tipTimer = new() { Interval = TimeSpan.FromMilliseconds(500) }; private Entry? _tipFor;
    private void HideTip() { _tipTimer.Stop(); _tipFor = null; if (_tip.IsOpen) _tip.IsOpen = false; }
    private async void ShowTip()
    {
        if (_hover < 0 || _hover >= Items.Count || !IsMouseOver || _press is not null || _auto is not null || Mouse.LeftButton == MouseButtonState.Pressed) return; var e = _tipFor = Items[_hover]; if (Tab!.Path == PathX.ThisPc) { _tipFor = null; return; }
        if (e.IsDir) Folders.Ask(e.Path); FillTip(); _tip.PlacementTarget = this; _tip.IsOpen = true; if (e.IsDir || Facts.Of(e) is not null) return; await Facts.Read(e); if (_tipFor == e) FillTip();
    }
    private void FillTip() { if (_tipFor is { } e) _tip.Content = new TextBlock { Text = Facts.Say(e, Facts.Of(e), Tab?.Spec.Flat == true ? Tab.FolderOf(e) : ""), TextWrapping = TextWrapping.Wrap, LineHeight = 18 }; }

    // ---- the mouse ----
    private Point? _press, _bandFrom; private Rect? _band; private int _pressed = -1; private HashSet<string> _bandBase = new(); private bool _dragged;
    private Point? _auto; private Point _autoAt; private bool _autoMoved; private int _autoItem = -1; private string? _resize; private double _resizeFrom; private string? _headDrag; private double _headFrom, _headAt; private bool _headMoved; private int _wheel; private string? _edge;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus(); HideTip(); var p = e.GetPosition(this); int i = At(p);
        if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2 || Tab is null) return;
        if (e.ChangedButton == MouseButton.Middle)
        {
            _auto = _autoAt = p; _autoMoved = false; _autoItem = i; CaptureMouse(); CompositionTarget.Rendering += AutoScroll; Cursor = Cursors.ScrollNS; InvalidateVisual(); e.Handled = true; return;
        }
        if (p.Y < HeadH) { if (e.ChangedButton == MouseButton.Left) HeaderDown(p, e.ClickCount); e.Handled = true; return; }
        if (e.ChangedButton == MouseButton.Left && Tab.Spec.View == ViewMode.List && Edge(p) is { } le) { if (e.ClickCount == 2) { Tab.Spec.Widths.Remove("list"); Refresh(); } else { _resize = le; CaptureMouse(); } e.Handled = true; return; }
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
        else if (ctrl) { if (!Tab.Selected.Remove(Items[i].Path)) Tab.Selected.Add(Items[i].Path); Tab.Focus = Tab.Anchor = i; _ranged = null; Changed(); }
        else if (!Tab.Selected.Contains(Items[i].Path)) Pick(i);
        CaptureMouse(); e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_auto is { } a) { _autoAt = p; if (Math.Abs(p.Y - a.Y) > 6) _autoMoved = true; return; }
        if (_resize is { } rl && rl.StartsWith("list")) { SetWidth(rl, (p.X - Left + Px(4)) / int.Parse(rl[4..])); return; }
        if (_resize is { } rk) { SetWidth(rk, p.X - _resizeFrom); return; }
        if (_headDrag is not null) { if (!_headMoved && Math.Abs(p.X - _headFrom) < 7) return; if (_headDrag is "name" or "folder") return; _headMoved = true; _headAt = p.X; InvalidateVisual(); return; }
        if (_press is { } s && e.LeftButton == MouseButtonState.Pressed)
        {
            if (_bandFrom is { } f) { Band(p, f); return; }
            if (!_dragged && (Math.Abs(p.X - s.X) > 5 || Math.Abs(p.Y - s.Y) > 5)) { _dragged = true; _press = null; ReleaseMouseCapture(); DragOut(); }
            return;
        }
        int h = At(p); if (h != _hover) { _hover = h; InvalidateVisual(); HideTip(); if (h >= 0) _tipTimer.Start(); }
        string? edge = p.Y < HeadH || Tab?.Spec.View == ViewMode.List ? Edge(p) : null; Cursor = edge is not null ? Cursors.SizeWE : null; if (Tab?.Spec.View != ViewMode.List) edge = null; if (edge != _edge) { _edge = edge; InvalidateVisual(); }
    }
    private void Band(Point p, Point from)
    {
        if (p.Y < HeadH + 10) Offset -= 24; else if (p.Y > ActualHeight - 10) Offset += 24;
        var a = new Point(from.X, from.Y - _offset); _band = new Rect(a, p); var now = new HashSet<string>(_bandBase);
        // only the rows the rectangle crosses are looked at
        double y0 = _band.Value.Top - HeadH + _offset, y1 = _band.Value.Bottom - HeadH + _offset;
        foreach (var g in _groups)
        {
            double t = Top(g); int r0 = Math.Max(0, RowAt(g, y0 - t)), r1 = Math.Min(g.Rows - 1, RowAt(g, y1 - t));
            for (int k = r0 * _cols; k <= Math.Min(g.Count - 1, r1 * _cols + _cols - 1) && r1 >= 0; k++) if (_band.Value.IntersectsWith(BoxOf(g.Start + k))) now.Add(Items[g.Start + k].Path);
        }
        Tab!.Selected = now; Changed();
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle && _auto is not null) { int it = _autoItem; bool moved = _autoMoved; EndAuto(); if (!moved && it >= 0 && it < Items.Count && Items[it].IsDir) OpenedInNewTab?.Invoke(Items[it]); e.Handled = true; return; }
        if (e.ChangedButton == MouseButton.Right) { if (p.Y < HeadH) HeadMenuAsked?.Invoke(); else MenuAsked?.Invoke(p); e.Handled = true; return; }
        if (e.ChangedButton != MouseButton.Left) return;
        if (_resize is not null) { _resize = null; ReleaseMouseCapture(); return; }
        if (_headDrag is { } hk) { bool moved = _headMoved; _headDrag = null; _headMoved = false; ReleaseMouseCapture(); if (moved) MoveColumn(hk); else SortAsked?.Invoke(hk); InvalidateVisual(); return; }
        // a plain click on one of several selected files leaves just that one
        if (_press is not null && !_dragged && _bandFrom is null && _pressed >= 0 && _pressed < Items.Count && Keyboard.Modifiers == ModifierKeys.None && Tab!.Selected.Count > 1) Pick(_pressed);
        _press = _bandFrom = null; _band = null; ReleaseMouseCapture(); InvalidateVisual();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_auto is not null) EndAuto(); _bandFrom = null; _band = null; _resize = null; _headDrag = null; _headMoved = false; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { HideTip(); if (_hover >= 0 || _edge is not null) { _hover = -1; _edge = null; InvalidateVisual(); } }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true; HideTip();
        // every notch is one step; a wheel or touchpad that sends parts of a notch adds up to one
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { if (Math.Sign(e.Delta) != Math.Sign(_wheel)) _wheel = 0; _wheel += e.Delta; while (Math.Abs(_wheel) >= 120) { int by = Math.Sign(_wheel); _wheel -= by * 120; SizeAsked?.Invoke(by); } return; }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && _sideMost > 0) { Side -= e.Delta / 2.0; return; }
        Offset -= e.Delta / 120.0 * Math.Max(RowH * 3, Tab?.Spec.View == ViewMode.Icons ? Math.Min(_cellH * 0.6, Page * 0.6) : 0);
    }
    /// <summary>Middle button held: the further the mouse is from where it went down, the faster it scrolls.</summary>
    private void AutoScroll(object? s, EventArgs e)
    {
        if (_auto is not { } a) return;
        double d = _autoAt.Y - a.Y; if (Math.Abs(d) < 6) return;
        Offset += Math.Sign(d) * Math.Max(One, Math.Pow(Math.Abs(d) - 6, 1.45) / 14);
    }
    private void EndAuto() { _auto = null; CompositionTarget.Rendering -= AutoScroll; Cursor = null; ReleaseMouseCapture(); InvalidateVisual(); }

    private void HeaderDown(Point p, int clicks)
    {
        if (Edge(p) is { } k) { if (clicks == 2) { FitColumn(k); return; } var c = Columns().First(c => c.key == k); _resize = k; _resizeFrom = p.X - c.w; CaptureMouse(); return; }
        foreach (var c in Columns()) if (p.X >= c.x && p.X < c.x + c.w) { _headDrag = c.key; _headFrom = _headAt = p.X; _headMoved = false; CaptureMouse(); }
    }
    private double DropX(List<(string key, string label, double x, double w)> cols) { double best = cols[0].x + cols[0].w; foreach (var c in cols) if (c.key != "name" && _headAt > c.x + c.w / 2) best = c.x + c.w; return best - 1; }
    private void MoveColumn(string k)
    {
        var cols = Columns(); var order = Tab!.Spec.Columns; var before = cols.Where(c => c.key is not ("name" or "folder") && c.key != k && _headAt <= c.x + c.w / 2).Select(c => c.key).FirstOrDefault();
        order.Remove(k); int at = before is null ? order.Count : order.IndexOf(before); order.Insert(at < 0 ? order.Count : at, k); InvalidateVisual();
    }

    // ---- choosing ----
    private void Changed() { HideTip(); SelectionChanged?.Invoke(); InvalidateVisual(); }
    public void Pick(int i) { if (Tab is null || i < 0 || i >= Items.Count) return; Tab.Selected = new() { Items[i].Path }; Tab.Focus = Tab.Anchor = i; Changed(); }
    private void Range(int i, bool add)
    {
        // with Ctrl, what was selected before stays, and only the stretch from the last one chosen follows along
        if (add && !ReferenceEquals(Tab!.Selected, _ranged)) _kept = new(Tab.Selected); int a = Math.Clamp(Tab!.Anchor, 0, Items.Count - 1); var s = add ? new HashSet<string>(_kept) : new();
        for (int k = Math.Min(a, i); k <= Math.Max(a, i); k++) s.Add(Items[k].Path);
        Tab.Selected = s; _ranged = add ? s : null; Tab.Focus = i; Changed();
    }
    private HashSet<string>? _ranged; private HashSet<string> _kept = new();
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
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && n > 0) { if (!Tab.Selected.Remove(Items[f].Path)) Tab.Selected.Add(Items[f].Path); Tab.Focus = Tab.Anchor = f; _ranged = null; Changed(); } else PreviewAsked?.Invoke();
                e.Handled = true; return;
            default: return;
        }
        e.Handled = true; if (n == 0) return;
        if (Tab.Selected.Count == 0 && Tab.Focus <= 0 && e.Key is Key.Down or Key.Right && Tab.Selected.Count == 0) to = 0;
        to = Math.Clamp(to, 0, n - 1);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Range(to, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)); else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Tab.Focus = to; InvalidateVisual(); } else Pick(to);
        BringIntoView(to);
    }
    /// <summary>Where an arrow key leads from here, for the preview.</summary>
    public int Beside(Key k) { int f = Math.Clamp(Tab!.Focus, 0, Math.Max(0, Items.Count - 1)); return Math.Clamp(k switch { Key.Down => Down(f, _cols), Key.Up => Down(f, -_cols), Key.Right => f + 1, _ => f - 1 }, 0, Math.Max(0, Items.Count - 1)); }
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

/// <summary>A folder drawn in one colour, in the shape File Explorer uses: a tab behind, paper if there's something in it, and a front.</summary>
internal static class FolderArt
{
    public static readonly Color Yellow = Color.FromRgb(0xFF, 0xC9, 0x3C);
    private static readonly Geometry Back = G("M0,8 C0,3 3,0 8,0 L34,0 C37,0 39,1 41,3 L48,11 L92,11 C97,11 100,14 100,19 L100,60 L0,60 Z"), Paper = G("M4,20 C4,17 6,15 9,15 L91,15 C94,15 96,17 96,20 L96,50 L4,50 Z"), Front = G("M0,27 C0,23 3,20 7,20 L93,20 C97,20 100,23 100,27 L100,73 C100,77 97,80 93,80 L7,80 C3,80 0,77 0,73 Z"), EmptyFront = G("M0,22 L36,22 C39,22 41,21 43,19 L46,17 C48,15 50,14 53,14 L93,14 C97,14 100,17 100,21 L100,73 C100,77 97,80 93,80 L7,80 C3,80 0,77 0,73 Z");
    private static Geometry G(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }
    private static readonly Dictionary<Color, (Brush back, Brush front)> Paint = new(); private static readonly Brush Sheet = new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xF8));
    private static readonly Brush Tape = F(0x4A, 0x50, 0x5C), Tooth = F(0xE6, 0xEA, 0xF0), Pull = F(0xF7, 0xF9, 0xFC); private static readonly Pen Rim = new(Tape, 2); private static Brush F(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    /// <summary>The zip down the front of an archive's folder.</summary>
    private static void Zip(DrawingContext d, bool small)
    {
        if (small) { d.DrawRectangle(Tape, null, new Rect(60, 14, 20, 66)); for (int y = 14; y < 80; y += 22) d.DrawRectangle(Tooth, null, new Rect(60, y, 20, 11)); return; }
        d.DrawRectangle(Tape, null, new Rect(63, 14, 14, 66)); for (int i = 0; 16 + i * 5 < 79; i++) d.DrawRectangle(Tooth, null, new Rect(i % 2 == 0 ? 65 : 69.5, 16 + i * 5, 5.5, 3)); d.DrawRoundedRectangle(Pull, Rim, new Rect(63.5, 36, 13, 20), 3, 3); d.DrawRoundedRectangle(Tape, null, new Rect(67.5, 46, 5, 6.5), 1.5, 1.5);
    }
    public static void Draw(DrawingContext d, Rect r, bool full, Color c, bool zip = false)
    {
        if (!Paint.TryGetValue(c, out var p)) { var f = new LinearGradientBrush(Themes.Mix(c, Colors.White, 0.5), c, 50); f.Freeze(); var b = new SolidColorBrush(c == Yellow ? Themes.Mix(c, Color.FromRgb(255, 150, 0), 0.45) : Themes.Mix(c, Colors.Black, 0.28)); b.Freeze(); if (Paint.Count > 40) Paint.Clear(); Paint[c] = p = (b, f); }
        d.PushTransform(new MatrixTransform(r.Width / 100, 0, 0, r.Height / 80, r.X, r.Y)); d.DrawGeometry(p.back, null, Back); if (full) { d.DrawGeometry(Sheet, null, Paper); d.DrawGeometry(p.front, null, Front); } else d.DrawGeometry(p.front, null, EmptyFront); if (zip) Zip(d, r.Height < 30); d.Pop();
    }
}

/// <summary>A small folder for the sidebar, in the same shape and colour as in the list.</summary>
internal sealed class FolderMark : FrameworkElement
{
    protected override void OnRender(DrawingContext d) => FolderArt.Draw(d, new Rect(0, 0, ActualWidth, ActualHeight), false, Themes.Current.WindowsFolders ? FolderArt.Yellow : ((SolidColorBrush)Application.Current.Resources["c.folder"]).Color);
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
