using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Orbit.App.Platform;
using Orbit.Core;

namespace Orbit.App.UI;

public sealed partial class MainWindow
{
    private Tab T => Active.Tab;
    private List<Entry> Sel => T.Path == PathX.ThisPc ? new() : T.SelectedEntries();

    // ---- menus ----
    private object[] FileItems() => new object[]
    {
        Ui.Item("New folder", NewFolder, "Ctrl+Shift+N", "\uE8F4"), Ui.Item("New text file", NewText), new Separator(), Ui.Item("New tab", () => Active.AddTab(Settings.I.SpecFor(PathX.ThisPc)), "Ctrl+T"), Ui.Item("Close tab", () => Active.CloseTab(), "Ctrl+W"), Ui.Item("Reopen closed tab", Active.ReopenTab, "Ctrl+Shift+T"), new Separator(),
        Ui.Item("Rename", RenameSelected, "F2", "\uE8AC", enabled: Sel.Count > 0), Ui.Item("Delete", () => Delete(), "Del", "\uE74D", enabled: Sel.Count > 0), Ui.Item("Properties", ShowProperties, "Alt+Enter", enabled: Sel.Count > 0), new Separator(), Ui.Item("Open this folder in File Explorer", () => Shell.ShowInExplorer(T.Path), enabled: PathX.IsLocal(T.Path)), Ui.Item("Open a terminal here", () => Shell.Terminal(T.Path), enabled: PathX.IsLocal(T.Path)), new Separator(), Ui.Item("Quit Orbit", Quit, "Ctrl+Q"),
    };
    private object[] EditItems() => new object[]
    {
        Ui.Item("Undo", UndoLast, "Ctrl+Z", "\uE7A7"), new Separator(), Ui.Item("Cut", () => CopyCut(true), "Ctrl+X", "\uE8C6", enabled: Sel.Count > 0), Ui.Item("Copy", () => CopyCut(false), "Ctrl+C", "\uE8C8", enabled: Sel.Count > 0), Ui.Item("Paste", Paste, "Ctrl+V", "\uE77F"), Ui.Item("Copy path", CopyPath, "Ctrl+Shift+C", enabled: Sel.Count > 0), new Separator(),
        Ui.Item("Select all", Active.View.SelectAll, "Ctrl+A"), Ui.Item("Select none", () => { T.Selected.Clear(); Active.Update(); }, "Ctrl+D"), Ui.Item("Invert selection", Active.View.Invert, "Ctrl+I"), new Separator(), Ui.Item("Add to shelf", () => AddToShelf(Sel.Select(e => e.Path)), "Ctrl+Shift+S", "\uE7B8", enabled: Sel.Count > 0), Ui.Item("Filter this folder", Active.FocusFilter, "Ctrl+F", "\uE71C"), Ui.Item("Search in subfolders too", SearchDeep, "Ctrl+Shift+F", "\uE721"),
    };
    private object[] ViewItems()
    {
        var s = T.Spec; MenuItem V(string n, ViewMode m, int size, string keys) => Ui.Item(n, () => Active.SetView(m, size), keys, on: s.View == m && (m != ViewMode.Icons || s.IconSize == size));
        MenuItem So(string n, string k) => Ui.Item(n, () => { s.Sort = k; T.Resort(); }, on: s.Sort == k); MenuItem G(string n, string k) => Ui.Item(n, () => { s.Group = k; T.Resort(); }, on: s.Group == k); var i = Settings.I;
        return new object[]
        {
            V("Details", ViewMode.Details, 0, "Ctrl+1"), V("List", ViewMode.List, 0, "Ctrl+2"), V("Small pictures", ViewMode.Icons, 64, "Ctrl+3"), V("Medium pictures", ViewMode.Icons, 96, "Ctrl+4"), V("Large pictures", ViewMode.Icons, 160, "Ctrl+5"), V("Extra large pictures", ViewMode.Icons, 256, "Ctrl+6"), new Separator(),
            Ui.Sub("Sort by", "\uE8CB", So("Name", "name"), So("Date modified", "date"), So("Type", "type"), So("Size", "size"), So("Number of items", "items"), new Separator(), Ui.Item("Reversed", () => { s.Desc = !s.Desc; T.Resort(); }, on: s.Desc), Ui.Item("Folders first", () => { s.FoldersFirst = !s.FoldersFirst; T.Resort(); }, on: s.FoldersFirst)), Ui.Sub("Group by", "\uF168", G("Nothing", ""), G("Name", "name"), G("Date", "date"), G("Type", "type"), G("Size", "size")), new Separator(),
            Ui.Item("List columns fill the width", () => { s.Widths.Remove("list"); Active.View.Refresh(); }, on: !s.Widths.ContainsKey("list"), enabled: s.View == ViewMode.List), Ui.Item("Flat view (everything in subfolders)", Active.ToggleFlat, "Ctrl+G", on: s.Flat, enabled: T.Path != PathX.ThisPc), Ui.Item("Folder sizes", () => { s.Sizes = !s.Sizes; T.Resort(); }, on: s.Sizes), Ui.Item("Hidden files", ToggleHidden, "Ctrl+.", on: s.Hidden), Ui.Item("File extensions", () => { s.Extensions = !s.Extensions; T.Resort(); }, on: s.Extensions), new Separator(), Ui.Sub("Save this view", "\uE74E", SaveViewItems()), new Separator(),
            Ui.Item("Left bar", ToggleSidebar, "Ctrl+B", on: i.Sidebar), Ui.Item("Preview panel", TogglePreview, "Alt+P", on: i.Preview), Ui.Item("Log", ToggleLog, "Ctrl+L", on: LogOpen), Ui.Item("Full screen", FullScreen, "F11", on: _full),
        };
    }
    /// <summary>A view is everything about how a folder looks: the kind, sizes, sorting, grouping, columns and what's shown.</summary>
    public object[] SaveViewItems()
    {
        var s = T.Spec; string at = T.Path; var i = Settings.I; bool own = i.ViewOf(at) is not null; var l = new List<object>
        {
            Ui.Item("As the default for all folders", () => { i.Default = s.Copy(); i.Default.Path = PathX.ThisPc; i.Save(); int n = i.FolderViews.Count; Toast("Every folder now opens like this" + (n > 0 ? $", except {Human.Count(n, "folder")} with a view of {(n == 1 ? "its" : "their")} own." : ".")); }),
            Ui.Item($"Only for {T.Title}", () => { i.SaveView(at, s); Toast($"{T.Title} always opens like this now."); }, on: own && s.LooksLike(i.ViewOf(at)!)),
        };
        if (own) l.Add(Ui.Item($"Forget the view of {T.Title}", () => { i.ForgetView(at); Active.UseSaved(); Toast($"{T.Title} uses the default view again."); }));
        l.Add(new Separator()); l.Add(Ui.Item("Go back to the saved view", Active.UseSaved, enabled: !s.LooksLike(i.SpecFor(at)))); return l.ToArray();
    }
    private void ToggleHidden() { T.Spec.Hidden = !T.Spec.Hidden; T.Resort(); }
    private object[] PaneItems()
    {
        var l = new List<object> { Ui.Item("Add a pane", () => AddPane(), "Ctrl+N", "\uE710"), Ui.Item("Close this pane", () => ClosePane(Active), "Ctrl+Shift+W", enabled: Panes.Count > 1), Ui.Item("Next pane", () => CyclePane(1), "Ctrl+Tab", enabled: Panes.Count > 1), new Separator(), Ui.Item("Compare with the next pane", CompareNext, "Ctrl+K", "\uE89A", enabled: Panes.Count > 1), Ui.Item("Open this folder in the next pane", () => { var p = Next(); if (p is not null) p.Tab.Go(T.Path); }, enabled: Panes.Count > 1), new Separator(), Ui.Item("Set as home screen", SetHome, glyph: "\uE80F"), Ui.Item("Go to home screen", () => { if (Settings.I.Home is { } h) OpenLayout(h); else Toast("Arrange your panes, then choose Set as home screen."); }, "Alt+Home"), new Separator(), Ui.Item("Save these panes as a layout…", SaveLayout, "Ctrl+S") };
        foreach (var x in Settings.I.Layouts) l.Add(Ui.Item(x.Name, () => OpenLayout(x), glyph: "\uE8A9")); return l.ToArray();
    }
    private object[] ToolItems() => new object[] { Ui.Item("Bulk rename…", () => BulkRename(), "Ctrl+M", "\uE8AC", enabled: Sel.Count > 0 || T.Items.Count > 0), Ui.Item("Shelf", ShowShelf, "Ctrl+Shift+D", "\uE7B8"), Ui.Item("History", () => ShowHistory(), "Ctrl+H", "\uE81C"), new Separator(), Ui.Item("Settings", () => ShowSettings(), "Ctrl+,", "\uE713"), Ui.Item("Keyboard shortcuts", ShowKeys, "F1", "\uE765"), Ui.Item("Check for updates", () => ShowSettings("Updates")) };

