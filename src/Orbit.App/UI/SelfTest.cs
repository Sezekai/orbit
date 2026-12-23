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
    private int _n;
    private static void Say(string s) { Log.Info("[self-test] " + s); try { Console.WriteLine(s); } catch { } }
    private static void Is(bool ok, string what) { Say((ok ? "ok    " : "FAIL  ") + what); if (!ok) Bad.Add(what); }
    private static async Task Wait(int ms = 350) { await Task.Delay(ms); await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
    private static async Task Until(Func<bool> ok, int s = 20) { var t = DateTime.Now; while (!ok() && (DateTime.Now - t).TotalSeconds < s) await Task.Delay(50); }

    private async Task Shot(string name)
    {
        await Wait(); w.UpdateLayout(); var c = (FrameworkElement)w.Content; int pw = (int)c.ActualWidth, ph = (int)c.ActualHeight; var v = new DrawingVisual(); using (var d = v.RenderOpen()) { d.DrawRectangle((Brush)Application.Current.Resources["c.ground"], null, new Rect(0, 0, pw, ph)); d.DrawRectangle(new VisualBrush(c) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, pw, ph)); }
        var b = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32); b.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); Directory.CreateDirectory(_shots); using var f = File.Create(Path.Combine(_shots, $"pc-{++_n:00}-{name}.png")); e.Save(f);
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

    private async Task Go()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true); string pics = Path.Combine(_root, "Pictures"), sort = Path.Combine(_root, "Sort"), docs = Path.Combine(_root, "Documents"); foreach (var d in new[] { pics, sort, docs, Path.Combine(pics, "Screenshots"), Path.Combine(pics, "Wallpapers"), Path.Combine(sort, "Twitter"), Path.Combine(sort, "Pixiv") }) Directory.CreateDirectory(d);
        for (int i = 1; i <= 26; i++) Picture(Path.Combine(pics, i % 3 == 0 ? $"art_{i:000}.jpg" : $"art_{i:000}.png"), i, i % 2 == 0 ? 640 : 420, i % 2 == 0 ? 420 : 640); Picture(Path.Combine(pics, "Wallpapers", "wide.png"), 40, 900, 400); Picture(Path.Combine(pics, "a very long file name that would never fit in a narrow column of the list.png"), 31, 500, 500);
        File.WriteAllText(Path.Combine(docs, "notes.txt"), "Orbit's self-test\nSecond line"); File.WriteAllBytes(Path.Combine(docs, "comic.cbz"), new byte[2_400_000]); File.WriteAllBytes(Path.Combine(docs, "song.mp3"), new byte[5_200_000]); File.WriteAllBytes(Path.Combine(docs, "clip.mp4"), new byte[88_000]); File.WriteAllBytes(Path.Combine(docs, "setup.zip"), new byte[910_000]);
        await Until(() => w.Active is not null); await Wait(800); Is(w.Panes.Count == 1 && w.Active.Tab.Path == PathX.ThisPc, "opens with one pane, at This PC"); await Shot("this-pc");
        foreach (var p in new[] { pics, sort, docs }) w.Pin(p, true);
        var a = w.Active; a.Tab.Go(pics); await Until(() => !a.Tab.Loading); Is(a.Tab.Items.Count == 29, $"lists the folder ({a.Tab.Items.Count} items)"); await Wait(900); await Shot("one-pane-details");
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
        w.AddPane(docs); foreach (var t in Themes.BuiltIn.Skip(1)) { Themes.Use(t.Copy(), false); await Wait(300); await Shot("theme-" + t.Name.ToLower().Replace(' ', '-')); } Themes.Use(Themes.BuiltIn[0].Copy(), false);
        w.Width = 760; w.Height = 560; await Wait(500); await Shot("small-window"); w.ClosePane(w.Panes[^1]); w.ClosePane(w.Panes[^1]); await Shot("small-one-pane");
    }
}
