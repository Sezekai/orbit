using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Orbit.App.Platform;
using Orbit.Core;

namespace Orbit.App.UI;

public sealed partial class MainWindow
{
    // ---- the slim bar, and the log under it ----
    private readonly ProgressStrip _strip = new() { Height = 5 }; private readonly Border _logBox = new() { Visibility = Visibility.Collapsed, BorderThickness = new(0, 1, 0, 0) };
    private readonly TextBlock _job = Ui.Text("Ready", small: true), _file = Ui.Text("", "faint", small: true), _nums = Ui.Text("", "sec", small: true), _badge = Ui.Text("", "bad", small: true, bold: true);
    private Button _pause = null!, _stop = null!, _queueBtn = null!; private readonly ListBox _log = new() { BorderThickness = new(0), Background = Brushes.Transparent }; private readonly TextBlock _logArrow = Ui.Glyph("\uE70E", 9);
    private Job? _ended; private DateTime _endedAt; private string _logFilter = "all"; private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(200) }; private int _problems; private string _last = "";
    public bool LogOpen => _logBox.Visibility == Visibility.Visible;

    private void BuildBar()
    {
        _root.Children.Add(_strip.At(3));
        var d = new DockPanel { Height = 27, Margin = new(12, 0, 6, 0) };
        var logBtn = new Button { Style = Ui.S("Flat"), Height = 23, Padding = new(8, 0, 8, 0), ToolTip = "Show or hide the log (Ctrl+L)", Content = Ui.Row(Ui.Text("Log", small: true), _badge.M(6), _logArrow.M(7)), Focusable = false }; logBtn.Click += (_, _) => ToggleLog(); d.Children.Add(logBtn.Dock(Dock.Right));
        _stop = Ui.Icon("\uE711", StopJob, "Stop"); _pause = Ui.Icon("\uE769", PauseJob, "Pause"); foreach (var b in new[] { _stop, _pause }) { b.Height = 23; b.Width = 28; b.FontSize = 12; b.Focusable = false; d.Children.Add(b.Dock(Dock.Right)); }
        _queueBtn = new Button { Style = Ui.S("Flat"), Height = 23, Padding = new(8, 0, 8, 0), Focusable = false, FontSize = 12 }; _queueBtn.Click += (_, _) => ShowQueue(); d.Children.Add(_queueBtn.Dock(Dock.Right)); d.Children.Add(_nums.M(12, 0, 6).Dock(Dock.Right)); d.Children.Add(_job.Dock(Dock.Left)); d.Children.Add(_file.M(10));
        _root.Children.Add(new Border { Child = d }.Res(BackgroundProperty, "c.bars").At(4));

        var head = new DockPanel { Height = 28, Margin = new(12, 0, 6, 0) }; var chips = new StackPanel { Orientation = Orientation.Horizontal }; var made = new List<(Button b, string k)>();
        foreach (var (k, n) in new[] { ("all", "All"), ("good", "Done"), ("bad", "Problems") }) { var b = new Button { Content = n, Style = Ui.S("Flat"), Height = 22, Padding = new(8, 0, 8, 0), FontSize = 12, Focusable = false }; b.Click += (_, _) => { _logFilter = k; foreach (var (x, y) in made) Look(x, y); FillLog(); }; made.Add((b, k)); chips.Children.Add(b); }
        void Look(Button b, string k) { if (k == _logFilter) b.Res(BackgroundProperty, "c.hover"); else b.Background = Brushes.Transparent; } foreach (var (x, y) in made) Look(x, y);
        foreach (var (t, a) in new (string, Action)[] { ("Open logs folder", () => Shell.ShowInExplorer(AppPaths.Logs)), ("Clear", () => { Log.Clear(); FillLog(); }), ("Copy", () => { try { Clipboard.SetText(string.Join("\r\n", Log.Tail(4000))); Toast("Copied the log."); } catch { } }) }) { var b = Ui.Btn(t, a, "Flat"); b.Height = 22; b.FontSize = 12; b.Focusable = false; head.Children.Add(b.Dock(Dock.Right)); } head.Children.Add(chips);
        _log.FontFamily = Themes.Mono; _log.FontSize = 12; VirtualizingPanel.SetScrollUnit(_log, ScrollUnit.Pixel); ScrollViewer.SetHorizontalScrollBarVisibility(_log, ScrollBarVisibility.Disabled); _log.SelectionMode = SelectionMode.Extended;
        var st = new Style(typeof(ListBoxItem)); st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 1, 8, 1))); st.Setters.Add(new Setter(FocusVisualStyleProperty, null)); var tp = new ControlTemplate(typeof(ListBoxItem)); var fb = new FrameworkElementFactory(typeof(Border)); fb.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent }); fb.SetValue(Border.BackgroundProperty, Brushes.Transparent); fb.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter))); tp.VisualTree = fb; st.Setters.Add(new Setter(Control.TemplateProperty, tp)); _log.ItemContainerStyle = st;
        var body = new DockPanel(); body.Children.Add(head.Dock(Dock.Top)); body.Children.Add(_log); var outer = new Grid(); outer.Children.Add(body); var grip = new Thumb { Height = 7, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.SizeNS, Margin = new(0, -3, 0, 0), Template = new ControlTemplate(typeof(Thumb)) { VisualTree = Clear() } }; outer.Children.Add(grip);
        grip.DragDelta += (_, e) => { _logBox.Height = Math.Clamp(_logBox.Height - e.VerticalChange, 80, Math.Max(120, ActualHeight - 260)); Settings.I.LogHeight = _logBox.Height; Settings.I.Save(); }; _logBox.Child = outer; _logBox.Height = Settings.I.LogHeight; _logBox.Res(BackgroundProperty, "c.log").Res(BorderBrushProperty, "c.line2"); _root.Children.Add(_logBox.At(5));
        _tick.Tick += (_, _) => Tick(); _tick.Start(); Tick(); Log.Added += _ => Interlocked.Exchange(ref _logDirty, 1);
    }
    private int _logDirty; private int _logTicks;
    public void ToggleLog() { bool open = !LogOpen; _logBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed; _logArrow.Text = open ? "\uE70D" : "\uE70E"; if (open) { _problems = 0; FillLog(); } }
    private void FillLog()
    {
        _logDirty = 0; var lines = Log.Tail(3000).Where(l => _logFilter == "all" || _logFilter == "good" && l.Kind == LogKind.Good || _logFilter == "bad" && l.Kind is LogKind.Warn or LogKind.Error).TakeLast(1500).Reverse().ToList();
        _log.ItemsSource = lines; _log.ItemTemplate ??= LogTemplate();
    }
    private static DataTemplate LogTemplate()
    {
        var f = new FrameworkElementFactory(typeof(TextBlock)); f.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap); f.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(".") { Converter = new Brusher() }); f.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Kind") { Converter = new Brusher() }); return new DataTemplate { VisualTree = f };
    }
    private sealed class Brusher : System.Windows.Data.IValueConverter
    {
        public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c) => v is LogKind k ? Application.Current.Resources["c." + (k switch { LogKind.Good => "good", LogKind.Warn => "warn", LogKind.Error => "bad", _ => "sec" })] : $"{((LogLine)v).At:HH:mm:ss}  {((LogLine)v).Text}";
        public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
    }

    private void Tick()
    {
        if (LogOpen && ++_logTicks % 3 == 0 && _logDirty == 1) FillLog();
        _badge.Text = _problems > 0 && !LogOpen ? _problems.ToString("N0") : "";
        var j = Engine.I.Current; _pause.Visibility = _stop.Visibility = j is null ? Visibility.Collapsed : Visibility.Visible; int q = Engine.I.Queue.Count; _queueBtn.Visibility = q > 0 ? Visibility.Visible : Visibility.Collapsed; _queueBtn.Content = $"{q} more queued";
        if (j is null) { if (_ended is { } e && (e.FailedCount > 0 || DateTime.Now - _endedAt < TimeSpan.FromSeconds(8))) _strip.Set(e.State == JobState.Finished ? 1 : e.Fraction, e.Marks.ToArray()); else _strip.Set(0, Array.Empty<double>()); _job.Text = _last.Length > 0 ? "Finished" : "Ready"; _file.Text = _last; _nums.Text = ""; TaskbarItemInfo = null; return; }
        double f = j.Fraction; var (bps, left) = j.Rate(); bool paused = j.PauseAsked; _pause.Content = paused ? "\uE768" : "\uE769"; _pause.ToolTip = paused ? "Carry on" : "Pause";
        _strip.Set(f, j.Marks.ToArray()); _job.Text = $"{j.Title}  {j.FilesDone:N0} of {j.FilesTotal:N0}"; _job.Res(TextBlock.ForegroundProperty, "c.text");
        _file.Text = j.State switch { JobState.Preparing => "Reading what's there…", JobState.Asking => "Waiting for your answer", JobState.Paused => "Paused", JobState.Waiting => j.Note, _ => j.Note.Length > 0 ? j.Note : j.Current };
        string time = Human.Time(j.Elapsed) + " elapsed", rest = j.State is JobState.Paused ? "paused" : left is { } l ? Human.Time(l) + " left" : "working out time left…"; if (j.Quiet.TotalSeconds > 20) rest = $"nothing for {(int)j.Quiet.TotalSeconds} s: the log says what's happening";
        _nums.Text = $"{f * 100:0}%    {(j.BytesTotal > 0 ? $"{Human.Size(j.BytesDone)} of {Human.Size(j.BytesTotal)}    " : "")}{(bps > 0 && !paused ? Human.Size((long)bps) + "/s    " : "")}{time}    {rest}"; if (ActualWidth < 1000) _nums.Text = $"{f * 100:0}%   {time}   {rest}";
        TaskbarItemInfo ??= new(); TaskbarItemInfo.ProgressState = paused ? System.Windows.Shell.TaskbarItemProgressState.Paused : System.Windows.Shell.TaskbarItemProgressState.Normal; TaskbarItemInfo.ProgressValue = f;
    }
    private void PauseJob() { if (Engine.I.Current is { } j) { if (j.PauseAsked) j.Resume(); else j.Pause(); Tick(); } }
    private async void StopJob() { if (Engine.I.Current is not { } j) return; if (await Over.Ask("Stop this transfer?", "What's already done stays done. The file it's on now is left where it was.", "Stop", true, "Carry on") && j.Active) Engine.I.Remove(j); }
    private Question? _asked; private Action? _askClose;
    private void EngineChanged() { Tick(); var q = Engine.I.Pending; if (q == _asked) return; if (_askClose is { } c) { _askClose = null; c(); } _asked = q; if (q is not null) ShowQuestion(q); }

    private void JobFinished(Job j)
    {
        _last = j.Summary; _ended = j; _endedAt = DateTime.Now; Tick(); Sidebar(); if (j.FailedCount > 0) _problems += j.FailedCount;
        if (j.FailedCount > 0) Toast(j.Summary, "warn", "Show problems", () => ShowHistory(j.Id)); else if (j.Elapsed.TotalSeconds > 4 || j.State == JobState.Stopped) Toast(j.Summary);
        if (j.Elapsed.TotalSeconds > 20 && !IsActive) App.Notify(j.FailedCount > 0 ? "Finished, with some problems" : "Finished", j.Summary);
    }

    // ---- "already there" ----
    private void ShowQuestion(Question q)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; if (!IsActive) App.Notify("Orbit has a question", q.Text);
        if (q.Kind == "space") { var row0 = Ui.Row(Ui.Btn("Stop", () => { q.Stop(); }), Ui.Btn("Do as much as fits", () => q.Reply(null, Choice.KeepBoth), "Primary").M(8)); row0.HorizontalAlignment = HorizontalAlignment.Right; var p0 = Ui.Col(Ui.Title("There isn't enough room"), Ui.Text(q.Text, "sec", wrap: true).M(0, 8, 0, 18), row0); p0.Width = 460; _askClose = Over.Show(p0, () => { if (_askClose is not null) q.Stop(); }, true); return; }
        var each = new Dictionary<int, Choice>(); int at = 0, n = q.Conflicts.Count; var host = new ContentControl(); var all = new CheckBox { Content = $"Do this for all {n:N0}", Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed }; bool move = q.Job.Spec.Kind != JobKind.Copy;
        FrameworkElement Side(string head, Entry e, Entry other)
        {
            var img = new Image { MaxHeight = 150, MaxWidth = 250, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; var g = new FileMark(e, 96); var box = new Grid { Height = 156 }; box.Children.Add(g); box.Children.Add(img); var dim = Ui.Text("", "faint", small: true);
            void Get() { if (!Thumbs.Wants(e)) return; var i = Thumbs.Get(e, 256); if (i is not null) { img.Source = i; g.Visibility = Visibility.Collapsed; } } Get(); void On(string p) { if (p == e.Path) Dispatcher.BeginInvoke(Get); } Thumbs.Ready += On; box.Unloaded += (_, _) => Thumbs.Ready -= On;
            if (PathX.IsLocal(e.Path) && Thumbs.IsPicture(e.Ext)) Task.Run(() => { try { using var s = System.IO.File.OpenRead(e.Path); var f = System.Windows.Media.Imaging.BitmapDecoder.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation, System.Windows.Media.Imaging.BitmapCacheOption.None).Frames[0]; string t = $"{f.PixelWidth} × {f.PixelHeight}"; Dispatcher.BeginInvoke(() => dim.Text = t); } catch { } });
            var size = Ui.Text((e.Size != other.Size && Human.Size(e.Size) == Human.Size(other.Size) ? $"{e.Size:N0} bytes" : Human.Size(e.Size)) + (e.Size > other.Size ? "  (larger)" : ""), small: true, bold: e.Size > other.Size); var date = Ui.Text((e.Modified.Year < 1980 ? "No date" : e.Modified.ToString("d MMM yyyy, HH:mm:ss")) + (e.Modified > other.Modified.AddSeconds(3) ? "  (newer)" : ""), small: true, bold: e.Modified > other.Modified.AddSeconds(3)); var c = Ui.Col(Ui.Text(head, "sec", small: true), box, size.M(0, 6), date, dim, Ui.Text(PaneView.Shown(PathX.Parent(e.Path) ?? ""), "faint", small: true)); c.Width = 262; return c;
        }
        void Give(Choice c)
        {
            if (all.IsChecked == true) { q.Reply(each, c); return; } each[at++] = c; if (at >= n) q.Reply(each, c); else One();
        }
        void One()
        {
            var c = q.Conflicts[at]; string kind = c.From.IsDir ? "folder" : "file"; bool same = c.From.Size == c.To.Size; var w = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; void B(string t, Choice ch, string tip, bool first = false) => w.Children.Add(Ui.Btn(t, () => Give(ch), first ? "Primary" : null, tip).M(8, 6));
            w.Children.Add(Ui.Btn("Stop", q.Stop, "Flat").M(0, 6)); if (n - at > 1) w.Children.Add(Ui.Btn("Compare each…", List, null, "See them all in a list and choose for each").M(8, 6)); if (move && same) B("Already moved: remove the original", Choice.FinishIfSame, "Compares every byte first. If they're the same file, the one there stays and the original is removed; if not, both are kept."); B("Keep both", Choice.KeepBoth, "The new one gets a number after its name"); B("Skip", Choice.Skip, "Leave both where they are"); B("Overwrite", Choice.Overwrite, "The one there goes to the Recycle Bin, if its drive has one", true);
            host.Content = Ui.Col(Ui.Title($"There's already a {kind} called {c.From.Name}").Wrap(), Ui.Text(n > 1 ? $"{at + 1} of {n:N0}{(same ? ". They're the same size." : "")}" : same ? "They're the same size." : "", "sec").M(0, 4, 0, 12), Ui.Row(Side(move ? "Moving" : "Copying", c.From, c.To), Ui.Glyph("\uE72A", 16).M(14, 0, 14), Side("Already there", c.To, c.From)), new Border { Child = all, Margin = new(0, 14, 0, 0) }, w.M(0, 8)); ((StackPanel)host.Content).Width = 600;
        }
        void List()
        {
            var pick = new Dictionary<int, Choice>(each); var rows = new List<Row>(); for (int i = at; i < n; i++) rows.Add(new(i, q.Conflicts[i])); var list = new ListBox { Height = 400, Background = Brushes.Transparent, BorderThickness = new(0), ItemContainerStyle = _log.ItemContainerStyle, FontSize = Themes.Current.TextSize }; VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel); ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            FrameworkElement Cell(Row r)
            {
                var g = new Grid { Margin = new(0, 4, 0, 4) }; foreach (var w in new[] { 44.0, 0, 150, 150, 250 }) g.ColumnDefinitions.Add(new() { Width = w == 0 ? new(1, GridUnitType.Star) : new(w) }); var im = new Image { Width = 38, Height = 38, Source = Thumbs.Wants(r.C.From, 64) ? Thumbs.Get(r.C.From, 64) : null }; if (im.Source is null && !Thumbs.Wants(r.C.From, 64)) g.Children.Add(new FileMark(r.C.From, 32)); g.Children.Add(im); void On(string p) { if (p == r.C.From.Path) Dispatcher.BeginInvoke(() => { if (Thumbs.Wants(r.C.From, 64)) im.Source = Thumbs.Get(r.C.From, 64); }); } Thumbs.Ready += On; g.Unloaded += (_, _) => Thumbs.Ready -= On;
                g.Children.Add(Ui.Text(r.C.From.Name).M(6, 0, 8).At(0, 1)); FrameworkElement I(Entry e, Entry o) => Ui.Col(Ui.Text(Human.Size(e.Size), small: true, bold: e.Size > o.Size), Ui.Text(e.Modified.Year < 1980 ? "" : e.Modified.ToString("yyyy-MM-dd HH:mm"), "sec", small: true)); g.Children.Add(I(r.C.From, r.C.To).At(0, 2)); g.Children.Add(I(r.C.To, r.C.From).At(0, 3)); var seg = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                foreach (var (ch, t) in new[] { (Choice.Overwrite, "Overwrite"), (Choice.Skip, "Skip"), (Choice.KeepBoth, "Keep both") }) { var b = new Button { Content = t, Style = Ui.S("Flat"), Height = 26, Padding = new(8, 0, 8, 0) }; void Paint() { if (pick.TryGetValue(r.I, out var now) && now == ch) b.Res(BackgroundProperty, "c.select"); else b.Background = Brushes.Transparent; } Paint(); r.Paint += Paint; b.Unloaded += (_, _) => r.Paint -= Paint; b.Click += (_, _) => { pick[r.I] = ch; r.Redo(); }; seg.Children.Add(b); } g.Children.Add(seg.At(0, 4)); return g;
            }
            list.ItemsSource = rows; list.ItemTemplate = Made<Row>(Cell); void Rest(Choice c) { foreach (var r in rows) { pick[r.I] = c; r.Redo(); } } Rest(Choice.Skip); var head = new Grid { Margin = new(12, 0, 24, 2) }; foreach (var w in new[] { 44.0, 0, 150, 150, 250 }) head.ColumnDefinitions.Add(new() { Width = w == 0 ? new(1, GridUnitType.Star) : new(w) }); head.Children.Add(Ui.Text("Coming", "sec", small: true).At(0, 2)); head.Children.Add(Ui.Text("Already there", "sec", small: true).At(0, 3));
            var foot = new DockPanel { Margin = new(0, 12, 0, 0) }; foot.Children.Add(Ui.Btn("Carry on", () => q.Reply(pick, Choice.Skip), "Primary").Dock(Dock.Right)); foot.Children.Add(Ui.Btn("Back", One, "Flat").Dock(Dock.Right)); foot.Children.Add(Ui.Row(Ui.Text("All:", "sec").M(0, 0, 8), Ui.Btn("Overwrite", () => Rest(Choice.Overwrite)), Ui.Btn("Skip", () => Rest(Choice.Skip)).M(6), Ui.Btn("Keep both", () => Rest(Choice.KeepBoth)).M(6), Ui.Btn("Overwrite older", () => { foreach (var r in rows) { pick[r.I] = r.C.From.Modified > r.C.To.Modified.AddSeconds(3) ? Choice.Overwrite : Choice.Skip; r.Redo(); } }, tip: "Overwrite where the new one is newer, and skip the rest").M(6))); var p = Ui.Col(Ui.Title($"{rows.Count:N0} files are already there").M(0, 0, 0, 10), head, list, foot); p.Width = Math.Min(940, ActualWidth - 110); host.Content = p;
        }
        One(); _askClose = Over.Show(host, () => { if (_askClose is not null) q.Stop(); }, true);
    }
    private sealed class Row(int i, Conflict c) { public int I { get; } = i; public Conflict C { get; } = c; public event Action? Paint; public void Redo() => Paint?.Invoke(); }
    /// <summary>A template whose cells are made in code.</summary>
    internal static DataTemplate Made<T>(Func<T, FrameworkElement> make) { var f = new FrameworkElementFactory(typeof(ContentControl)); f.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(".") { Converter = new Maker<T>(make) }); f.SetValue(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch); f.SetValue(FocusableProperty, false); return new DataTemplate { VisualTree = f }; }
    private sealed class Maker<T>(Func<T, FrameworkElement> make) : System.Windows.Data.IValueConverter { public object? Convert(object v, Type t, object p, System.Globalization.CultureInfo c) => v is T x ? make(x) : null; public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException(); }

    private void ShowQueue()
    {
        var host = new StackPanel { Width = 560 }; Action? close = null; void Fill() { host.Children.Clear(); host.Children.Add(Ui.Title("Queue").M(0, 0, 0, 10)); if (Engine.I.Current is { } c) host.Children.Add(Ui.Text("Now: " + c.Title, "sec").M(0, 0, 0, 8)); var l = Engine.I.Queue; if (l.Count == 0) { close?.Invoke(); return; } foreach (var j in l) { var d = new DockPanel { Margin = new(0, 3, 0, 3) }; d.Children.Add(Ui.Btn("Remove", () => { Engine.I.Remove(j); Fill(); }).Dock(Dock.Right)); d.Children.Add(Ui.Text($"{j.Title}: {Human.Count(j.Spec.Pairs?.Count ?? j.Spec.Sources.Count, "item")}")); host.Children.Add(d); } host.Children.Add(Ui.Btn("Stop everything", () => { Engine.I.StopAll(); Fill(); }).M(0, 12)); }
        Fill(); if (Engine.I.Queue.Count > 0) close = Over.Show(host);
    }

    // ---- history ----
    public void ShowHistory(string? open = null)
    {
        Action? again = null; var g = new Grid { Width = Math.Min(1060, ActualWidth - 90), Height = Math.Min(660, ActualHeight - 110) }; g.ColumnDefinitions.Add(new() { Width = new(330) }); g.ColumnDefinitions.Add(new()); g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new()); var search = new TextBox { Width = 200, ToolTip = "Find by file or folder name" }; var bar = new DockPanel { Margin = new(0, 0, 0, 12) }; bar.Children.Add(Ui.Btn("Clear history", async () => { if (await Over.Ask("Clear the history?", "Only the record goes; no files are touched. Moves in it can't be undone afterwards.", "Clear", true)) { History.Clear(); again?.Invoke(); } }, "Flat").Dock(Dock.Right)); bar.Children.Add(Ui.Row(Ui.Text("Find", "sec").M(0, 0, 8), search).M(0, 0, 14).Dock(Dock.Right)); bar.Children.Add(Ui.Title("History")); g.Children.Add(bar.At(0, 0, 1, 2)); var list = new StackPanel { Margin = new(0, 0, 10, 0) }; g.Children.Add(Ui.Scroll(list).At(1)); var right = new Border { BorderThickness = new(1, 0, 0, 0), Padding = new(16, 0, 0, 0) }.Res(BorderBrushProperty, "c.line"); g.Children.Add(right.At(1, 1)); string? sel = open;
        void Detail(JobRecord r)
        {
            var items = History.Items(r.Id, 20000); var bad = items.Where(i => i.Outcome is Outcome.Failed or Outcome.CopiedOnly).ToList(); var dp = new DockPanel(); var top = Ui.Col(Ui.Text(r.What, bold: true), Ui.Text($"{r.Started:d MMMM yyyy, HH:mm}   ·   {Human.Size(r.Bytes)}   ·   took {Human.Time(TimeSpan.FromSeconds(r.Seconds))}{(r.Spec.By is { } by ? "   ·   from " + by : "")}{(r.State == JobState.Stopped ? "   ·   stopped early" : "")}{(r.Undone is not null ? "   ·   undone" : "")}", "sec", small: true).M(0, 3, 0, 8)); if (r.Spec.Dest is { } d) top.Children.Add(Ui.Text("To " + PaneView.Shown(d), "sec", small: true).M(0, 0, 0, 8));
            var acts = new WrapPanel { Margin = new(0, 0, 0, 10) }; var (undo, why) = History.Undo(r); var ub = Ui.Btn("Undo", () => { Over.Escape(); UndoJob(r); }, tip: undo is null ? why : null); ub.IsEnabled = undo is not null; ToolTipService.SetShowOnDisabled(ub, true); acts.Children.Add(ub); if (r.Unfinished && Engine.I.Current?.Id != r.Id) acts.Children.Add(Ui.Btn("Carry on", () => { Engine.I.Resume(r); Over.Escape(); }).M(8));
            if (bad.Count > 0) { bool fix = bad.Any(b => b.Fix is not null); if (fix) acts.Children.Add(Ui.Btn("Fix names and try again", () => { if (Engine.Retry(r, bad, true) is { } s) { Engine.I.Add(s); Over.Escape(); } }, "Primary", "Gives them names that work there, shown below").M(8)); acts.Children.Add(Ui.Btn(fix ? "Try again as they are" : $"Try {Human.Count(bad.Count, "file")} again", () => { if (Engine.Retry(r, bad, false) is { } s) { Engine.I.Add(s); Over.Escape(); } }).M(8)); }
            acts.Children.Add(Ui.Btn("Save as a file…", () => { var dlg = new Microsoft.Win32.SaveFileDialog { FileName = $"Orbit {r.Started:yyyy-MM-dd HH-mm}.txt", Filter = "Text|*.txt" }; if (dlg.ShowDialog(this) == true) System.IO.File.WriteAllText(dlg.FileName, History.Export(r.Id)); }, "Flat").M(8)); top.Children.Add(acts); dp.Children.Add(top.Dock(Dock.Top)); if (bad.Count > 0) top.Children.Add(Ui.Text($"{Human.Count(bad.Count, "problem")}. These files are still where they were.", "bad", small: true).M(0, 0, 0, 6));
            var lb = new ListBox { Background = Brushes.Transparent, BorderThickness = new(0), ItemContainerStyle = _log.ItemContainerStyle, FontSize = Themes.Current.TextSize }; ScrollViewer.SetHorizontalScrollBarVisibility(lb, ScrollBarVisibility.Disabled); VirtualizingPanel.SetScrollUnit(lb, ScrollUnit.Pixel); string q = search.Text.Trim(); lb.ItemsSource = bad.Concat(items.Where(i => i.Outcome is Outcome.Done or Outcome.Skipped)).Where(i => q.Length == 0 || i.From.Contains(q, StringComparison.CurrentCultureIgnoreCase) || i.To.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            lb.ItemTemplate = Made<ItemResult>(i => { var (gl, co) = i.Outcome switch { Outcome.Done => ("\uE73E", "good"), Outcome.Skipped => ("\uE738", "faint"), _ => ("\uE783", "bad") }; var c = Ui.Col(Ui.Text(PathX.Name(i.From) + (r.Spec.Kind == JobKind.Rename || PathX.Name(i.To) != PathX.Name(i.From) && i.To.Length > 0 && i.Outcome == Outcome.Done ? "  →  " + PathX.Name(i.To) : ""))); if (i.Reason is { } why2) c.Children.Add(Ui.Text(why2 + (i.Fix is { } fx ? $" Suggested name: {fx}" : ""), i.Outcome is Outcome.Failed or Outcome.CopiedOnly ? "bad" : "faint", small: true, wrap: true)); c.Children.Add(Ui.Text(PaneView.Shown(PathX.Parent(i.From) ?? ""), "faint", small: true)); var row = new DockPanel { Margin = new(-10, 3, 0, 3), Background = Brushes.Transparent, ToolTip = i.From + (i.To.Length > 0 ? "\n→ " + i.To : "") }; var gg = Ui.Glyph(gl, 13, co); gg.Width = 24; gg.VerticalAlignment = VerticalAlignment.Top; gg.Margin = new(0, 3, 4, 0); row.Children.Add(gg.Dock(Dock.Left)); row.Children.Add(c); var m = new ContextMenu(); m.Items.Add(Ui.Item("Show where it is", () => { string at = i.Outcome == Outcome.Done && i.To.Length > 0 ? i.To : i.From; Over.Escape(); T.Go(PathX.Parent(at)!, at); })); row.ContextMenu = m; return row; }); dp.Children.Add(lb); right.Child = dp;
        }
        void Fill()
        {
            list.Children.Clear(); right.Child = null; string q = search.Text.Trim(); var recs = History.All().Take(300).Where(r => q.Length == 0 || r.What.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Spec.Sources.Any(s => s.Contains(q, StringComparison.CurrentCultureIgnoreCase)) || History.Items(r.Id).Any(i => i.From.Contains(q, StringComparison.CurrentCultureIgnoreCase) || i.To.Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToList(); if (recs.Count == 0) { list.Children.Add(Ui.Text(q.Length > 0 ? "Nothing found." : "Nothing yet. Everything Orbit moves, copies, renames or deletes is listed here.", "sec", wrap: true)); return; } string day = ""; if (sel is null || recs.All(r => r.Id != sel)) sel = recs[0].Id; var bs = new List<(Button, string)>(); void Paint() { foreach (var (b, id) in bs) if (id == sel) b.Res(BackgroundProperty, "c.select"); else b.Background = Brushes.Transparent; }
            foreach (var r in recs) { string dd = r.Started.Date == DateTime.Today ? "Today" : r.Started.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : r.Started.ToString("d MMMM yyyy"); if (dd != day) { day = dd; list.Children.Add(Ui.Text(dd, "faint", small: true).M(8, 8, 0, 3)); } var info = Ui.Col(Ui.Text(r.What), Ui.Text($"{r.Started:HH:mm}{(r.Failed > 0 ? $"   ·   {Human.Count(r.Failed, "problem")}" : "")}{(r.Skipped > 0 ? $"   ·   {r.Skipped} skipped" : "")}{(r.Unfinished ? "   ·   not finished" : r.Undone is not null ? "   ·   undone" : "")}", r.Failed > 0 ? "bad" : "sec", small: true)); var b = new Button { Content = info, Style = Ui.S("Flat"), Height = 46, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new(8, 0, 8, 0) }; b.Click += (_, _) => { sel = r.Id; Paint(); Detail(r); }; bs.Add((b, r.Id)); list.Children.Add(b); } Paint(); Detail(recs.First(r => r.Id == sel));
        }
        var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; later.Tick += (_, _) => { later.Stop(); Fill(); }; search.TextChanged += (_, _) => { later.Stop(); later.Start(); }; again = Fill; Fill(); Over.Show(g);
    }

    // ---- shelf ----
    public void ShowShelf()
    {
        var host = new StackPanel { Width = 620 }; Action? close = null; var shelf = Settings.I.Shelf;
        void Fill()
        {
            host.Children.Clear(); host.Children.Add(Ui.Title("Shelf")); host.Children.Add(Ui.Text("Collect files from different folders here, then move or copy them all at once. They stay where they are until you do.", "sec", wrap: true).M(0, 6, 0, 12)); var l = new StackPanel(); foreach (var p in shelf.Take(500)) { var d = new DockPanel { Margin = new(0, 1, 0, 1) }; d.Children.Add(Ui.Icon("\uE8BB", () => { shelf.Remove(p); Done(); }, "Take it off the shelf").Dock(Dock.Right)); d.Children.Add(Ui.Col(Ui.Text(PathX.Name(p)), Ui.Text(PaneView.Shown(PathX.Parent(p) ?? ""), "faint", small: true))); l.Children.Add(d); } var sv = Ui.Scroll(l); sv.MaxHeight = 380; host.Children.Add(sv); if (shelf.Count == 0) { host.Children.Add(Ui.Text("The shelf is empty. Drag files onto it in the sidebar, or press Ctrl+Shift+S.", "faint", wrap: true)); return; } string to = T.Path; bool ok = to != PathX.ThisPc; var mv = Ui.Btn($"Move all to {T.Title}", () => Send(true), "Primary"); var cp = Ui.Btn($"Copy all to {T.Title}", () => Send(false)); mv.IsEnabled = cp.IsEnabled = ok; host.Children.Add(Ui.Row(mv, cp.M(8), Ui.Btn("Empty the shelf", () => { shelf.Clear(); Done(); }, "Flat").M(8)).M(0, 14)); void Send(bool move) { var all = shelf.ToArray(); shelf.Clear(); Settings.I.Save(); Sidebar(); close!(); Transfer(all, to, move); }
        }
        void Done() { Settings.I.Save(); Sidebar(); Fill(); } Fill(); close = Over.Show(host);
    }

    // ---- bulk rename ----
    private void BulkRename()
    {
        if (T.Path == PathX.ThisPc) return; var files = Sel.Count > 0 ? Sel : T.Items.ToList(); if (files.Count == 0) return; var r = new RenameRules { Digits = Math.Max(2, files.Count.ToString().Length) }; var g = new Grid { Width = Math.Min(960, ActualWidth - 90), Height = Math.Min(600, ActualHeight - 110) }; g.ColumnDefinitions.Add(new() { Width = new(320) }); g.ColumnDefinitions.Add(new()); var others = T.Items.Where(e => !files.Contains(e)).Select(e => e.Name).ToList(); List<(Entry entry, string name, string? problem)> plan = new(); var lb = new ListBox { Background = Brushes.Transparent, BorderThickness = new(0), ItemContainerStyle = _log.ItemContainerStyle, FontSize = Themes.Current.TextSize }; ScrollViewer.SetHorizontalScrollBarVisibility(lb, ScrollBarVisibility.Disabled); var sum = Ui.Text("", "sec", small: true, wrap: true); Button go = null!; Action close = () => { };
        void Fill() { plan = r.Preview(files, T.Spec.Flat ? Array.Empty<string>() : others); lb.ItemsSource = plan.Select(p => new Shown(p.entry.Name, p.name, p.problem)).ToList(); int n = plan.Count(p => p.problem is null && p.name != p.entry.Name), bad = plan.Count(p => p.problem is not null); sum.Text = bad > 0 ? $"{Human.Count(bad, "name")} can't be used, so those files stay as they are." : ""; go.Content = n == 0 ? "Nothing to rename" : $"Rename {Human.Count(n, "file")}"; go.IsEnabled = n > 0; }
        TextBox Box(string v, Action<string> set) { var b = new TextBox { Text = v, Width = 185 }; b.TextChanged += (_, _) => { set(b.Text); Fill(); }; return b; } go = Ui.Btn("", async () => { var p = plan; close(); var (done, failed) = await Task.Run(() => RenameRules.Run(p)); T.Load(true); if (failed.Count > 0) { foreach (var (n, w) in failed) Log.Warn($"Couldn't rename {n}. {w}"); Toast($"Renamed {done.Count}, {failed.Count} couldn't be. The log says why.", "warn"); } else { Log.Good($"Renamed {Human.Count(done.Count, "file")}"); Toast($"Renamed {Human.Count(done.Count, "file")}.", action: "Undo", go: UndoLast); } }, "Primary");
        var left = Ui.Col(Ui.Title("Bulk rename").M(0, 0, 0, 8), Ui.Field("Find", Box("", v => r.Find = v), 110), Ui.Field("Replace with", Box("", v => r.Replace = v), 110), Ui.Check("Find is a pattern (regex)", false, v => { r.Pattern = v; Fill(); }), Ui.Head("Or a whole new name"), Ui.Field("New name", Box("", v => r.NewName = v), 110), Ui.Note("# becomes the number: Holiday # gives Holiday 001"), Ui.Field("Start at", Box("1", v => r.Start = int.TryParse(v, out var x) ? x : 1), 110), Ui.Field("Digits", Box(r.Digits.ToString(), v => r.Digits = int.TryParse(v, out var x) ? x : 1), 110), Ui.Head("Around the name"), Ui.Field("Before", Box("", v => r.Before = v), 110), Ui.Field("After", Box("", v => r.After = v), 110), Ui.Field("Capitals", Ui.Drop(new[] { ("", "As they are"), ("lower", "all lower case"), ("upper", "ALL CAPITALS"), ("title", "Each Word") }, "", v => { r.Case = v; Fill(); }, 185), 110), sum.M(0, 8), Ui.Row(go, Ui.Btn("Cancel", () => close(), "Flat").M(8)).M(0, 10)); g.Children.Add(Ui.Scroll(left)); var rb = new Border { Child = lb, BorderThickness = new(1, 0, 0, 0), Margin = new(14, 0, 0, 0) }.Res(BorderBrushProperty, "c.line"); g.Children.Add(rb.At(0, 1));
        lb.ItemTemplate = Made<Shown>(s => { var c = Ui.Col(Ui.Text(s.Old, s.New == s.Old ? "faint" : "sec", small: true), Ui.Text(s.New, s.Problem is null ? s.New == s.Old ? "faint" : "text" : "bad")); if (s.Problem is { } p) c.Children.Add(Ui.Text(p, "bad", small: true, wrap: true)); return c.M(0, 3, 0, 3); }); Fill(); close = Over.Show(g);
    }
    private sealed record Shown(string Old, string New, string? Problem);

    // ---- quick preview ----
    /// <summary>A window as big as the picture needs, and never more than about three quarters of Orbit's, over the files as they are.</summary>
    public void QuickLook(PaneView p)
    {
        if (p.Tab.Path == PathX.ThisPc) return; const double bar = 36; Entry? now = null; var box = new PreviewBox { Fill = true }; var name = Ui.Text(""); var info = Ui.Text("", "sec", small: true); Action close = () => { };
        var head = new DockPanel { Height = bar, Margin = new(14, 0, 4, 0) }; var x = Ui.Icon("\uE8BB", () => close(), "Close (Space or Esc)"); x.FontSize = 10; x.Focusable = false; var o = Ui.Icon("\uE8A7", () => Enter(), "Open (Enter)"); o.FontSize = 13; o.Focusable = false; head.Children.Add(x.Dock(Dock.Right)); head.Children.Add(o.Dock(Dock.Right)); head.Children.Add(info.M(14, 0, 8).Dock(Dock.Right)); head.Children.Add(name);
        var d = new DockPanel(); d.Children.Add(head.Dock(Dock.Top)); d.Children.Add(box); var card = Ui.Card(d, 0); card.Focusable = true; card.FocusVisualStyle = null; card.ClipToBounds = false; card.Visibility = Visibility.Hidden; Fit(420, 220); card.Visibility = Visibility.Hidden;
        void Fit(double w, double h) { double mw = ActualWidth * 0.76, mh = ActualHeight * 0.78 - bar, k = Math.Min(1, Math.Min(mw / w, mh / h)); To(FrameworkElement.WidthProperty, Math.Max(Math.Min(380, mw), Math.Round(w * k)) + 2); To(FrameworkElement.HeightProperty, Math.Max(Math.Min(120, mh), Math.Round(h * k)) + bar + 2); card.Visibility = Visibility.Visible; }
        // the window grows or shrinks along with one picture fading into the next
        void To(DependencyProperty p2, double v) { double from = (double)card.GetValue(p2); if (card.Visibility != Visibility.Visible || double.IsNaN(from) || !PreviewBox.Moves) { card.BeginAnimation(p2, null); card.SetValue(p2, v); return; } if (Math.Abs(from - v) < 1) { card.BeginAnimation(p2, null); card.SetValue(p2, v); return; } card.BeginAnimation(p2, new System.Windows.Media.Animation.DoubleAnimation(from, v, PreviewBox.Fade) { EasingFunction = PreviewBox.Ease }); }
        box.Sized += Fit; box.Resolution += (w, h) => { if (now is { } e) name.Text = $"{w} × {h}   {e.Name}"; };
        void Now() { now = p.Tab.Items.ElementAtOrDefault(p.Tab.Focus); long z = now is null ? -1 : p.Tab.SizeOf(now); name.Text = now?.Name ?? ""; info.Text = now is null ? "" : $"{(z >= 0 ? Human.Size(z) + "   ·   " : "")}{p.Tab.Focus + 1:N0} of {p.Tab.Items.Count:N0}"; box.Show(now, 2600, true); box.Soon(new[] { Key.Right, Key.Down, Key.Left, Key.Up }.Select(k => p.Tab.Items.ElementAtOrDefault(p.View.Beside(k))), 2600); }
        void Step(int by) => To2(p.Tab.Focus + by); void To2(int i) { if (i < 0 || i >= p.Tab.Items.Count || i == p.Tab.Focus) return; p.View.Pick(i); p.View.BringIntoView(i); Now(); } void Enter() { if (now is { } e) { close(); Open(p, e); } }
        card.PreviewKeyDown += (_, e) => { switch (e.Key) { case Key.Space: close(); break; case Key.Right or Key.Down or Key.Left or Key.Up: To2(p.View.Beside(e.Key)); break; case Key.Enter: Enter(); break; default: return; } e.Handled = true; }; card.MouseWheel += (_, e) => Step(-Math.Sign(e.Delta));
        close = Over.Show(card, () => { box.Stop(); p.View.Focus(); }, card: false, dark: false); Dispatcher.BeginInvoke(() => card.Focus(), DispatcherPriority.ContextIdle); Now();
    }
}

/// <summary>The bar at the bottom: green for what's done, with a red mark wherever a file couldn't be.</summary>
internal sealed class ProgressStrip : FrameworkElement
{
    private double _f; private double[] _marks = Array.Empty<double>();
    public void Set(double f, double[] marks) { if (Math.Abs(f - _f) < 0.0004 && marks.Length == _marks.Length && (f > 0) == (_f > 0)) return; _f = f; _marks = marks; InvalidateVisual(); }
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; Brush B(string k) => (Brush)Application.Current.Resources["c." + k]; d.DrawRectangle(B("line2"), null, new Rect(0, 0, w, h)); if (_f <= 0) return;
        d.DrawRectangle(B("progress"), null, new Rect(0, 0, w * Math.Min(1, _f), h)); double last = -9; foreach (double m in _marks) { double x = Math.Clamp(Math.Round(w * m) - 4, 0, w - 4); if (x - last < 2) continue; last = x; d.DrawRectangle(B("danger"), null, new Rect(x, 0, 4, h)); }
    }
}
internal static class WrapX { public static TextBlock Wrap(this TextBlock t) { t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; return t; } }
