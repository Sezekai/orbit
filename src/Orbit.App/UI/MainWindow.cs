using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Orbit.App.Platform;
using Orbit.Core;

namespace Orbit.App.UI;

/// <summary>The window: menu, toolbar, sidebar, panes, preview, the transfer bar and the log.</summary>
public sealed partial class MainWindow : Window
{
    public List<PaneView> Panes { get; } = new();
    public PaneView Active { get; private set; } = null!;
    public Overlay Over { get; } = new();
    private readonly Grid _root = new(), _mid = new(), _panes = new() { Focusable = false };
    private readonly StackPanel _side = new() { Margin = new(6, 0, 6, 10) }; private ScrollViewer _sideScroll = null!; private readonly Border _sideBox = new() { BorderThickness = new(0, 0, 1, 0) };
    private readonly Border _preview = new() { BorderThickness = new(1, 0, 0, 0) }; private readonly PreviewBox _previewBox = new(); private readonly StackPanel _previewInfo = new() { Margin = new(14, 10, 14, 12) };
    private readonly StackPanel _toasts = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 18, 14) };
    private Button _back = null!, _fwd = null!, _up = null!, _view = null!, _max = null!, _updateBtn = null!; private Border _titleBar = null!, _toolbar = null!;
    private bool _full; private WindowState _before; private double[]? _normal;

    public MainWindow()
    {
        Title = "Orbit"; MinWidth = 640; MinHeight = 420; UseLayoutRounding = true; SnapsToDevicePixels = true; Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/orbit.ico"));
        this.Res(BackgroundProperty, "c.ground").Res(FontFamilyProperty, "f.ui").Res(FontSizeProperty, "s.text").Res(ForegroundProperty, "c.text"); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 33, ResizeBorderThickness = new(6), GlassFrameThickness = new(0, 0, 0, 1), UseAeroCaptionButtons = false, CornerRadius = new(0) });
        Place(); Build(); Content = _root;
        PreviewKeyDown += Keys; PreviewMouseDown += (_, e) => { if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2) { e.Handled = true; if (Over.Escape()) return; if (e.ChangedButton == MouseButton.XButton1) Active.Tab.Back(); else Active.Tab.Forward(); } };
        StateChanged += (_, _) => { _root.Margin = Overhang(); _max.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922"; Remember(); }; SizeChanged += (_, _) => Remember(); LocationChanged += (_, _) => Remember(); Closing += OnClosing;
        Loaded += (_, _) => { _root.Margin = Overhang(); Start(); }; Themes.Changed += () => { foreach (var p in Panes) p.Look(p == Active, Panes.Count > 1); Sidebar(); };
    }

    // ---- the window itself ----
    private void Place()
    {
        var a = SystemParameters.WorkArea; Width = Math.Min(1440, a.Width * 0.88); Height = Math.Min(900, a.Height * 0.88); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (App.SelfTest) { Width = 1440; Height = 900; return; }
        if (Settings.I.Window is { Length: 4 } w)
        {
            // only where some of it can be seen (a monitor may have been unplugged)
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop, vr = vl + SystemParameters.VirtualScreenWidth, vb = vt + SystemParameters.VirtualScreenHeight;
            if (w[2] >= MinWidth && w[3] >= MinHeight && w[2] <= vr - vl && w[3] <= vb - vt && w[0] > vl - 40 && w[1] > vt - 10 && w[0] < vr - 160 && w[1] < vb - 100) { WindowStartupLocation = WindowStartupLocation.Manual; Left = w[0]; Top = w[1]; Width = w[2]; Height = w[3]; }
        }
        if (Settings.I.Maximised) WindowState = WindowState.Maximized;
    }
    private void Remember() { if (!IsLoaded || App.SelfTest || _full) return; if (WindowState == WindowState.Normal) _normal = new[] { Left, Top, Width, Height }; if (WindowState != WindowState.Minimized) Settings.I.Maximised = WindowState == WindowState.Maximized; if (_normal is not null) Settings.I.Window = _normal; Settings.I.Save(); }
    /// <summary>How far a maximised window really hangs past the screen: measured, so nothing is cut off and the buttons stay in the corner.</summary>
    private Thickness Overhang()
    {
        if (WindowState != WindowState.Maximized) return new(0);
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle; if (!GetWindowRect(h, out var r)) return new(0); var i = new MONITORINFO { Size = 40 }; if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref i)) return new(0);
        var m = _full ? i.Monitor : i.Work; double k = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX; return new(Math.Max(0, m.L - r.L) * k, Math.Max(0, m.T - r.T) * k, Math.Max(0, r.R - m.R) * k, Math.Max(0, r.B - m.B) * k);
    }
    private struct RECT { public int L, T, R, B; } private struct MONITORINFO { public int Size; public RECT Monitor, Work; public int Flags; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, int f);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFO i);

    private void FullScreen()
    {
        _full = !_full; if (_full) { _before = WindowState; WindowState = WindowState.Normal; ResizeMode = ResizeMode.NoResize; WindowStyle = WindowStyle.None; WindowState = WindowState.Maximized; _titleBar.Visibility = Visibility.Collapsed; }
        else { ResizeMode = ResizeMode.CanResize; WindowStyle = WindowStyle.SingleBorderWindow; WindowState = _before; _titleBar.Visibility = Visibility.Visible; } Dispatcher.BeginInvoke(() => _root.Margin = Overhang(), DispatcherPriority.Loaded);
    }

    private void Build()
    {
        for (int i = 0; i < 6; i++) _root.RowDefinitions.Add(new() { Height = i == 2 ? new(1, GridUnitType.Star) : GridLength.Auto });
        // title and menu
        var bar = new DockPanel(); void Cap(string g, string tip, Action a, string tag = "") { var b = new Button { Content = g, Style = Ui.S("Caption"), ToolTip = tip, Tag = tag }; b.Click += (_, _) => a(); WindowChrome.SetIsHitTestVisibleInChrome(b, true); if (g == "\uE922") _max = b; bar.Children.Add(b.Dock(Dock.Right)); }
        Cap("\uE8BB", "Close", Close, "close"); Cap("\uE922", "Maximise", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized); Cap("\uE921", "Minimise", () => WindowState = WindowState.Minimized);
        _updateBtn = Ui.Btn("Update", () => ShowSettings("Updates"), "Primary"); _updateBtn.Height = 23; _updateBtn.Margin = new(0, 0, 10, 0); _updateBtn.Visibility = Visibility.Collapsed; WindowChrome.SetIsHitTestVisibleInChrome(_updateBtn, true); bar.Children.Add(_updateBtn.Dock(Dock.Right));
        bar.Children.Add(new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/orbit.png")), Width = 17, Height = 17, Margin = new(11, 0, 8, 0) }); bar.Children.Add(Ui.Text("Orbit", bold: true).M(0, 0, 10));
        void Menu(string name, Func<object[]> items) { var b = new Button { Content = name, Style = Ui.S("Flat"), Height = 25, Padding = new(9, 0, 9, 0), Focusable = false }; b.Click += (_, _) => { var m = new ContextMenu(); foreach (var i in items()) m.Items.Add(i); Ui.Under(m, b); }; WindowChrome.SetIsHitTestVisibleInChrome(b, true); bar.Children.Add(b); }
        Menu("File", FileItems); Menu("Edit", EditItems); Menu("View", ViewItems); Menu("Panes", PaneItems); Menu("Tools", ToolItems); bar.Children.Add(new Border());
        _titleBar = new Border { Child = bar, Height = 33 }.Res(Border.BackgroundProperty, "c.ground"); _root.Children.Add(_titleBar);

        // toolbar
        var t = new DockPanel { Margin = new(6, 4, 8, 4) }; var add = Ui.Btn("Pane", () => AddPane(), "Primary", "Add a pane (Ctrl+N)", "\uE710"); t.Children.Add(add.M(8).Dock(Dock.Right));
        t.Children.Add(Ui.Btn("Settings", () => ShowSettings(), "Flat", "Settings (Ctrl+,)", "\uE713").Dock(Dock.Right)); t.Children.Add(Ui.Btn("History", () => ShowHistory(), "Flat", "What was moved, copied, renamed and deleted (Ctrl+H)", "\uE81C").Dock(Dock.Right));
        _back = Ui.Icon("\uE72B", () => Active.Tab.Back(), "Back (Alt+Left, or the mouse's back button)"); _fwd = Ui.Icon("\uE72A", () => Active.Tab.Forward(), "Forward (Alt+Right)"); _up = Ui.Icon("\uE74A", () => Active.Tab.Up(), "Up (Alt+Up or Backspace)");
        Border Gap() => Ui.Line(true).M(6, 6, 6, 6); _view = Ui.Btn("View", () => { var m = new ContextMenu(); foreach (var i in ViewItems()) m.Items.Add(i); Ui.Under(m, _view); }, "Flat", "How files are shown", "\uE8A9");
        t.Children.Add(Ui.Row(_back, _fwd, _up, Ui.Icon("\uE72C", () => Active.Tab.Load(), "Refresh (F5)"), Gap(), Ui.Icon("\uE8F4", NewFolder, "New folder (Ctrl+Shift+N)"), Ui.Icon("\uE8C6", () => CopyCut(true), "Cut (Ctrl+X)"), Ui.Icon("\uE8C8", () => CopyCut(false), "Copy (Ctrl+C)"), Ui.Icon("\uE77F", Paste, "Paste (Ctrl+V)"), Ui.Icon("\uE8AC", RenameSelected, "Rename (F2; several at once opens bulk rename)"), Ui.Icon("\uE74D", () => Delete(), "Delete (Del)"), Gap(), _view));
        _toolbar = new Border { Child = t, BorderThickness = new(0, 0, 0, 1) }.Res(Border.BackgroundProperty, "c.bars").Res(Border.BorderBrushProperty, "c.line"); _root.Children.Add(_toolbar.At(1));

        // sidebar, panes, preview
        _mid.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); _mid.ColumnDefinitions.Add(new()); _mid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var hide = Ui.Icon("\uE8A0", ToggleSidebar, "Hide this bar (Ctrl+B)"); hide.Width = 30; hide.Height = 26; hide.Focusable = false; hide.HorizontalAlignment = HorizontalAlignment.Right; var sd = new DockPanel(); sd.Children.Add(hide.M(0, 4, 8, 0).Dock(Dock.Top)); sd.Children.Add(_sideScroll = Ui.Scroll(_side)); _sideBox.Child = sd; _sideBox.Res(BackgroundProperty, "c.side").Res(BorderBrushProperty, "c.line"); _sideBox.Width = Settings.I.SidebarWidth; _sideBox.Visibility = Settings.I.Sidebar ? Visibility.Visible : Visibility.Collapsed; _mid.Children.Add(_sideBox);
        _mid.Children.Add(Grip(_sideBox, false, w => Settings.I.SidebarWidth = w, 130, 460).At(0, 0)); _panes.Res(Panel.BackgroundProperty, "c.line2"); _mid.Children.Add(_panes.At(0, 1));
        var pd = new DockPanel(); pd.Children.Add(_previewInfo.Dock(Dock.Bottom)); pd.Children.Add(_previewBox.M(8, 8, 8, 0)); _preview.Child = pd; _preview.Res(BackgroundProperty, "c.side").Res(BorderBrushProperty, "c.line"); _preview.Width = Settings.I.PreviewWidth; _preview.Visibility = Settings.I.Preview ? Visibility.Visible : Visibility.Collapsed;
        _mid.Children.Add(_preview.At(0, 2)); _mid.Children.Add(Grip(_preview, true, w => Settings.I.PreviewWidth = w, 200, 900).At(0, 2)); var mid = new Grid(); mid.Children.Add(_mid); mid.Children.Add(_toasts); _root.Children.Add(mid.At(2));
        BuildBar(); _root.Children.Add(Over.At(0, 0, 6));
    }
    private static Thumb Grip(Border b, bool left, Action<double> save, double min, double max)
    {
        var g = new Thumb { Width = 7, Cursor = Cursors.SizeWE, HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right, Template = new ControlTemplate(typeof(Thumb)) { VisualTree = Clear() } };
        g.DragDelta += (_, e) => { b.Width = Math.Clamp(b.Width + (left ? -e.HorizontalChange : e.HorizontalChange), min, max); save(b.Width); Settings.I.Save(); }; g.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = b }); return g;
    }
    private static FrameworkElementFactory Clear() { var f = new FrameworkElementFactory(typeof(Border)); f.SetValue(Border.BackgroundProperty, Brushes.Transparent); return f; }

    // ---- starting ----
    private DispatcherTimer _slow = null!;
    private void Start()
    {
        var home = Settings.I.Home; OpenLayout(App.StartLayout ?? home ?? new LayoutSpec { Panes = { new() } }); Sidebar();
        _slow = new() { Interval = TimeSpan.FromSeconds(2.5) }; _slow.Tick += (_, _) => Watchful(); _slow.Start();
        Engine.I.Changed += () => Dispatcher.BeginInvoke(EngineChanged); Engine.I.Finished += j => Dispatcher.BeginInvoke(() => JobFinished(j)); Engine.I.Touched += p => Dispatcher.BeginInvoke(() => Touch(p));
        Phone.Phones.Changed += () => Dispatcher.BeginInvoke(() => { Sidebar(); ReloadPc(); });
        if (App.SelfTest) return;
        if (App.Crashed && Settings.I.Last is { } last) OfferRestore(last); OfferUnfinished(); StartUpdates();
    }
    private async void OfferRestore(LayoutSpec last) { if (await Over.Ask("Orbit didn't close properly last time", "Open the panes and folders you had then, or start from your home screen?", "Reopen where I left off", no: "Home screen")) OpenLayout(last); }
    private async void OfferUnfinished()
    {
        foreach (var r in Engine.Unfinished())
        {
            string what = r.Spec.Kind switch { JobKind.Copy => "copy", JobKind.Delete => "delete", _ => "move" };
            if (await Over.Ask($"A {what} was cut off", $"It started {r.Started:d MMMM, HH:mm}{(r.Spec.Dest is { } d ? $", going to {PaneView.Shown(d)}" : "")}. Orbit can carry on from where it stopped; what's already done isn't done again.", "Carry on", no: "Leave it")) Engine.I.Resume(r); else Engine.GiveUp(r);
        }
    }
    private string _devices = "?"; private int _ticks;
    private void Watchful()
    {
        if (++_ticks % 4 == 0 && !App.SelfTest) { Settings.I.Last = Layout("last"); Settings.I.Save(); }
        Task.Run(() => { var u = (Fs.Usb as UsbFs)?.Scan() ?? new(); string s = string.Join("|", System.IO.DriveInfo.GetDrives().Where(d => { try { return d.IsReady; } catch { return false; } }).Select(d => d.Name)) + string.Join("|", u) + string.Join("|", Phone.Phones.List().Select(p => p.Id + Phone.Phones.Online(p))); Dispatcher.BeginInvoke(() => { if (s != _devices) { _devices = s; Sidebar(); ReloadPc(); } }); });
    }
    private void ReloadPc() { foreach (var p in Panes) foreach (var t in p.Tabs) if (t.Path == PathX.ThisPc || t.Problem is not null && PathX.IsRemote(t.Path)) t.Soon(); }
    private void Touch(string folder) { Folders.Forget(folder); foreach (var k in _branches.Keys.Where(k => PathX.Same(k, folder)).ToList()) Branch(k, true); foreach (var p in Panes) foreach (var t in p.Tabs) if (PathX.Same(t.Path, folder) || t.Spec.Flat && PathX.IsInside(folder, t.Path)) t.Soon(); }

    // ---- panes ----
    public LayoutSpec Layout(string name) => new() { Name = name, Panes = Panes.Select(p => p.ToSpec()).ToList(), Active = Panes.IndexOf(Active) };
    public void OpenLayout(LayoutSpec l)
    {
        foreach (var p in Panes) p.CloseAll(); Panes.Clear(); foreach (var s in l.Panes.Count > 0 ? l.Panes : new() { new() }) Panes.Add(Make(s)); Active = Panes[Math.Clamp(l.Active, 0, Panes.Count - 1)]; Arrange(); Activate(Active, true); Active.View.Focus();
    }
    private PaneView Make(PaneSpec s) { Active ??= null!; return new PaneView(this, s); }
    public void AddPane(string? path = null)
    {
        if (Panes.Count >= 12) { Toast("Twelve panes is the most Orbit opens at once."); return; }
        var s = path is null || PathX.Same(path, Active.Tab.Path) ? Active.Tab.Spec.Copy() : Settings.I.SpecFor(path); var p = Make(new() { Tabs = { s } }); Panes.Insert(Panes.IndexOf(Active) + 1, p); Arrange(); Activate(p, true); p.View.Focus();
    }
    public void ClosePane(PaneView p) { if (Panes.Count == 1) return; int i = Panes.IndexOf(p); p.CloseAll(); Panes.Remove(p); if (Active == p) Active = Panes[Math.Min(i, Panes.Count - 1)]; Arrange(); Activate(Active, true); Active.View.Focus(); }
    /// <summary>One to three side by side; four or more in a grid.</summary>
    private void Arrange()
    {
        _panes.Children.Clear(); _panes.ColumnDefinitions.Clear(); _panes.RowDefinitions.Clear(); int n = Panes.Count, cols = n <= 3 ? n : n == 4 ? 2 : n <= 9 ? 3 : 4, rows = (n + cols - 1) / cols;
        for (int c = 0; c < cols; c++) { if (c > 0) _panes.ColumnDefinitions.Add(new() { Width = new(3) }); _panes.ColumnDefinitions.Add(new() { MinWidth = 120 }); }
        for (int r = 0; r < rows; r++) { if (r > 0) _panes.RowDefinitions.Add(new() { Height = new(3) }); _panes.RowDefinitions.Add(new() { MinHeight = 100 }); }
        for (int c = 1; c < cols; c++) _panes.Children.Add(Splitter(true).At(0, c * 2 - 1, rows * 2 - 1)); for (int r = 1; r < rows; r++) _panes.Children.Add(Splitter(false).At(r * 2 - 1, 0, 1, cols * 2 - 1));
        for (int i = 0; i < n; i++) { int r = i / cols, c = i % cols, span = i == n - 1 ? (cols - c) * 2 - 1 : 1; Panes[i].Number = i + 1; _panes.Children.Add(Panes[i].At(r * 2, c * 2, 1, span)); } ShowBar();
    }
    /// <summary>While the left bar is hidden, the first pane has the button that brings it back, in the same corner.</summary>
    private void ShowBar() { for (int i = 0; i < Panes.Count; i++) Panes[i].BarButton = i == 0 && !Settings.I.Sidebar; }
    private static GridSplitter Splitter(bool v) { var g = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeDirection = v ? GridResizeDirection.Columns : GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false }; return g.Res(BackgroundProperty, "c.line"); }
    public void Activate(PaneView p, bool force = false) { if (Active == p && !force) return; Active = p; foreach (var x in Panes) x.Look(x == p, Panes.Count > 1); TabChanged(p); SelectionChanged(p); }
    private void CyclePane(int by) { var p = Panes[(Panes.IndexOf(Active) + by + Panes.Count) % Panes.Count]; Activate(p); p.View.Focus(); }

    public void TabChanged(PaneView p)
    {
        if (_back is null || p != Active) return; var t = p.Tab; _back.IsEnabled = t.CanBack; _fwd.IsEnabled = t.CanForward; _up.IsEnabled = t.Path != PathX.ThisPc; Title = t.Title + " - Orbit"; Mark(); string path = t.Path;
        Task.Run(() => { long? f = null; try { if (path != PathX.ThisPc && !PathX.IsUsb(path)) f = Fs.For(path).FreeSpace(PathX.IsLocal(path) ? PathX.Root(path) : path); } catch { } Dispatcher.BeginInvoke(() => { if (p.Tab.Path == path) p.SetFree(f is { } x ? Human.Size(x) + " free" : ""); }); });
    }
    private DispatcherTimer? _previewSoon;
    public void SelectionChanged(PaneView p)
    {
        if (p != Active || !Settings.I.Preview) return; if (_previewSoon is null) { _previewSoon = new() { Interval = TimeSpan.FromMilliseconds(140) }; _previewSoon.Tick += (_, _) => { _previewSoon.Stop(); ShowPreview(); }; } _previewSoon.Stop(); _previewSoon.Start();
    }
    private string? _previewed;
    private void ShowPreview()
    {
        var sel = Active.Tab.SelectedEntries(); var e = sel.Count == 1 ? sel[0] : null; string key = e is null ? sel.Count.ToString() : e.Path + e.Modified.Ticks; if (key == _previewed) return; _previewed = key; _previewBox.Show(e, 1200, false); _previewInfo.Children.Clear();
        void Line(string a, string b) { if (b.Length > 0) _previewInfo.Children.Add(new DockPanel { Margin = new(0, 2, 0, 2) }.With(Ui.Text(a, "sec", small: true).Dock(Dock.Left), Ui.Text(b, small: true, wrap: true).M(12))); }
        if (e is null) { _previewInfo.Children.Add(Ui.Text(sel.Count == 0 ? "Select a file to see it here." : $"{sel.Count:N0} selected, {Human.Size(sel.Sum(x => Math.Max(0, x.Size)))}", "sec", wrap: true)); return; }
        _previewInfo.Children.Add(Ui.Text(e.Name, bold: true, wrap: true).M(0, 0, 0, 6)); Line("Type", Kinds.Type(e)); Line("Size", Human.Size(Active.Tab.SizeOf(e))); Line("Modified", e.Modified.Year < 1980 ? "" : e.Modified.ToString("d MMMM yyyy, HH:mm")); Line("Folder", PaneView.Shown(PathX.Parent(e.Path) ?? ""));
    }

    // ---- sidebar ----
    private readonly List<(Border row, string path)> _links = new(); private readonly Dictionary<string, List<(Entry e, bool more)>?> _branches = new(StringComparer.OrdinalIgnoreCase);
    private void Mark() { foreach (var (b, p) in _links) if (PathX.Same(p, Active.Tab.Path)) b.Res(BackgroundProperty, "c.select"); else b.SetResourceReference(BackgroundProperty, b.IsMouseOver ? "c.hover" : "c.side"); }
    private static bool IsOpen(string key) => Settings.I.Expanded.Contains(key);

    /// <summary>Reads the folders inside one, away from the window, and shows them when they're there.</summary>
    private void Branch(string path, bool again = false)
    {
        if (_branches.ContainsKey(path) && !again) return; if (!again) _branches[path] = null;
        Task.Run(() =>
        {
            var l = new List<(Entry, bool)>();
            try { foreach (var e in Fs.For(path).List(path).Where(e => e.IsDir && !e.Hidden).OrderBy(e => e.Name, NaturalComparer.I).Take(400)) l.Add((e, HasFolders(e.Path))); } catch { }
            Dispatcher.BeginInvoke(() => { if (_branches.TryGetValue(path, out var was) && was is not null && was.Select(x => (x.e.Path, x.more)).SequenceEqual(l.Select(x => (x.Item1.Path, x.Item2)))) return; _branches[path] = l; Sidebar(); });
        });
    }
    private static bool HasFolders(string path)
    {
        if (!PathX.IsLocal(path)) return true;
        try { return new System.IO.Enumeration.FileSystemEnumerable<bool>(path, (ref System.IO.Enumeration.FileSystemEntry e) => true, new System.IO.EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = System.IO.FileAttributes.Hidden | System.IO.FileAttributes.System }) { ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => e.IsDirectory }.Any(); } catch { return false; }
    }
    private void Expand(string key, string path, bool open) { Settings.I.Expanded.Remove(key); if (open) { Settings.I.Expanded.Add(key); Branch(path, _branches.ContainsKey(path)); } Settings.I.Save(); Sidebar(); }

    private void Sidebar()
    {
        double at = _sideScroll.VerticalOffset; _side.Children.Clear(); _links.Clear(); if (Active is null) return; double high = Math.Max(26, Themes.Current.RowHeight + 2);
        void Head(string s) => _side.Children.Add(Ui.Text(s, "faint", small: true).M(8, _side.Children.Count == 0 ? 0 : 10, 0, 3));
        Button Row(string name, string glyph, string colour, Action go, string? tip = null)
        {
            var d = new DockPanel(); var g = Ui.Glyph(glyph, 14, colour); g.Width = 20; d.Children.Add(g.M(24).Dock(Dock.Left)); d.Children.Add(Ui.Text(name).M(7));
            var b = new Button { Content = d, Style = Ui.S("Flat"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new(2, 0, 6, 0), Height = high, ToolTip = tip, Focusable = false }; b.Click += (_, _) => go(); _side.Children.Add(b); return b;
        }
        // one place: an arrow to open it up, its picture, its name, and for a drive how full it is, all inside the same highlight
        void Place(string name, string path, string glyph, string colour, bool pinned = false, string? note = null, double used = -1, string? space = null, string section = "", int deep = 0, bool more = true)
        {
            string key = section + "|" + path; bool open = more && IsOpen(key); var line = new DockPanel { Height = high };
            var mark = Ui.Glyph(open ? "\uE70D" : "\uE76C", 13, "sec"); var arrow = new Border { Width = 24, Height = Math.Min(24, high - 2), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, CornerRadius = new(4), Child = mark, Visibility = more ? Visibility.Visible : Visibility.Hidden, ToolTip = open ? "Close" : "Show the folders inside" }; arrow.MouseEnter += (_, _) => { arrow.Res(Border.BackgroundProperty, "c.accent"); mark.Res(TextBlock.ForegroundProperty, "c.onaccent"); }; arrow.MouseLeave += (_, _) => { arrow.Background = Brushes.Transparent; mark.Res(TextBlock.ForegroundProperty, "c.sec"); }; arrow.MouseLeftButtonDown += (_, e) => { e.Handled = true; Expand(key, path, !open); }; line.Children.Add(arrow.Dock(Dock.Left));
            FrameworkElement g; if (glyph == "folder") g = new FolderMark { Width = 16, Height = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 2, 0) }; else { g = Ui.Glyph(glyph, 14, colour); g.Width = 20; } line.Children.Add(g.Dock(Dock.Left));
            if (note is { Length: > 0 }) line.Children.Add(Ui.Text(note, "faint", small: true).Dock(Dock.Right)); if (used >= 0) { var both = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left }; both.Children.Add(Ui.Text($"{Math.Round(used * 100):0}% full", used > 0.8 ? "sec" : "faint", small: true).M(8, 1).Dock(Dock.Right)); both.Children.Add(Ui.Text(name).M(7)); line.Children.Add(both); } else line.Children.Add(Ui.Text(name).M(7)); var all = Ui.Col(line);
            if (used >= 0) { var bar = new Grid { Height = 4, Margin = new(51, -1, 8, 6) }; bar.ColumnDefinitions.Add(new() { Width = new(used, GridUnitType.Star) }); bar.ColumnDefinitions.Add(new() { Width = new(1 - used, GridUnitType.Star) }); bar.Children.Add(new Border { CornerRadius = new(2) }.Res(Border.BackgroundProperty, "c.line2").At(0, 0, 1, 2)); bar.Children.Add(new Border { CornerRadius = new(2) }.Res(Border.BackgroundProperty, used > 0.8 ? "c.danger" : "c.space")); all.Children.Add(bar); }
            var b = new Border { Child = all, Padding = new(2 + Math.Min(deep, 9) * 13, 0, 6, 0), ToolTip = PaneView.Shown(path) + (space is null ? "" : "\n" + space) + "\nCtrl+click opens it in a new pane", AllowDrop = true, Focusable = false }.Res(Border.CornerRadiusProperty, "r.control"); _links.Add((b, path)); _side.Children.Add(b);
            b.MouseEnter += (_, _) => Mark(); b.MouseLeave += (_, _) => Mark();
            bool down = false; b.MouseLeftButtonDown += (_, _) => down = true; b.MouseLeave += (_, _) => down = false;
            b.MouseLeftButtonUp += (_, _) => { if (!down) return; down = false; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) AddPane(path); else { GoTo(Active, path); Active.View.Focus(); } };
            b.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) Active.AddTab(Settings.I.SpecFor(path)); else if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2 && more && !open) Expand(key, path, true); };
            b.DragOver += (_, e) => { var w = Clips.Read(e.Data); e.Effects = w.Length == 0 || path == PathX.ThisPc ? DragDropEffects.None : Clips.IsMove(e, w, path) ? DragDropEffects.Move : DragDropEffects.Copy; if (e.Effects != DragDropEffects.None) b.Res(BackgroundProperty, "c.hover"); e.Handled = true; }; b.DragLeave += (_, _) => Mark(); b.Drop += (_, e) => { Mark(); var w = Clips.Read(e.Data); bool mv = Clips.IsMove(e, w, path); e.Handled = true; if (w.Length > 0 && path != PathX.ThisPc) Transfer(w, path, mv); };
            b.ContextMenuOpening += (_, _) =>
            {
                var m = new ContextMenu(); m.Items.Add(Ui.Item("Open in new tab", () => Active.AddTab(Settings.I.SpecFor(path)))); m.Items.Add(Ui.Item("Open in new pane", () => AddPane(path))); if (more) m.Items.Add(Ui.Item(open ? "Close" : "Show the folders inside", () => Expand(key, path, !open)));
                if (pinned) { m.Items.Add(new Separator()); int i = Settings.I.Pinned.IndexOf(path); m.Items.Add(Ui.Item("Move up", () => { Swap(i, i - 1); }, enabled: i > 0)); m.Items.Add(Ui.Item("Move down", () => { Swap(i, i + 1); }, enabled: i < Settings.I.Pinned.Count - 1)); m.Items.Add(Ui.Item("Unpin", () => Pin(path, false), glyph: "\uE77A")); } else if (path != PathX.ThisPc && !Settings.I.Pinned.Contains(path)) m.Items.Add(Ui.Item("Pin", () => Pin(path, true), glyph: "\uE718")); b.ContextMenu = m;
            }; b.ContextMenu = new ContextMenu();
            if (!open) return; Branch(path); if (_branches.GetValueOrDefault(path) is not { } kids) { _side.Children.Add(Ui.Text("Reading…", "faint", small: true).M(51 + deep * 13, 3, 0, 4)); return; }
            if (kids.Count == 0) _side.Children.Add(Ui.Text("No folders inside", "faint", small: true).M(51 + deep * 13, 3, 0, 4)); foreach (var (e, sub) in kids) Place(e.Name, e.Path, "folder", "folder", section: section, deep: deep + 1, more: sub); if (kids.Count == 400) _side.Children.Add(Ui.Text("Only the first 400 are listed", "faint", small: true).M(51 + deep * 13, 3, 0, 4));
        }
        Head("Pinned"); if (Settings.I.Pinned.Count == 0) _side.Children.Add(Ui.Text("Right-click a folder and choose Pin, or drop one here.", "faint", small: true, wrap: true).M(8, 2, 6, 4)); foreach (var p in Settings.I.Pinned) Place(PathX.Name(p) is { Length: > 0 } n && PathX.Parent(p) != PathX.ThisPc ? n : Tab.DriveName(p), p, "folder", "folder", true, section: "pin");
        Head("This PC"); Place("This PC", PathX.ThisPc, "\uE977", "sec", more: false); foreach (var (n, p, g) in Shell.KnownFolders()) Place(n, p, g, "document", section: "known");
        foreach (var d in System.IO.DriveInfo.GetDrives()) try { if (!d.IsReady) continue; double used = d.TotalSize > 0 ? 1 - (double)d.AvailableFreeSpace / d.TotalSize : 0; Place(Tab.DriveName(d.Name), d.Name, d.DriveType == System.IO.DriveType.Removable ? "\uE88E" : "\uEDA2", "sec", used: used, space: $"{Human.Size(d.AvailableFreeSpace)} free of {Human.Size(d.TotalSize)}", section: "drive"); } catch { }
        var usb = (Fs.Usb as UsbFs)?.Known() ?? new(); var wifi = Phone.Phones.List(); Head("Phones"); foreach (var (k, n) in usb) Place(n, "usb://" + k, "\uE88E", "picture", section: "phone"); foreach (var p in wifi) { bool on = Phone.Phones.Online(p); Place(p.Name, "wifi://" + p.Id, "\uE701", on ? "picture" : "faint", note: on ? "" : "away", section: "phone", more: on); }
        if (wifi.Count == 0) Row("Connect over Wi-Fi…", "\uE701", "faint", () => ShowSettings("Phone"));
        if (Settings.I.Layouts.Count > 0) { Head("Layouts"); foreach (var l in Settings.I.Layouts) { var b = Row(l.Name, "\uE8A9", "sec", () => OpenLayout(l), "Open these panes and folders"); var m = new ContextMenu(); m.Items.Add(Ui.Item("Save the panes open now as this layout", () => { var n = Layout(l.Name); l.Panes = n.Panes; l.Active = n.Active; Settings.I.Save(); Toast($"Saved {l.Name}."); })); m.Items.Add(Ui.Item("Remove", () => { Settings.I.Layouts.Remove(l); Settings.I.Save(); Sidebar(); })); b.ContextMenu = m; } }
        Head("Shelf"); int sc = Settings.I.Shelf.Count; var sb = Row(sc == 0 ? "Drop files here" : Human.Count(sc, "item"), "\uE7B8", sc == 0 ? "faint" : "accent", ShowShelf, "Collect files from different folders, then move them all together"); sb.AllowDrop = true; sb.DragOver += (_, e) => { e.Effects = Clips.Read(e.Data).Length > 0 ? DragDropEffects.Copy | DragDropEffects.Move & e.AllowedEffects : DragDropEffects.None; e.Handled = true; }; sb.Drop += (_, e) => { AddToShelf(Clips.Read(e.Data)); e.Effects = DragDropEffects.None; e.Handled = true; };
        Mark(); if (at > 0) Dispatcher.BeginInvoke(() => _sideScroll.ScrollToVerticalOffset(at), DispatcherPriority.Loaded);
    }
    private void Swap(int a, int b) { var l = Settings.I.Pinned; (l[a], l[b]) = (l[b], l[a]); Settings.I.Save(); Sidebar(); }
    public void Pin(string p, bool on) { Settings.I.Pinned.RemoveAll(x => PathX.Same(x, p)); if (on) Settings.I.Pinned.Add(p); Settings.I.Save(); Sidebar(); }

    public void Toast(string text, string colour = "text", string? action = null, Action? go = null)
    {
        var t = Ui.Text(text, colour, wrap: true); t.MaxWidth = 380; var row = Ui.Row(t); var card = Ui.Card(row, 11); card.Margin = new(0, 8, 0, 0); if (action is not null) row.Children.Add(Ui.Btn(action, () => { _toasts.Children.Remove(card); go!(); }).M(14)); while (_toasts.Children.Count > 3) _toasts.Children.RemoveAt(0); _toasts.Children.Add(card);
        var d = new DispatcherTimer { Interval = TimeSpan.FromSeconds(action is null ? 5 : 9) }; d.Tick += (_, _) => { d.Stop(); _toasts.Children.Remove(card); }; d.Start();
    }

    // ---- closing ----
    public bool Quitting { get; set; }
    private async void OnClosing(object? s, System.ComponentModel.CancelEventArgs e)
    {
        if (App.SelfTest) return;
        if (Settings.I.Background && !Quitting) { e.Cancel = true; Hide(); App.TrayHint(); return; }
        if (Engine.I.Busy && !Quitting) { e.Cancel = true; if (!await Over.Ask("A transfer is still running", "If you close Orbit now it stops, and you can carry on with it next time.", "Close anyway", true, "Keep it open")) return; Quitting = true; Close(); return; }
        App.CleanUp();
    }
}
internal static class PanelX { public static T With<T>(this T p, params UIElement[] c) where T : Panel { foreach (var x in c) p.Children.Add(x); return p; } }