    public void FileMenu(PaneView p)
    {
        Activate(p); var sel = Sel; var m = new ContextMenu(); void A(object o) => m.Items.Add(o); bool one = sel.Count == 1, local = sel.All(e => PathX.IsLocal(e.Path));
        if (T.Path == PathX.ThisPc) { if (T.SelectedEntries().FirstOrDefault() is { } d) { A(Ui.Item("Open", () => Open(p, d))); A(Ui.Item("Open in new tab", () => { p.AddTab(Settings.I.SpecFor(d.Path)); })); A(Ui.Item("Open in new pane", () => AddPane(d.Path))); A(Ui.Item("Pin", () => Pin(d.Path, true), glyph: "\uE718")); if (PathX.IsLocal(d.Path)) A(Ui.Item("Properties", () => Shell.Properties(d.Path))); m.IsOpen = true; } return; }
        if (sel.Count > 0)
        {
            var e = sel[0];
            if (one) { A(Ui.Item("Open", () => Open(p, e), "Enter")); if (e.IsDir) { A(Ui.Item("Open in new tab", () => { p.AddTab(Settings.I.SpecFor(e.Path)); })); A(Ui.Item("Open in new pane", () => AddPane(e.Path))); A(Settings.I.Pinned.Any(x => PathX.Same(x, e.Path)) ? Ui.Item("Unpin", () => Pin(e.Path, false), glyph: "\uE77A") : Ui.Item("Pin", () => Pin(e.Path, true), glyph: "\uE718")); } else { A(Ui.Item("Preview", () => QuickLook(p), "Space")); if (local) A(Ui.Item("Open with…", () => Shell.OpenWith(e.Path))); if (T.Spec.Flat) A(Ui.Item("Show in its folder", () => T.Go(PathX.Parent(e.Path)!, e.Path))); } A(new Separator()); }
            A(Ui.Item("Cut", () => CopyCut(true), "Ctrl+X", "\uE8C6")); A(Ui.Item("Copy", () => CopyCut(false), "Ctrl+C", "\uE8C8")); if (one && e.IsDir && CanPaste()) A(Ui.Item("Paste into this folder", () => PasteInto(e.Path)));
            var to = Panes.Where(x => x != p && x.Tab.Path != PathX.ThisPc).Select(x => x.Tab.Path).Concat(Settings.I.Pinned).Distinct().Where(x => !PathX.Same(x, T.Path)).Take(14).ToList();
            if (to.Count > 0) { var paths = sel.Select(x => x.Path).ToArray(); A(Ui.Sub("Move to", "\uE8DE", to.Select(x => (object)Ui.Item(PaneView.Shown(x), () => Transfer(paths, x, true))).ToArray())); A(Ui.Sub("Copy to", "\uF413", to.Select(x => (object)Ui.Item(PaneView.Shown(x), () => Transfer(paths, x, false))).ToArray())); }
            A(Ui.Item("Add to shelf", () => AddToShelf(sel.Select(x => x.Path)), "Ctrl+Shift+S", "\uE7B8")); A(new Separator()); A(Ui.Item(one ? "Rename" : "Bulk rename…", RenameSelected, "F2", "\uE8AC")); A(Ui.Item("Delete", () => Delete(), "Del", "\uE74D")); A(Ui.Item("Copy path", CopyPath, "Ctrl+Shift+C")); A(new Separator()); A(Ui.Item("Properties", ShowProperties, "Alt+Enter")); if (local) A(Ui.Item("Windows' own menu…", () => Shell.WindowsMenu(sel.Select(x => x.Path).ToList(), this)));
        }
        else { foreach (var i in ViewItems().Take(9)) A(i); A(Ui.Sub("Save this view", "\uE74E", SaveViewItems())); A(new Separator()); A(Ui.Item("Paste", Paste, "Ctrl+V", "\uE77F", enabled: CanPaste())); A(Ui.Item("New folder", NewFolder, "Ctrl+Shift+N", "\uE8F4")); A(Ui.Item("Refresh", () => T.Load(), "F5")); A(Ui.Item("Pin this folder", () => Pin(T.Path, true), glyph: "\uE718")); if (PathX.IsLocal(T.Path)) A(Ui.Item("Properties", () => Shell.Properties(T.Path))); }
        m.IsOpen = true;
    }

