using Orbit.App.Platform;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Orbit.Core;

namespace Orbit.App.UI;

/// <summary>One pane: its tabs, where it is, the files, and a line of totals.</summary>
public sealed class PaneView : Border
{
    private readonly MainWindow _w;
    public List<Tab> Tabs { get; } = new();
    public int ActiveTab { get; private set; }
    public Tab Tab => Tabs[ActiveTab];
    public FileView View { get; } = new();
    private readonly DockPanel _head = new() { Height = 32, LastChildFill = true }, _pathRow = new() { Height = 32 };
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal }, _crumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _corner = new() { VerticalAlignment = VerticalAlignment.Top, BorderThickness = new(0, 0, 0, 1) };
    private readonly ScrollBar _bar = new() { Orientation = Orientation.Vertical }, _side = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    private readonly TextBox _edit = new() { Visibility = Visibility.Collapsed, Height = 26 }, _filter = new() { Width = 130, Height = 24, ToolTip = "Show only names with this in them (Ctrl+F). * and ? work too." };
    private readonly TextBlock _filterHint = Ui.Text("Filter", "faint", small: true), _count = Ui.Text("", "sec", small: true), _free = Ui.Text("", "faint", small: true), _msg = Ui.Text("", "sec", wrap: true);
    private readonly StackPanel _empty; private readonly Button _retry; private readonly Border _top = new() { Height = 2 }; private readonly Canvas _over = new() { ClipToBounds = true };
    private readonly Border _marks = new() { Visibility = Visibility.Collapsed, Padding = new(8, 3, 8, 3) }; private readonly Button _close;
    private readonly List<(string path, int order)> _closed = new();
    public int Number { get; set; } = 1;
    private readonly Button _showBar; public bool BarButton { set => _showBar.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    public PaneView(MainWindow w, PaneSpec spec)
    {
        _w = w; this.Res(BackgroundProperty, "c.pane");
        foreach (var t in spec.Tabs.Count > 0 ? spec.Tabs : new() { Settings.I.SpecFor(PathX.ThisPc) }) AddTab(t.Copy(), false);
        ActiveTab = Math.Clamp(spec.Active, 0, Tabs.Count - 1);

        var g = new Grid(); for (int i = 0; i < 6; i++) g.RowDefinitions.Add(new() { Height = i == 4 ? new(1, GridUnitType.Star) : GridLength.Auto });
        var hb = new Border { Child = _head }.Res(BackgroundProperty, "c.bars"); _close = Ui.Icon("\uE8BB", () => _w.ClosePane(this), "Close this pane (Ctrl+Shift+W)"); _close.FontSize = 9; _close.Width = 28; _close.Height = 26;
        _showBar = Ui.Icon("\uE8A0", () => _w.ToggleSidebar(), "Show the left bar (Ctrl+B)"); _showBar.Width = 30; _showBar.Height = 26; _showBar.Focusable = false; _showBar.Visibility = Visibility.Collapsed; _head.Children.Add(_showBar.M(4, 3, 2, 3).Dock(Dock.Left)); _head.Children.Add(_close.Dock(Dock.Right)); var plus = Ui.Icon("\uE710", () => { AddTab(Settings.I.SpecFor(PathX.ThisPc)); }, "New tab (Ctrl+T)"); plus.FontSize = 10; plus.Width = 26; plus.Height = 26;
        var strip = new ScrollViewer { Content = Ui.Row(_tabs, plus), HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        strip.PreviewMouseWheel += (_, e) => { strip.ScrollToHorizontalOffset(strip.HorizontalOffset - e.Delta / 2.0); e.Handled = true; }; _head.Children.Add(strip);
        g.Children.Add(_top); g.Children.Add(hb.At(1));

        var pb = new Border { Child = _pathRow, BorderThickness = new(0, 0, 0, 1), Padding = new(6, 0, 6, 0) }.Res(BackgroundProperty, "c.pane").Res(BorderBrushProperty, "c.line");
        var fg = new Grid { VerticalAlignment = VerticalAlignment.Center }; fg.Children.Add(_filter); _filterHint.IsHitTestVisible = false; fg.Children.Add(_filterHint.M(9)); _pathRow.Children.Add(fg.Dock(Dock.Right));
        var cg = new Grid { Background = Brushes.Transparent, ClipToBounds = true }; cg.Children.Add(_crumbs); cg.Children.Add(_edit); _pathRow.Children.Add(cg);
        cg.MouseLeftButtonDown += (_, e) => { Activate(); EditPath(); e.Handled = true; };
        g.Children.Add(pb.At(2)); _marks.Res(BackgroundProperty, "c.bars"); g.Children.Add(_marks.At(3));

        var body = new Grid(); body.ColumnDefinitions.Add(new()); body.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); body.RowDefinitions.Add(new()); body.RowDefinitions.Add(new() { Height = GridLength.Auto }); body.Children.Add(_side.At(1)); body.Children.Add(View); body.Children.Add(_corner.At(0, 1)); body.Children.Add(_bar.At(0, 1)); body.Children.Add(_over);
        _retry = Ui.Btn("Try again", () => Tab.Load()); _empty = Ui.Col(_msg, _retry.M(0, 12)); _empty.HorizontalAlignment = HorizontalAlignment.Center; _empty.VerticalAlignment = VerticalAlignment.Center; _empty.MaxWidth = 360; _msg.TextAlignment = TextAlignment.Center; _retry.HorizontalAlignment = HorizontalAlignment.Center;
        body.Children.Add(_empty); g.Children.Add(body.At(4));
        var foot = new DockPanel { Height = 24, Margin = new(10, 0, 10, 0) }; foot.Children.Add(_free.Dock(Dock.Right)); foot.Children.Add(_count);
        g.Children.Add(new Border { Child = foot, BorderThickness = new(0, 1, 0, 0) }.Res(BorderBrushProperty, "c.line").At(5)); Child = g;

        PreviewMouseDown += (_, _) => Activate(); GotKeyboardFocus += (_, _) => Activate();
        _corner.Res(BackgroundProperty, "c.bars").Res(BorderBrushProperty, "c.line"); View.Scrolled += () => { _corner.Height = View.HeadH; _corner.Visibility = View.HeadH > 0 ? Visibility.Visible : Visibility.Collapsed; _bar.Margin = new(0, View.HeadH, 0, 0); _bar.Maximum = Math.Max(0, View.Total - View.Page); _bar.ViewportSize = View.Page; _bar.LargeChange = View.Page; _bar.SmallChange = 60; if (Math.Abs(_bar.Value - View.Offset) > 0.5) _bar.Value = View.Offset; _bar.Visibility = View.Total > View.Page + 1 ? Visibility.Visible : Visibility.Hidden; _side.Maximum = View.SideMost; _side.ViewportSize = _side.LargeChange = Math.Max(1, View.ActualWidth); _side.SmallChange = 40; if (Math.Abs(_side.Value - View.Side) > 0.5) _side.Value = View.Side; _side.Visibility = View.SideMost > 0.5 ? Visibility.Visible : Visibility.Collapsed; if (_rename is not null) EndRename(false); };
        _bar.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - View.Offset) > 0.5) View.Offset = e.NewValue; };
        _side.ValueChanged += (_, e) => View.Side = e.NewValue; View.HeadMenuAsked += HeadMenu;
        View.Opened += e => _w.Open(this, e); View.OpenedInNewTab += e => AddTab(Spec(e.Path), false); View.SelectionChanged += Selection; View.MenuAsked += p => _w.FileMenu(this);
        View.SortAsked += k => { if (Tab.Spec.Sort == k) Tab.Spec.Desc = !Tab.Spec.Desc; else { Tab.Spec.Sort = k; Tab.Spec.Desc = k is "date" or "size" or "items"; } Tab.Resort(); };
        View.Dropped += (f, what, move) => _w.Transfer(what, f, move); View.PreviewAsked += () => _w.QuickLook(this);
        View.SizeAsked += Bigger;
        _filter.TextChanged += (_, _) => { _filterHint.Visibility = _filter.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; if (_filter.Text.Trim() != Tab.Filter) { Tab.SetFilter(_filter.Text); View.Offset = 0; } };
        _filter.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { _filter.Text = ""; View.Focus(); e.Handled = true; } else if (e.Key is Key.Enter or Key.Down) { View.Focus(); if (Tab.Items.Count > 0 && Tab.Selected.Count == 0) View.Pick(0); e.Handled = true; } };
        _edit.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { EndEdit(); e.Handled = true; } else if (e.Key == Key.Enter) { string p = Environment.ExpandEnvironmentVariables(_edit.Text.Trim().Trim('"')); EndEdit(); _w.GoTo(this, p); e.Handled = true; } };
        _edit.LostKeyboardFocus += (_, _) => EndEdit();
        Clips.Changed += View.InvalidateVisual; ShowTab();
    }

    public PaneSpec ToSpec() => new() { Tabs = Tabs.Select(t => t.Spec.Copy()).ToList(), Active = ActiveTab };
    private static TabSpec Spec(string path) => Settings.I.SpecFor(path);

    // ---- tabs ----
    public void AddTab(TabSpec s, bool show = true)
    {
        var t = new Tab(s); t.Changed += () => { if (Tabs.IndexOf(t) == ActiveTab) Update(); else Strip(); };
        Tabs.Add(t); if (show) { ActiveTab = Tabs.Count - 1; ShowTab(); } else if (_top.Parent is not null) Strip();
    }
    public void CloseTab(int i = -1)
    {
        if (i < 0) i = ActiveTab; if (Tabs.Count == 1) { if (_w.Panes.Count > 1) _w.ClosePane(this); return; }
        _closed.Add((Tabs[i].Path, i)); Tabs[i].Close(); Tabs.RemoveAt(i); if (ActiveTab > i || ActiveTab >= Tabs.Count) ActiveTab--; ShowTab();
    }
    public void ReopenTab() { if (_closed.Count == 0) return; var c = _closed[^1]; _closed.RemoveAt(_closed.Count - 1); AddTab(Spec(c.path)); }
    public void NextTab(int by) { ActiveTab = (ActiveTab + by + Tabs.Count) % Tabs.Count; ShowTab(); }
    private void ShowTab()
    {
        if (Tab.AllCount == 0 && !Tab.Loading && Tab.Problem is null) Tab.Load();
        _filter.Text = Tab.Filter; View.Show(Tab); Update(); if (IsKeyboardFocusWithin) View.Focus(); _w.TabChanged(this);
    }
    private void Strip()
    {
        _tabs.Children.Clear();
        for (int i = 0; i < Tabs.Count; i++)
        {
            int k = i; bool on = i == ActiveTab; var x = Ui.Icon("\uE8BB", () => CloseTab(k), "Close tab (Ctrl+W)"); x.FontSize = 8; x.Width = x.Height = 18; x.Visibility = Tabs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            var t = Ui.Text(Tabs[i].Title, on ? "text" : "sec", small: true); t.MaxWidth = 150;
            var b = new Border { Child = Ui.Row(t, x.M(5)), Padding = new(10, 0, Tabs.Count > 1 ? 4 : 10, 0), Height = 26, Margin = new(3, 3, 0, 3), ToolTip = Shown(Tabs[i].Path), Background = Brushes.Transparent, AllowDrop = true }.Res(CornerRadiusProperty, "r.control");
            if (on) b.Res(BackgroundProperty, "c.pane");
            b.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(k); else if (e.ChangedButton == MouseButton.Left && k != ActiveTab) { ActiveTab = k; ShowTab(); } };
            b.DragEnter += (_, _) => { if (k != ActiveTab) { ActiveTab = k; ShowTab(); } }; _tabs.Children.Add(b);
        }
    }

    // ---- what's shown ----
    public static string Shown(string p) => PathX.IsRemote(p) ? (Tab.DriveName(PathX.Root(p)) + " › " + PathX.Rest(p).Replace("/", " › ")).TrimEnd(' ', '›') : p == PathX.ThisPc ? "This PC" : p;
    private string _crumbPath = "?";
    public void Update()
    {
        Strip(); if (_crumbPath != Tab.Path) { _crumbPath = Tab.Path; Crumbs(); _filter.Text = Tab.Filter; }
        View.Refresh(); if (Tab.Wanted >= 0) { View.BringIntoView(Tab.Wanted); Tab.Wanted = -1; } else if (View.Offset != Tab.Offset) View.Offset = Tab.Offset;
        bool none = Tab.Items.Count == 0; _empty.Visibility = none && (Tab.Problem is not null || !Tab.Loading || PathX.IsRemote(Tab.Path)) ? Visibility.Visible : Visibility.Collapsed;
        _msg.Text = Tab.Problem ?? (Tab.Loading ? "Reading the phone…" : Tab.Filter.Length > 0 ? $"Nothing here has \"{Tab.Filter}\" in its name." : Tab.Path == PathX.ThisPc ? "" : "This folder is empty."); _retry.Visibility = Tab.Problem is null ? Visibility.Collapsed : Visibility.Visible;
        Selection(); Marks(); _w.TabChanged(this);
    }
    private void Selection()
    {
        var sel = Tab.SelectedEntries(); int n = Tab.Items.Count; long size = sel.Sum(e => Math.Max(0, Tab.SizeOf(e))); if (Tab.Spec.Sizes && Tab.Path != PathX.ThisPc) foreach (var e in sel.Where(e => e.IsDir && Tab.SizeOf(e) < 0).Take(3).Reverse()) Platform.Folders.Ask(e.Path);
        _count.Text = (Tab.Loading ? "Reading… " : "") + (Tab.Filter.Length > 0 ? $"{n:N0} of {Human.Count(Tab.AllCount, "item")}" : Human.Count(n, "item")) + (sel.Count > 0 ? $"   ·   {sel.Count:N0} selected" + (size > 0 ? ", " + Human.Size(size) : "") : "") + (Tab.Spec.Flat ? "   ·   flat view" : "");
        // one file on its own: everything that resting the mouse on it would say
        if (sel.Count == 1 && Tab.Path != PathX.ThisPc) { var one = sel[0]; string left = (Tab.Loading ? "Reading… " : "") + (Tab.Filter.Length > 0 ? $"{n:N0} of {Human.Count(Tab.AllCount, "item")}" : Human.Count(n, "item")); _facts = one; void Fill() => _count.Text = left + "   ·   1 selected:   " + Facts.Line(one, Facts.Of(one), size) + (Tab.Spec.Flat ? "   ·   flat view" : ""); Fill(); if (!one.IsDir && Facts.Of(one) is null) More(one, Fill); } else _facts = null;
        _w.SelectionChanged(this);
    }
    private Entry? _facts;
    /// <summary>Read only once a file stays selected, so going through a folder with the arrow keys doesn't read every one.</summary>
    private async void More(Entry e, Action fill) { await Task.Delay(90); if (_facts != e) return; await Facts.Read(e); if (_facts == e) fill(); }
    public void SetFree(string s) => _free.Text = s;
    private void Crumbs()
    {
        _crumbs.Children.Clear(); var parts = new List<string>(); for (string? p = Tab.Path; p is not null; p = PathX.Parent(p)) parts.Insert(0, p);
        for (int i = 0; i < parts.Count; i++)
        {
            string p = parts[i]; string? next = i + 1 < parts.Count ? parts[i + 1] : null; if (i > 0) _crumbs.Children.Add(Ui.Glyph("\uE76C", 8, "faint"));
            object c = i == 0 ? Ui.Glyph("\uE977", 13) : i == 1 ? Tab.DriveName(p) : PathX.Name(p);
            if (c is string s) { var t = Ui.Text(s, i == parts.Count - 1 ? "text" : "sec"); t.MaxWidth = 190; c = t; }
            var b = new Button { Content = c, Style = Ui.S("Flat"), Height = 24, Padding = new(6, 0, 6, 0), ToolTip = Shown(p), AllowDrop = true, Focusable = false }; b.Click += (_, _) => { Activate(); if (p != Tab.Path) Tab.Go(p, next); };
            b.DragOver += (_, e) => { var w = Clips.Read(e.Data); e.Effects = p == PathX.ThisPc || w.Length == 0 ? DragDropEffects.None : Clips.IsMove(e, w, p) ? DragDropEffects.Move : DragDropEffects.Copy; e.Handled = true; };
            b.Drop += (_, e) => { var w = Clips.Read(e.Data); bool mv = Clips.IsMove(e, w, p); e.Handled = true; if (w.Length > 0 && p != PathX.ThisPc) _w.Transfer(w, p, mv); }; _crumbs.Children.Add(b);
        }
        // a long path shows its end
        _crumbs.HorizontalAlignment = HorizontalAlignment.Left;
        void Fit(object? s, EventArgs e) { double room = ((FrameworkElement)_crumbs.Parent).ActualWidth; int i = 2; _crumbs.Measure(new(double.PositiveInfinity, 30)); while (_crumbs.DesiredSize.Width > room && room > 40 && i < _crumbs.Children.Count - 2) { _crumbs.Children[i].Visibility = _crumbs.Children[i + 1].Visibility = Visibility.Collapsed; i += 2; _crumbs.Measure(new(double.PositiveInfinity, 30)); } }
        Dispatcher.BeginInvoke(() => Fit(null, EventArgs.Empty), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); if (i.WidthChanged) { Crumbs(); _filter.Width = i.NewSize.Width < 330 ? 70 : 130; } }
    public void EditPath() { _edit.Text = PathX.IsRemote(Tab.Path) || Tab.Path == PathX.ThisPc ? "" : Tab.Path; _crumbs.Visibility = Visibility.Hidden; _edit.Visibility = Visibility.Visible; _edit.Focus(); _edit.SelectAll(); }
    private void EndEdit() { if (_edit.Visibility != Visibility.Visible) return; _edit.Visibility = Visibility.Collapsed; _crumbs.Visibility = Visibility.Visible; View.Focus(); }
    public void FocusFilter() { _filter.Focus(); _filter.SelectAll(); }

    public void Activate() => _w.Activate(this);
    public void Look(bool active, bool several)
    {
        View.IsActivePane = active; _close.Visibility = several ? Visibility.Visible : Visibility.Collapsed; View.InvalidateVisual();
        _top.SetResourceReference(BackgroundProperty, Themes.Current.ColourPanes ? $"c.pane{(Number - 1) % 6 + 1}" : active && several ? "c.edge" : "c.bars"); _top.Opacity = Themes.Current.ColourPanes && several && !active ? 0.35 : 1; _top.Height = Themes.Current.ColourPanes ? 3 : 2;
    }

    // ---- views ----
    /// <summary>Every size the mouse wheel goes through: small steps at small sizes, and never more than a tenth.</summary>
    public static readonly int[] SizesList = Steps(); private static int[] Steps() { var l = new List<int>(); for (double s = 32; s < 512; s += Math.Max(6, s * 0.08)) l.Add((int)Math.Round(s / 2) * 2); l.Add(512); return l.ToArray(); }
    public void SetView(ViewMode v, int size = 0) { if (_rename is not null) EndRename(false); View.Zoom(() => { Tab.Spec.View = v; if (size > 0) Tab.Spec.IconSize = size; }); }
    /// <summary>One notch of the wheel: one size up or down, and below the smallest pictures the list, then details.</summary>
    internal void Bigger(int by)
    {
        var s = Tab.Spec; if (s.View == ViewMode.Details) { if (by > 0) SetView(ViewMode.List); return; } if (s.View == ViewMode.List) { if (by > 0) SetView(ViewMode.Icons, SizesList[0]); else SetView(ViewMode.Details); return; }
        int i = by > 0 ? Array.FindIndex(SizesList, x => x > s.IconSize) : Array.FindLastIndex(SizesList, x => x < s.IconSize); if (i >= 0) SetView(ViewMode.Icons, SizesList[i]); else if (by < 0) SetView(ViewMode.List);
    }
    private void HeadMenu()
    {
        var s = Tab.Spec; var m = new ContextMenu(); foreach (var (k, label) in FileView.AllColumns) m.Items.Add(Ui.Item(label, () => { if (!s.Columns.Remove(k)) s.Columns.Add(k); View.Refresh(); }, on: s.Columns.Contains(k)));
        m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Usual columns and widths", () => { var u = new TabSpec(); s.Columns = u.Columns; s.Widths = u.Widths; s.WideAt = 0; View.Refresh(); })); m.Items.Add(new Separator()); foreach (var i in _w.SaveViewItems()) m.Items.Add(i); m.IsOpen = true;
    }
    /// <summary>The folder's own saved view, or the default.</summary>
    public void UseSaved() { bool flat = Tab.Spec.Flat; Tab.Spec.LookLike(Settings.I.SpecFor(Tab.Path)); View.Show(Tab); if (flat != Tab.Spec.Flat) Tab.Load(); else Tab.Resort(); }
    public void ToggleFlat() { if (Tab.Path == PathX.ThisPc) return; Tab.Spec.Flat = !Tab.Spec.Flat; if (!Tab.Spec.Flat && Tab.Spec.Sort == "folder") Tab.Spec.Sort = "name"; Tab.Load(); }

    // ---- comparing ----
    private void Marks()
    {
        if (Tab.Marks is not { } m) { _marks.Visibility = Visibility.Collapsed; return; }
        int C(Mark k) => m.Values.Count(v => v == k); var p = new WrapPanel();
        void Chip(string text, string colour, params Mark[] kinds) { int n = kinds.Sum(C); if (n == 0) return; var dot = new Border { Width = 8, Height = 8, CornerRadius = new(4) }.Res(BackgroundProperty, "c." + colour); var b = new Button { Content = Ui.Row(dot, Ui.Text($"{text} {n:N0}", small: true).M(6)), Style = Ui.S("Flat"), Height = 24, ToolTip = "Select these" }; b.Click += (_, _) => { Tab.Selected = m.Where(x => kinds.Contains(x.Value)).Select(x => x.Key).ToHashSet(); View.InvalidateVisual(); Selection(); }; p.Children.Add(b); }
        Chip("Only here", "good", Mark.OnlyHere); Chip("Newer here", "accent", Mark.Newer); Chip("Older here", "faint", Mark.Older); Chip("Different", "warn", Mark.Different); int same = C(Mark.Same); if (same > 0) p.Children.Add(Ui.Text($"Same {same:N0}", "faint", small: true).M(8));
        var d = new DockPanel(); d.Children.Add(Ui.Btn("Stop comparing", () => _w.StopComparing(), "Flat").Dock(Dock.Right)); d.Children.Add(p); _marks.Child = d; _marks.Visibility = Visibility.Visible;
    }

    // ---- renaming in place ----
    private TextBox? _rename; private Entry? _renaming;
    public void Rename()
    {
        var e = Tab.SelectedEntries().FirstOrDefault(); if (e is null || Tab.Path == PathX.ThisPc) return; int i = Tab.Items.IndexOf(e); View.BringIntoView(i); EndRename(false); var r = View.NameRect(i);
        var b = _rename = new TextBox { Text = e.Name, Width = Math.Max(140, Math.Min(r.Width, View.ActualWidth - r.X - 4)), Height = 26 }; _renaming = e; Canvas.SetLeft(b, Math.Max(2, r.X - 4)); Canvas.SetTop(b, r.Y + (r.Height > 40 ? 0 : (r.Height - 26) / 2)); _over.Children.Add(b); b.Focus();
        int dot = e.IsDir ? -1 : e.Name.LastIndexOf('.'); if (dot > 0) b.Select(0, dot); else b.SelectAll();
        b.PreviewKeyDown += (_, k) => { if (k.Key == Key.Enter) { EndRename(true); k.Handled = true; } else if (k.Key == Key.Escape) { EndRename(false); k.Handled = true; } else if (k.Key == Key.Tab) { int at = Tab.Items.IndexOf(e); EndRename(true); if (at + 1 < Tab.Items.Count) { View.Pick(at + 1); Dispatcher.BeginInvoke(Rename); } k.Handled = true; } };
        b.LostKeyboardFocus += (_, _) => EndRename(true);
    }
    private void EndRename(bool save) { if (_rename is not { } b || _renaming is not { } e) return; _rename = null; _renaming = null; _over.Children.Remove(b); View.Focus(); if (save && b.Text.Trim() is { Length: > 0 } n && n != e.Name) _w.RenameOne(this, e, n); }
    public void CloseAll() { foreach (var t in Tabs) t.Close(); Clips.Changed -= View.InvalidateVisual; }
}
