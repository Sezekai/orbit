using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Orbit.App.Platform;
using Orbit.Core;

namespace Orbit.App.UI;

/// <summary>
/// The build's check of the real, packaged app: it opens on a small test folder, moves files between panes, meets a locked
/// file and a name that's taken, opens every screen, and saves a picture of each. Anything wrong ends it with an error.
/// </summary>
public sealed class SelfTest(MainWindow w)
{
    private static readonly List<string> Bad = new();
    public static void Failed(Exception e) => Bad.Add(e.ToString());
    private readonly string _shots = Environment.GetEnvironmentVariable("ORBIT_SHOTS") ?? Path.Combine(AppPaths.Data, "shots"), _root = Path.Combine(Path.GetTempPath(), "Orbit self-test");
    private int _n; private double _scale = 1;
    /// <summary>Lets the window be as big as a real one, though the build's screen is small.</summary>
    private static IntPtr Bigger(IntPtr h, int m, IntPtr wp, IntPtr lp, ref bool done) { if (m == 0x24) { System.Runtime.InteropServices.Marshal.WriteInt32(lp, 32, 4000); System.Runtime.InteropServices.Marshal.WriteInt32(lp, 36, 3000); done = true; } return IntPtr.Zero; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    private async Task Screen(double wide, double high, double scale) { FileView.ForceDpi = scale == 1 ? null : scale; _scale = scale; SetWindowPos(new System.Windows.Interop.WindowInteropHelper(w).Handle, IntPtr.Zero, 0, 0, (int)wide, (int)high, 0x400 | 0x4 | 0x10); foreach (var p in w.Panes) p.View.Refresh(); await Wait(400); }
    private static void Say(string s) { Log.Info("[self-test] " + s); try { Console.WriteLine(s); } catch { } }
    private static void Is(bool ok, string what) { Say((ok ? "ok    " : "FAIL  ") + what); if (!ok) Bad.Add(what); }
    private static async Task Wait(int ms = 350) { await Task.Delay(ms); await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
    private static async Task Until(Func<bool> ok, int s = 20) { var t = DateTime.Now; while (!ok() && (DateTime.Now - t).TotalSeconds < s) await Task.Delay(50); }

    private async Task Shot(string name)
    {
        await Wait(); w.UpdateLayout(); var c = (FrameworkElement)w.Content; int pw = (int)c.ActualWidth, ph = (int)c.ActualHeight; var v = new DrawingVisual(); using (var d = v.RenderOpen()) { d.DrawRectangle((Brush)Application.Current.Resources["c.ground"], null, new Rect(0, 0, pw, ph)); d.DrawRectangle(new VisualBrush(c) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, pw, ph)); }
        var b = new RenderTargetBitmap((int)(pw * _scale), (int)(ph * _scale), 96 * _scale, 96 * _scale, PixelFormats.Pbgra32); b.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); Directory.CreateDirectory(_shots); using var f = File.Create(Path.Combine(_shots, $"pc-{++_n:00}-{name}.png")); e.Save(f);
    }
    private static void Picture(string path, int i, int pw, int ph)
    {
        var v = new DrawingVisual(); using (var d = v.RenderOpen()) { var a = Color.FromRgb((byte)(40 + i * 37 % 200), (byte)(60 + i * 71 % 180), (byte)(90 + i * 53 % 160)); d.DrawRectangle(new LinearGradientBrush(a, Color.FromRgb((byte)(255 - a.R), (byte)(200 - a.G / 2), (byte)(255 - a.B)), 35 * i), null, new Rect(0, 0, pw, ph)); d.DrawEllipse(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), null, new Point(pw * (0.3 + i % 4 * 0.13), ph * 0.45), pw * 0.18, pw * 0.18); }
        var b = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32); b.Render(v); BitmapEncoder e = path.EndsWith(".jpg") ? new JpegBitmapEncoder() : new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(path)) e.Save(f); File.SetLastWriteTime(path, DateTime.Now.AddDays(-i * 3).AddMinutes(-i * 17));
    }

    public async Task Run()
    {
        try { await Go(); } catch (Exception e) { Bad.Add(e.ToString()); Say(e.ToString()); }
        try { Directory.Delete(_root, true); } catch { }
        foreach (var b in Bad) Say("PROBLEM  " + b); Say(Bad.Count == 0 ? "Everything passed." : $"{Bad.Count} problem(s)."); w.Quitting = true; Application.Current.Shutdown(Bad.Count == 0 ? 0 : 1);
    }

    private static object? Call(object o, string name, params object?[] with) => o.GetType().GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)!.Invoke(o, with);

    /// <summary>The views at the size and scaling of a real screen (2560 × 1440 at 125%), and what 1.1 changed about them.</summary>
    private async Task Views(PaneView a, string pics, string docs)
    {
        string shots = Path.Combine(_root, "Screenshots like yours"); Directory.CreateDirectory(shots); Directory.CreateDirectory(Path.Combine(shots, "MS Rewards")); File.WriteAllText(Path.Combine(shots, "MS Rewards", "a.txt"), "a"); Directory.CreateDirectory(Path.Combine(shots, "Empty one"));
        for (int i = 0; i < 42; i++) Picture(Path.Combine(shots, i < 5 ? $"ForzaHorizon5_2023_03_{i + 9:00}_23_27_30_29{i}.png" : i < 12 ? $"gotg_2023_03_16_07_4{i % 6}_53_56{i}.png" : i < 20 ? $"Screenshot ({i}).png" : $"Screenshot 2026-11-{i:00} 2106{i:00}.png"), i, i % 9 == 7 ? 300 : 640, i % 9 == 7 ? 480 : i % 3 == 0 ? 206 : 360);
        var many = Path.Combine(_root, "Folders"); foreach (var n in "Bloom_Colorful_Wallpaper_5120x2880|Bloom_Dark_Colorful_Wallpaper_5120x2880|bloom_dark_wallpaper_pack_5120x2880px_by_dpcdpc11_df8kegu|Camera Roll|ControlCenter4|DRAGON QUEST XI S DEMO|Feedback|FFXIV Loading Screens in 4K|Guardians Of The Galaxy|Lightroom|Lightroom Edits|MKBHD Wallpapers|Profile Images|Ryujinx|Samsung Gallery Downloads|Saved Pictures|Screenshots|Shopping|Stock Phone Wallpapers|Syncthing Settings Photos|Test|Twitter|UbisoftConnect|Wallpapers|Wallpapers - Phone".Split('|')) { string f = Path.Combine(many, n); Directory.CreateDirectory(f); if (n is not ("Camera Roll" or "Feedback" or "Test")) File.WriteAllText(Path.Combine(f, "x.txt"), n); }
        Is(PaneView.SizesList.Zip(PaneView.SizesList.Skip(1)).All(x => x.Second > x.First && x.Second - x.First <= Math.Max(8, x.First * 0.1)), $"{PaneView.SizesList.Length} picture sizes in small steps");
        await Screen(2048, 1104, 1.25); a.Tab.Go(many); await Until(() => !a.Tab.Loading); a.SetView(ViewMode.Icons, 96); await Wait(1800); await Shot("like-explorer-folders"); a.SetView(ViewMode.Icons, 512); await Wait(1500); await Shot("folders-largest");
        a.Tab.Go(shots); await Until(() => !a.Tab.Loading); a.SetView(ViewMode.Icons, 96); await Wait(2500); await Shot("like-explorer-pictures"); a.SetView(ViewMode.Icons, 512); await Wait(1500); await Shot("pictures-largest"); a.SetView(ViewMode.Icons, 32); await Wait(700); await Shot("pictures-smallest");
        a.Bigger(-1); Is(a.Tab.Spec.View == ViewMode.List, "below the smallest pictures comes the list"); await Wait(500); await Shot("list"); a.Bigger(-1); Is(a.Tab.Spec.View == ViewMode.Details, "then details"); a.Bigger(1); a.Bigger(1); a.Bigger(1); Is(a.Tab.Spec is { View: ViewMode.Icons } z && z.IconSize == PaneView.SizesList[1], "and back up one notch at a time");
        a.SetView(ViewMode.Details); await Until(() => Folders.Of(Path.Combine(shots, "MS Rewards")) is { Sized: true }); a.Tab.Selected = a.Tab.Items.Skip(4).Take(12).Select(e => e.Path).ToHashSet(); a.Update(); await Wait(900); await Shot("details-selected");
        // folders say what's in them
        a.Tab.Go(_root); await Until(() => !a.Tab.Loading); a.SetView(ViewMode.Details); await Until(() => a.Tab.Items.Where(e => e.IsDir).All(e => a.Tab.SizeOf(e) >= 0 && a.Tab.ItemsOf(e) >= 0)); var pe = a.Tab.Items.First(e => e.Path == pics); Is(a.Tab.ItemsOf(pe) == 29 && a.Tab.SizeOf(pe) == Directory.EnumerateFiles(pics, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length), "a folder shows its items and its whole size"); await Shot("folder-sizes");
        string tip = Facts.Say(new Entry(Path.Combine(shots, "Empty one"), "Empty one", true, -1, DateTime.Now), null); Is(tip.Contains("Empty folder") || Folders.Of(Path.Combine(shots, "Empty one")) is null, "says when a folder is empty"); Say("      " + Facts.Say(pe, null).Replace("\n", " | "));
        var one = new Entry(Path.Combine(pics, "art_004.png"), "art_004.png", false, 1, DateTime.Now); var facts = await Facts.Read(one); Is(facts.Any(x => x.label == "Resolution" && x.value == "640 × 420"), "says a picture's resolution: " + string.Join(", ", facts));
        // columns: empty space after them, no sideways scrolling until one is dragged past the edge
        Is(a.View.SideMost == 0, "the columns fit"); a.View.SetWidth("name", 260); await Wait(200); Is(a.View.SideMost == 0 && a.Tab.Spec.Widths["name"] is > 258 and < 262, "a column can be made narrower"); a.View.SetWidth("name", 2300); await Wait(200); Is(a.View.SideMost > 100, "and wider than the pane, which then scrolls sideways"); await Shot("wide-column"); await Screen(960, 800, 1); Is(a.View.SideMost == 0, "but not in a narrower pane"); await Screen(2048, 1104, 1.25);
        // saved views
        string bigv = Path.Combine(_root, "Folders"); var s = Settings.I; a.Tab.Go(pics); await Until(() => !a.Tab.Loading); Is(a.Tab.Spec.View == ViewMode.Details && a.Tab.Spec.Widths.Count == 0, "another folder opens with the default view"); a.SetView(ViewMode.Icons, 160); a.Tab.Go(docs); await Until(() => !a.Tab.Loading); a.Tab.Go(pics); await Until(() => !a.Tab.Loading); Is(a.Tab.Spec.View == ViewMode.Details, "a change that wasn't saved is gone on coming back");
        a.SetView(ViewMode.Icons, 160); a.Tab.Spec.Sort = "date"; a.Tab.Spec.Group = "type"; a.Tab.Spec.Hidden = true; s.SaveView(pics, a.Tab.Spec); a.Tab.Go(docs); await Until(() => !a.Tab.Loading); Is(a.Tab.Spec.View == ViewMode.Details, "other folders keep the default"); a.Tab.Go(pics); await Until(() => !a.Tab.Loading); Is(a.Tab.Spec is { View: ViewMode.Icons, IconSize: 160, Sort: "date", Group: "type", Hidden: true } && a.Tab.Path == pics, "a folder's saved view comes back, all of it"); w.ShowSettings("Panes and views"); await Wait(400); await Shot("settings-saved-views"); w.Over.Escape(); s.ForgetView(pics); a.UseSaved(); Is(a.Tab.Spec.View == ViewMode.Details, "and can be forgotten");
        // everything in the folder gets its picture, and a big folder changes view at once
        string lots = Path.Combine(_root, "Lots"); Directory.CreateDirectory(lots); for (int i = 0; i < 1500; i++) File.Copy(Path.Combine(shots, $"Screenshot ({12 + i % 8}).png"), Path.Combine(lots, $"picture number {i:0000}.png"), true); a.Tab.Go(lots); await Until(() => !a.Tab.Loading && a.Tab.Items.Count == 1500); a.SetView(ViewMode.Icons, 96); var on = System.Diagnostics.Stopwatch.StartNew();
        await Until(() => Thumbs.Peek(a.Tab.Items[0], 120, out _) is not null, 10); long firstAt = on.ElapsedMilliseconds; bool lastYet = Thumbs.Peek(a.Tab.Items[^1], 120, out _) is not null; double worst = 0; foreach (var (v, z2) in new[] { (ViewMode.Details, 0), (ViewMode.Icons, 128), (ViewMode.List, 0), (ViewMode.Icons, 256), (ViewMode.Details, 0), (ViewMode.Icons, 96) }) { var t = System.Diagnostics.Stopwatch.StartNew(); a.SetView(v, z2); await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input); worst = Math.Max(worst, t.Elapsed.TotalMilliseconds); await Task.Delay(60); }
        await Until(() => Thumbs.Peek(a.Tab.Items[^1], 120, out _) is not null, 60); Is(!lastYet && Thumbs.Peek(a.Tab.Items[^1], 120, out _) is not null, $"what's on screen loads first ({firstAt} ms), then the rest of 1,500 ({on.ElapsedMilliseconds} ms), without scrolling to it"); Is(worst < 400, $"changing the view of 1,500 files while they load: {worst:0} ms at most"); a.Tab.Go(pics); await Until(() => !a.Tab.Loading); await Screen(1440, 900, 1); try { Directory.Delete(lots, true); } catch { }
    }

    private async Task Later(string pics, string docs, string sort)
    {
        while (w.Panes.Count > 1) w.ClosePane(w.Panes[^1]); var a = w.Active; a.Tab.Go(pics); await Until(() => !a.Tab.Loading); await Screen(2048, 1104, 1.25);
        // the sidebar opens up like a tree
        Call(w, "Expand", "pin|" + pics, pics, true); await Wait(500); string drive = Path.GetPathRoot(_root)!; Call(w, "Expand", "drive|" + drive, drive, true); await Wait(900); await Shot("sidebar-tree"); Call(w, "Expand", "drive|" + drive, drive, false); Call(w, "Expand", "pin|" + pics, pics, false);
        // deleting, and the preview
        a.Tab.Selected = a.Tab.Items.Where(e => !e.IsDir).Take(9).Select(e => e.Path).ToHashSet(); a.Update(); Call(w, "Delete"); await Wait(700); await Shot("delete"); w.Over.Escape(); a.View.Pick(a.Tab.Items.FindIndex(e => e.Name == "wide.png") is >= 0 and var wi ? wi : a.Tab.Items.FindIndex(e => e.Name == "art_004.png")); Picture(Path.Combine(docs, "big screenshot.png"), 5, 2560, 1440); a.Tab.Go(docs); await Until(() => !a.Tab.Loading); a.View.Pick(a.Tab.Items.FindIndex(e => e.Name == "big screenshot.png")); w.QuickLook(a); await Wait(1500); await Shot("preview-big"); w.Over.Escape(); a.View.Pick(a.Tab.Items.FindIndex(e => e.Name == "notes.txt")); w.QuickLook(a); await Wait(600); await Shot("preview-text"); w.Over.Escape();
        // red marks where files couldn't be moved
        string from = Path.Combine(_root, "Marks"); Directory.CreateDirectory(from); for (int i = 0; i < 40; i++) File.WriteAllBytes(Path.Combine(from, $"{i:00}.bin"), new byte[300_000]); var h1 = new FileStream(Path.Combine(from, "08.bin"), FileMode.Open, FileAccess.Read, FileShare.None); var h2 = new FileStream(Path.Combine(from, "19.bin"), FileMode.Open, FileAccess.Read, FileShare.None);
        Engine.I.SpeedLimit = 4; Engine.I.Add(new() { Kind = JobKind.Copy, Sources = { from }, Dest = sort }); await Until(() => Engine.I.Current is { FailedCount: 2, Fraction: > 0.6 }, 15); Is(Engine.I.Current is { } j && j.Marks.Count == 2 && j.Marks.First() is > 0.1 and < 0.35, "problems are marked where they happened"); await Shot("progress-with-errors"); Engine.I.SpeedLimit = 0; await Until(() => !Engine.I.Busy); h1.Dispose(); h2.Dispose(); await Shot("finished-with-errors"); await Screen(1440, 900, 1);
    }

    private async Task Go()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true); string pics = Path.Combine(_root, "Pictures"), sort = Path.Combine(_root, "Sort"), docs = Path.Combine(_root, "Documents"); foreach (var d in new[] { pics, sort, docs, Path.Combine(pics, "Screenshots"), Path.Combine(pics, "Wallpapers"), Path.Combine(sort, "Twitter"), Path.Combine(sort, "Pixiv") }) Directory.CreateDirectory(d);
        for (int i = 1; i <= 26; i++) Picture(Path.Combine(pics, i % 3 == 0 ? $"art_{i:000}.jpg" : $"art_{i:000}.png"), i, i % 2 == 0 ? 640 : 420, i % 2 == 0 ? 420 : 640); Picture(Path.Combine(pics, "Wallpapers", "wide.png"), 40, 900, 400); Picture(Path.Combine(pics, "a very long file name that would never fit in a narrow column of the list.png"), 31, 500, 500);
        File.WriteAllText(Path.Combine(docs, "notes.txt"), "Orbit's self-test\nSecond line"); File.WriteAllBytes(Path.Combine(docs, "comic.cbz"), new byte[2_400_000]); File.WriteAllBytes(Path.Combine(docs, "song.mp3"), new byte[5_200_000]); File.WriteAllBytes(Path.Combine(docs, "clip.mp4"), new byte[88_000]); File.WriteAllBytes(Path.Combine(docs, "setup.zip"), new byte[910_000]);
        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle())!.AddHook(Bigger); await Screen(1440, 900, 1);
        await Until(() => w.Active is not null); await Wait(800); Is(w.Panes.Count == 1 && w.Active.Tab.Path == PathX.ThisPc, "opens with one pane, at This PC"); await Shot("this-pc");
        foreach (var p in new[] { pics, sort, docs }) w.Pin(p, true);
        var a = w.Active; a.Tab.Go(pics); await Until(() => !a.Tab.Loading); Is(a.Tab.Items.Count == 29, $"lists the folder ({a.Tab.Items.Count} items)"); await Wait(900); await Shot("one-pane-details"); await Views(a, pics, docs);
        a.SetView(ViewMode.Icons, 128); await Wait(1800); Is(Thumbs.Get(a.Tab.Items.First(e => !e.IsDir), 128) is not null, "Windows' thumbnails work"); await Shot("one-pane-pictures"); a.Tab.Spec.Group = "date"; a.Tab.Spec.Sort = "date"; a.Tab.Spec.Desc = true; a.Tab.Resort(); await Shot("grouped-by-date"); a.Tab.Spec.Group = ""; a.Tab.Spec.Sort = "name"; a.Tab.Spec.Desc = false; a.Tab.Resort();

        w.AddPane(sort); await Until(() => !w.Active.Tab.Loading); var b = w.Active; b.SetView(ViewMode.Details); Is(w.Panes.Count == 2 && b != a, "the plus adds a second pane");
        // a move between panes, with one file held open by a program and one name already taken
        File.Copy(Path.Combine(pics, "art_003.jpg"), Path.Combine(sort, "art_003.jpg")); File.AppendAllText(Path.Combine(sort, "art_003.jpg"), "different"); string held = Path.Combine(pics, "art_002.png"); var hold = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None);
        var move = new[] { "art_001.png", "art_002.png", "art_003.jpg", "art_004.png", "art_005.png" }.Select(n => Path.Combine(pics, n)).ToArray(); a.Tab.Selected = move.ToHashSet(); a.Update(); w.Transfer(move, sort, true);
        await Until(() => Engine.I.Pending is not null, 10); Is(Engine.I.Pending is { Kind: "conflicts" }, "asks about the name that's taken"); await Wait(900); await Shot("already-there"); Engine.I.Pending?.Reply(null, Choice.KeepBoth); await Until(() => !Engine.I.Busy, 30); hold.Dispose();
        var last = History.All().First(); Is(last is { Done: 4, Failed: 1 }, $"four moved, the locked one skipped ({last.Done} and {last.Failed})"); Is(File.Exists(held) && File.Exists(Path.Combine(sort, "art_001.png")) && !File.Exists(move[0]) && File.Exists(Path.Combine(sort, "art_003 (2).jpg")), "files are where they should be"); string why = History.Items(last.Id).First(i => i.Outcome == Outcome.Failed).Reason ?? ""; Is(why.Contains("open in") && why.Contains("Orbit"), "says which program has it open: " + why);
        await Until(() => !a.Tab.Items.Any(e => e.Name == "art_001.png"), 6); Is(!a.Tab.Items.Any(e => e.Name == "art_001.png") && b.Tab.Items.Any(e => e.Name == "art_001.png"), "both panes refresh by themselves"); w.ToggleLog(); await Wait(600); await Shot("two-panes-and-log"); w.ToggleLog();
        // undo, and the Recycle Bin
        var (undo, _) = History.Undo(last); Engine.I.Add(undo!); await Until(() => !Engine.I.Busy); Is(File.Exists(move[0]) && File.Exists(move[2]), "undo puts them back"); string gone = Path.Combine(docs, "song.mp3"); string? no = RecycleBin.Send(gone); Is(no is null && !File.Exists(gone), "the Recycle Bin works" + (no is null ? "" : ": " + no));
        // long paths
        string deep = Path.Combine(_root, string.Join('\\', Enumerable.Repeat(new string('d', 70), 5))); Engine.I.Add(new() { Kind = JobKind.Copy, Sources = { Path.Combine(docs, "notes.txt") }, Dest = deep }); await Until(() => !Engine.I.Busy); Is(File.Exists(Path.Combine(deep, "notes.txt")), "copies into a path of " + deep.Length + " characters");
        // a transfer slow enough to photograph
        File.WriteAllBytes(Path.Combine(docs, "big.bin"), new byte[24_000_000]); Engine.I.SpeedLimit = 9; Engine.I.Add(new() { Kind = JobKind.Copy, Sources = { Path.Combine(docs, "big.bin"), pics }, Dest = Path.Combine(_root, "Slow"), FullCheck = true }); await Wait(1500); if (Engine.I.Current is { } now) Is(now.Fraction is > 0 and < 1 && now.Rate().left is not null, "shows a percentage and the time left"); await Shot("transfer-running"); Engine.I.SpeedLimit = 0; await Until(() => !Engine.I.Busy); Is(History.All().First() is { Failed: 0 }, "full check passes");

        w.StopComparing(); w.Activate(a); a.SetView(ViewMode.Details); var (ma, mb) = Compare.Folders(a.Tab.Items, a.Tab.Path, b.Tab.Items, b.Tab.Path); a.Tab.Marks = ma; b.Tab.Marks = mb; a.Update(); b.Update(); await Shot("comparing"); w.StopComparing();
        w.AddPane(docs); await Wait(500); w.Activate(w.Panes[1]); await Shot("three-panes"); w.AddPane(Path.Combine(pics, "Wallpapers")); w.Active.SetView(ViewMode.Icons, 160); await Wait(1200); Is(w.Panes.Count == 4, "four panes in a grid"); await Shot("four-panes"); w.AddPane(PathX.ThisPc); await Shot("five-panes");
        var home = w.Layout("Home"); w.OpenLayout(new() { Panes = { new() } }); await Wait(200); w.OpenLayout(home); await Wait(500); Is(w.Panes.Count == 5 && w.Panes[0].Tab.Path == pics, "a saved layout opens the same panes"); while (w.Panes.Count > 2) w.ClosePane(w.Panes[^1]); w.Activate(w.Panes[0]); await Wait();
        a = w.Panes[0]; a.ToggleFlat(); await Until(() => !a.Tab.Loading); Is(a.Tab.Items.Any(e => e.Name == "wide.png") && a.Tab.Items.All(e => !e.IsDir), "flat view shows what's in subfolders"); await Shot("flat-view"); a.ToggleFlat(); await Until(() => !a.Tab.Loading);
        a.View.Pick(a.Tab.Items.FindIndex(e => e.Name == "art_004.png")); w.QuickLook(a); await Wait(1300); await Shot("quick-preview"); w.Over.Escape(); w.Transfer(new[] { Path.Combine(pics, "art_006.jpg") }, sort, false); await Until(() => !Engine.I.Busy); w.AddToShelf(new[] { Path.Combine(pics, "art_007.png"), Path.Combine(docs, "notes.txt") }); w.ShowShelf(); await Shot("shelf"); w.Over.Escape(); w.ShowHistory(last.Id); await Wait(700); await Shot("history"); w.Over.Escape(); w.ShowKeys(); await Shot("shortcuts"); w.Over.Escape();
        a.Tab.Selected = a.Tab.Items.Where(e => !e.IsDir).Take(9).Select(e => e.Path).ToHashSet(); typeof(MainWindow).GetMethod("BulkRename", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, null); await Shot("bulk-rename"); w.Over.Escape();
        foreach (var s in new[] { "General", "Appearance", "Panes and views", "Transfers", "Storage", "Updates" }) { w.ShowSettings(s); await Wait(500); await Shot("settings-" + s.ToLower().Replace(' ', '-')); w.Over.Escape(); }

        // the phone's side: hello for anyone at home, everything else only when paired
        Phone.Phones.NewCode(); await App.Server.Start(47951); w.ShowSettings("Phone"); await Shot("settings-phone"); w.Over.Escape(); Is(App.Server.Running, "the phone server starts" + (App.Server.Error is { } er ? ": " + er : "")); using (var h = new HttpClient { BaseAddress = new("http://127.0.0.1:47951") })
        {
            Is((await h.GetStringAsync("/api/hello")).Contains("\"orbit\""), "answers hello"); Is((int)(await h.GetAsync("/api/state")).StatusCode == 401, "refuses an unpaired phone"); var pr = await h.PostAsync("/api/pair", new StringContent($"{{\"code\":\"{Phone.Phones.Code}\",\"device\":\"Test phone\",\"key\":\"{new string('k', 40)}\",\"port\":1}}", System.Text.Encoding.UTF8, "application/json")); string pt = await pr.Content.ReadAsStringAsync(); Is(pr.IsSuccessStatusCode, "pairs with the code");
            string token = System.Text.Json.JsonDocument.Parse(pt).RootElement.GetProperty("token").GetString()!; h.DefaultRequestHeaders.Authorization = new("Bearer", token); async Task<string> Post(string u, string j) => await (await h.PostAsync(u, new StringContent(j, System.Text.Encoding.UTF8, "application/json"))).Content.ReadAsStringAsync(); string J(string s) => System.Text.Json.JsonSerializer.Serialize(s);
            Is((await Post("/api/list", $"{{\"path\":{J(pics)}}}")).Contains("art_004.png"), "the phone can list a folder"); Is((await h.GetByteArrayAsync("/api/thumb?size=128&path=" + Uri.EscapeDataString(Path.Combine(pics, "art_004.png")))).Length > 500, "and get thumbnails"); Is((await h.GetStringAsync("/api/places")).Contains("Pictures"), "and see the pinned folders"); await Post("/api/op", $"{{\"kind\":\"copy\",\"sources\":[{J(Path.Combine(docs, "notes.txt"))}],\"dest\":{J(sort)}}}"); await Until(() => File.Exists(Path.Combine(sort, "notes.txt")) && !Engine.I.Busy, 10); Is(File.Exists(Path.Combine(sort, "notes.txt")), "and copy a file"); Is((await h.GetStringAsync("/api/history")).Contains("Copied"), "and read the history"); Is((await h.GetStringAsync("/api/state")).Contains("\"gen\""), "and follow what's happening");
            // the real answers, which the phone app's tests read (phone/test/fixtures)
            var real = new Dictionary<string, string> { ["hello"] = await h.GetStringAsync("/api/hello"), ["state"] = await h.GetStringAsync("/api/state"), ["places"] = await h.GetStringAsync("/api/places"), ["list"] = await Post("/api/list", $"{{\"path\":{J(pics)}}}"), ["history"] = await h.GetStringAsync("/api/history"), ["log"] = await h.GetStringAsync("/api/log"), ["bulk"] = await Post("/api/bulk-rename", $"{{\"paths\":[{J(Path.Combine(pics, "art_004.png"))}],\"rules\":{{\"newName\":\"Holiday #\",\"start\":1,\"digits\":3,\"find\":\"\",\"replace\":\"\",\"pattern\":false,\"before\":\"\",\"after\":\"\",\"case\":\"\",\"newExt\":\"\"}},\"go\":false}}") };
            string moved = System.Text.Json.JsonDocument.Parse(real["history"]).RootElement.EnumerateArray().Last().GetProperty("id").GetString()!; real["record"] = await h.GetStringAsync("/api/history/" + moved);
            foreach (var (k, v) in real) File.WriteAllText(Path.Combine(_shots, $"api-{k}.json"), v); Is(real["bulk"].Contains("Holiday 001"), "and preview a bulk rename");
            string wantBig = Path.Combine(sort, "asked"); Directory.CreateDirectory(wantBig); File.WriteAllText(Path.Combine(wantBig, "notes.txt"), "different"); await Post("/api/op", $"{{\"kind\":\"copy\",\"sources\":[{J(Path.Combine(docs, "notes.txt"))}],\"dest\":{J(wantBig)}}}"); await Until(() => Engine.I.Pending is not null, 10); string asked = await h.GetStringAsync("/api/state"); File.WriteAllText(Path.Combine(_shots, "api-asked.json"), asked); string qid = System.Text.Json.JsonDocument.Parse(asked).RootElement.GetProperty("question").GetProperty("id").GetString()!; await Post("/api/answer", $"{{\"id\":\"{qid}\",\"each\":{{\"0\":\"KeepBoth\"}},\"rest\":\"Skip\",\"stop\":false}}"); await Until(() => !Engine.I.Busy, 10); Is(Directory.GetFiles(wantBig).Length == 2, "and answer a question about a file that's already there");
        }
        await App.Server.Stop(); foreach (var p in Phone.Phones.List().Where(p => p.Name == "Test phone").ToList()) Phone.Phones.Forget(p.Id);
        await Later(pics, docs, sort);
        w.AddPane(docs); foreach (var t in Themes.BuiltIn.Skip(1)) { Themes.Use(t.Copy(), false); await Wait(300); await Shot("theme-" + t.Name.ToLower().Replace(' ', '-')); } Themes.Use(Themes.BuiltIn[0].Copy(), false);
        await Screen(760, 560, 1); await Wait(500); await Shot("small-window"); w.ClosePane(w.Panes[^1]); w.ClosePane(w.Panes[^1]); await Shot("small-one-pane");
    }
}