    // ---- doing things ----
    public void GoTo(PaneView p, string path)
    {
        if (path.Length == 0) return; if (path.Equals("This PC", StringComparison.OrdinalIgnoreCase)) path = PathX.ThisPc;
        if (PathX.IsLocal(path)) { try { if (path.Length == 2 && path[1] == ':') path += "\\"; if (!Path.IsPathRooted(path) && PathX.IsLocal(p.Tab.Path)) path = Path.Combine(p.Tab.Path, path); path = Path.GetFullPath(path); if (File.Exists(path)) { p.Tab.Go(Path.GetDirectoryName(path)!, path); return; } if (!Directory.Exists(path)) { Toast($"There's no folder at {path}.", "warn"); return; } } catch { Toast("That isn't a folder path.", "warn"); return; } }
        p.Tab.Go(path);
    }
    public async void Open(PaneView p, Entry e)
    {
        if (e.IsDir) { p.Tab.Go(e.Path); return; }
        if (PathX.IsLocal(e.Path)) { if (Shell.Open(e.Path) is { } bad) Toast(bad, "warn"); return; }
        // a phone's file is copied to a temporary folder first
        string dir = Path.Combine(Path.GetTempPath(), "Orbit"), to = Path.Combine(dir, NameRules.Fix(e.Name, "C:\\")); Toast($"Fetching {e.Name}…");
        try { await Task.Run(() => { Directory.CreateDirectory(dir); if (File.Exists(to)) File.Delete(to); using var s = Fs.For(e.Path).OpenRead(e.Path); Fs.Local.Write(to, s, Math.Max(0, e.Size), e.Modified, default); }); if (Shell.Open(to) is { } bad) Toast(bad, "warn"); } catch (Exception x) { Toast(Reasons.Explain(x, e.Path).Text, "warn"); }
    }
    public void Transfer(IEnumerable<string> what, string to, bool move, string? by = null)
    {
        var l = what.Distinct().ToList(); if (l.Count == 0 || to == PathX.ThisPc) return;
        Engine.I.Add(new JobSpec { Kind = move ? JobKind.Move : JobKind.Copy, Sources = l, Dest = to, FullCheck = Settings.I.FullCheck, CleanFolders = Settings.I.CleanFolders, By = by });
    }
    private void CopyCut(bool cut) { var s = Sel; if (s.Count == 0) return; if (Clips.Put(s.Select(e => e.Path).ToArray(), cut)) Toast($"{Human.Count(s.Count, "item")} {(cut ? "cut" : "copied")}. Click another pane and paste."); }
    private bool CanPaste() { try { return Clips.Read(Clipboard.GetDataObject()!).Length > 0; } catch { return false; } }
    private void Paste() { if (T.Path != PathX.ThisPc) PasteInto(T.Path); }
    private void PasteInto(string folder) { try { var d = Clipboard.GetDataObject(); if (d is null) return; var w = Clips.Read(d); if (w.Length == 0) { Toast("There are no files on the clipboard."); return; } bool cut = Clips.IsCut(d); Transfer(w, folder, cut); if (cut) Clips.ClearCut(); } catch (Exception e) { Toast("The clipboard is busy: " + e.Message, "warn"); } }
    private void CopyPath() { try { Clipboard.SetText(string.Join("\r\n", Sel.Select(e => e.Path))); Toast("Copied."); } catch { } }

    private async void Delete()
    {
        var s = Sel; if (s.Count == 0) return; bool remote = PathX.IsRemote(s[0].Path); string what = s.Count == 1 ? $"\"{s[0].Name}\"" : Human.Count(s.Count, "item");
        if (remote) { if (!await Over.Ask($"Delete {what} from the phone?", "The phone has no Recycle Bin Orbit can use, so this is for good and can't be undone.", "Delete for good", true, more: Going(s))) return; }
        else if (Settings.I.ConfirmDelete && !await Over.Ask($"Delete {what}?", (s.Count == 1 ? "It goes" : "They go") + " to the Recycle Bin, where you can get " + (s.Count == 1 ? "it" : "them") + " back.", "Send to Recycle Bin", true, more: Going(s))) return;
        Engine.I.Add(new JobSpec { Kind = JobKind.Delete, Sources = s.Select(e => e.Path).ToList() });
    }
    /// <summary>What's about to be deleted: the first few, with their pictures, and how much it comes to.</summary>
    private FrameworkElement Going(List<Entry> s)
    {
        var l = new StackPanel(); foreach (var e in s.Take(6))
        {
            var im = new Image { Width = 28, Height = 28 }; var g = new FileMark(e, 24); var pic = new Grid { Width = 34, Height = 30 }; pic.Children.Add(g); pic.Children.Add(im);
            void Get() { if (Thumbs.Wants(e, 64) && Thumbs.Get(e, 64) is { } i) { im.Source = i; g.Visibility = Visibility.Collapsed; } } Get(); void On(string p) { if (p == e.Path) Dispatcher.BeginInvoke(Get); } Thumbs.Ready += On; pic.Unloaded += (_, _) => Thumbs.Ready -= On;
            long z = T.SizeOf(e); var d = new DockPanel { Margin = new(8, 2, 10, 2) }; d.Children.Add(pic.Dock(Dock.Left)); d.Children.Add(Ui.Text(z >= 0 ? Human.Size(z) : "", "sec", small: true).M(12).Dock(Dock.Right)); d.Children.Add(Ui.Text(e.Name).M(8)); l.Children.Add(d);
        }
        if (s.Count > 6) l.Children.Add(Ui.Text($"and {s.Count - 6:N0} more", "sec", small: true).M(50, 4, 0, 2)); return new Border { Child = l, Padding = new(0, 5, 0, 5) }.Res(Border.BackgroundProperty, "c.select").Res(Border.CornerRadiusProperty, "r.control");
    }
    private async void NewFolder()
    {
        if (T.Path == PathX.ThisPc) return; string at = T.Path; string name = NameRules.Free("New folder", true, n => T.Items.Any(e => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));
        if (await Over.AskText("New folder", "In " + PaneView.Shown(at), name, "Create", v => NameRules.Problem(v, at)) is not { } n2) return;
        try { await Task.Run(() => { string p = PathX.Join(at, n2); if (Fs.For(at).Stat(p) is not null) throw new FileProblem(Why.Name, "There's already something with that name here."); Fs.For(at).CreateFolder(p); }); T.PickNext(PathX.Join(at, n2)); T.Load(true); Log.Good("Made the folder " + PathX.Join(at, n2)); } catch (Exception e) { Toast(Reasons.Explain(e).Text, "warn"); }
    }
    private void NewText() { if (!PathX.IsLocal(T.Path)) return; try { string n = NameRules.Free("New text file.txt", false, x => File.Exists(Path.Combine(T.Path, x))); using (File.Create(Path.Combine(T.Path, n))) { } T.PickNext(Path.Combine(T.Path, n)); T.Load(true); } catch (Exception e) { Toast(Reasons.Explain(e).Text, "warn"); } }
    private void RenameSelected() { if (Sel.Count > 1) BulkRename(); else Active.Rename(); }
    public async void RenameOne(PaneView p, Entry e, string name)
    {
        if (NameRules.Problem(name, PathX.Parent(e.Path)!) is { } bad) { Toast(bad, "warn"); return; } string to = PathX.Join(PathX.Parent(e.Path)!, name);
        try { await Task.Run(() => { if (!PathX.Same(e.Path, to) && Fs.For(to).Stat(to) is not null) throw new FileProblem(Why.Name, $"There's already something called {name} here."); Fs.For(e.Path).Rename(e.Path, name); }); History.Note(JobKind.Rename, new() { new(e.Path, to) }); Log.Good($"Renamed: {e.Name} → {name}"); p.Tab.PickNext(to); p.Tab.Load(true); } catch (Exception x) { Toast(Reasons.Explain(x, e.Path).Text, "warn"); }
    }
    private void ShowProperties() { foreach (var e in Sel.Take(5)) if (PathX.IsLocal(e.Path)) Shell.Properties(e.Path); else Toast($"{e.Name}\n{Kinds.Type(e)}, {Human.Size(e.Size)}\n{e.Modified:g}"); }
    public void UndoLast() { var r = History.All().FirstOrDefault(x => x.Spec.UndoOf is null && x.Undone is null && !x.Unfinished && x.Done > 0); if (r is null) { Toast("There's nothing to undo."); return; } UndoJob(r); }
    public async void UndoJob(JobRecord r) { var (spec, why) = History.Undo(r); if (spec is null) { Toast(why); return; } if (await Over.Ask($"Undo this?", $"{r.What}, {r.Started:d MMMM HH:mm}. " + (r.Spec.Kind == JobKind.Copy ? "The copies go to the Recycle Bin." : "Everything goes back where it was."), "Undo")) Engine.I.Add(spec); }
    private void SearchDeep() { if (!T.Spec.Flat) Active.ToggleFlat(); Active.FocusFilter(); }
    internal void ToggleSidebar() { Settings.I.Sidebar = !Settings.I.Sidebar; _sideBox.Visibility = Settings.I.Sidebar ? Visibility.Visible : Visibility.Collapsed; Settings.I.Save(); ShowBar(); }
    private void TogglePreview() { Settings.I.Preview = !Settings.I.Preview; _preview.Visibility = Settings.I.Preview ? Visibility.Visible : Visibility.Collapsed; Settings.I.Save(); _previewed = null; if (Settings.I.Preview) ShowPreview(); else _previewBox.Stop(); }
    private void SetHome() { Settings.I.Home = Layout("Home"); Settings.I.SaveNow(); Toast("Orbit will open with these panes and folders."); }
    private async void SaveLayout() { if (await Over.AskText("Save these panes as a layout", "It keeps the panes, tabs, folders and views, and appears in the sidebar.", "Layout " + (Settings.I.Layouts.Count + 1), "Save", v => v.Length == 0 ? "Give it a name." : null) is not { } n) return; Settings.I.Layouts.RemoveAll(l => l.Name == n); Settings.I.Layouts.Add(Layout(n)); Settings.I.Save(); Sidebar(); }
    private PaneView? Next() => Panes.Count < 2 ? null : Panes[(Panes.IndexOf(Active) + 1) % Panes.Count];
    private void CompareNext() { var o = Next(); if (o is null) return; var (a, b) = Compare.Folders(T.Items, T.Path, o.Tab.Items, o.Tab.Path); T.Marks = a; o.Tab.Marks = b; Active.Update(); o.Update(); }
    public void StopComparing() { foreach (var p in Panes) if (p.Tab.Marks is not null) { p.Tab.Marks = null; p.Update(); } }
    public void AddToShelf(IEnumerable<string> what) { int n = 0; foreach (var p in what) if (!Settings.I.Shelf.Contains(p)) { Settings.I.Shelf.Add(p); n++; } if (n == 0) return; Settings.I.Save(); Sidebar(); Toast($"{Human.Count(n, "item")} added to the shelf."); }
    public void Quit() { Quitting = !Engine.I.Busy; if (Settings.I.Background) Quitting = true; Close(); }

    // ---- the keyboard ----
    private void Keys(object s, KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key; var m = Keyboard.Modifiers; bool c = m.HasFlag(ModifierKeys.Control), sh = m.HasFlag(ModifierKeys.Shift), alt = m.HasFlag(ModifierKeys.Alt), typing = Keyboard.FocusedElement is TextBox;
        if (Over.Any) { if (k == Key.Escape || k == Key.F1 && _keysOpen) { Over.Escape(); e.Handled = true; } return; }
        Action? a = (c, sh, alt, k) switch
        {
            (true, false, false, Key.Tab) => () => CyclePane(1), (true, true, false, Key.Tab) => () => CyclePane(-1), (true, false, false, Key.PageDown) => () => Active.NextTab(1), (true, false, false, Key.PageUp) => () => Active.NextTab(-1),
            (true, false, false, Key.T) => () => Active.AddTab(Settings.I.SpecFor(PathX.ThisPc)), (true, false, false, Key.W) => () => Active.CloseTab(), (true, true, false, Key.T) => Active.ReopenTab, (true, false, false, Key.N) => () => AddPane(), (true, true, false, Key.W) => () => ClosePane(Active),
            (true, false, false, Key.F) or (false, false, false, Key.F3) => Active.FocusFilter, (true, true, false, Key.F) => SearchDeep, (false, false, true, Key.D) or (false, false, false, Key.F4) => Active.EditPath, (true, false, false, Key.L) => ToggleLog, (true, false, false, Key.H) => () => ShowHistory(), (true, false, false, Key.OemComma) => () => ShowSettings(), (false, false, false, Key.F1) => ShowKeys, (false, false, false, Key.F11) => FullScreen, (false, false, false, Key.F5) or (true, false, false, Key.R) => () => T.Load(),
            (true, false, false, Key.B) => ToggleSidebar, (false, false, true, Key.P) => TogglePreview, (false, false, true, Key.Left) => T.Back, (false, false, true, Key.Right) => T.Forward, (false, false, true, Key.Up) => T.Up, (false, false, true, Key.Home) => () => { if (Settings.I.Home is { } h) OpenLayout(h); }, (true, false, false, Key.Q) => Quit, (true, true, false, Key.D) => ShowShelf, (true, false, false, Key.S) => SaveLayout, (true, false, false, Key.K) => CompareNext,
            _ => null,
        };
        if (a is null && !typing) a = (c, sh, alt, k) switch
        {
            (true, false, false, Key.C) => () => CopyCut(false), (true, false, false, Key.X) => () => CopyCut(true), (true, false, false, Key.V) => Paste, (true, true, false, Key.C) => CopyPath, (true, false, false, Key.Z) => UndoLast, (true, false, false, Key.A) => Active.View.SelectAll, (true, false, false, Key.D) => () => { T.Selected.Clear(); Active.Update(); }, (true, false, false, Key.I) => Active.View.Invert, (true, true, false, Key.S) => () => AddToShelf(Sel.Select(x => x.Path)), (true, false, false, Key.G) => Active.ToggleFlat, (true, false, false, Key.M) => () => BulkRename(),
            (true, false, false, Key.OemPeriod) => ToggleHidden, (false, _, false, Key.Delete) => () => Delete(), (false, false, false, Key.F2) => RenameSelected, (true, true, false, Key.N) or (false, false, false, Key.F7) => NewFolder, (false, false, false, Key.Back) => T.Up, (false, false, true, Key.Enter) => ShowProperties, (false, true, false, Key.F10) or (false, false, false, Key.Apps) => () => FileMenu(Active), (false, false, false, Key.Escape) => () => { if (_full) FullScreen(); else if (T.Filter.Length > 0) { T.SetFilter(""); Active.Update(); } else { T.Selected.Clear(); Active.Update(); Clips.ClearCut(); } },
            (true, false, false, Key.D1) => () => Active.SetView(ViewMode.Details), (true, false, false, Key.D2) => () => Active.SetView(ViewMode.List), (true, false, false, Key.D3) => () => Active.SetView(ViewMode.Icons, 64), (true, false, false, Key.D4) => () => Active.SetView(ViewMode.Icons, 96), (true, false, false, Key.D5) => () => Active.SetView(ViewMode.Icons, 160), (true, false, false, Key.D6) => () => Active.SetView(ViewMode.Icons, 256), _ => null,
        };
        if (a is null) return; e.Handled = true; a();
    }
    public static readonly (string group, (string keys, string what)[] keys)[] AllKeys =
    {
        ("Panes and tabs", new[] { ("Ctrl+Tab", "Next pane"), ("Ctrl+Shift+Tab", "Previous pane"), ("Ctrl+N", "Add a pane"), ("Ctrl+Shift+W", "Close the pane"), ("Ctrl+T", "New tab"), ("Ctrl+W", "Close the tab"), ("Ctrl+Shift+T", "Reopen a closed tab"), ("Ctrl+PgDn / PgUp", "Next / previous tab"), ("Ctrl+K", "Compare with the next pane"), ("Ctrl+S", "Save the panes as a layout"), ("Alt+Home", "Home screen") }),
        ("Getting around", new[] { ("Enter", "Open"), ("Alt+← / →", "Back / forward"), ("Mouse back / forward", "The same, in the selected pane"), ("Alt+↑, Backspace", "Up a folder"), ("Alt+D, F4", "Type a path"), ("Letters", "Jump to a name"), ("Middle button + drag", "Scroll quickly"), ("Middle-click a folder", "Open in a new tab"), ("F5", "Refresh") }),
        ("Files", new[] { ("Ctrl+X / C / V", "Cut / copy / paste"), ("Ctrl+Z", "Undo the last move, copy or rename"), ("F2", "Rename (several: bulk rename)"), ("Ctrl+M", "Bulk rename"), ("Del", "Delete (Recycle Bin)"), ("Ctrl+Shift+N", "New folder"), ("Ctrl+Shift+C", "Copy path"), ("Alt+Enter", "Properties"), ("Space", "Quick preview (arrows go through files)") }),
        ("Selecting and finding", new[] { ("Ctrl+A / D / I", "All / none / invert"), ("Shift, Ctrl + click", "A range, one more"), ("Ctrl+arrows, Space", "Move without selecting, then add"), ("Ctrl+Shift+arrows", "Add a range from the last one"), ("Ctrl+F", "Filter this folder"), ("Ctrl+Shift+F", "Search in subfolders too"), ("Ctrl+Shift+S", "Add to the shelf"), ("Ctrl+Shift+D", "Open the shelf") }),
        ("View", new[] { ("Ctrl+1 to 6", "Details, list, picture sizes"), ("Ctrl + mouse wheel", "Bigger / smaller, then list and details"), ("Shift + mouse wheel", "Sideways, when columns are too wide"), ("Ctrl+G", "Flat view"), ("Ctrl+.", "Hidden files"), ("Ctrl+B", "Hide or show the left bar"), ("Alt+P", "Preview panel"), ("Ctrl+L", "Log"), ("Ctrl+H", "History"), ("Ctrl+,", "Settings"), ("F11", "Full screen"), ("F1", "This list") }),
    };
}
