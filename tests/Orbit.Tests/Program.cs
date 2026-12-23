using System.Diagnostics;
using Orbit.Core;

string root = Path.Combine(Path.GetTempPath(), "orbit-tests-" + Guid.NewGuid().ToString("N")[..6]);
Environment.SetEnvironmentVariable("ORBIT_DATA", Path.Combine(root, "data"));
Directory.CreateDirectory(root);
int pass = 0, fail = 0;
string A(string p) => Path.Combine(root, "a", p.Replace('/', Path.DirectorySeparatorChar));
string B(string p) => Path.Combine(root, "b", p.Replace('/', Path.DirectorySeparatorChar)); // counts as another drive
string P(string p) => Path.Combine(root, "phone", p.Replace('/', Path.DirectorySeparatorChar));
LocalFs.OtherDrive = Path.Combine(root, "b");
string bin = Path.Combine(root, "bin");
var en = Engine.I;
en.HasRecycleBin = _ => true;
en.Recycle = p => { Directory.CreateDirectory(bin); string to = Path.Combine(bin, Guid.NewGuid().ToString("N")[..4] + "-" + Path.GetFileName(p)); if (Directory.Exists(p)) Directory.Move(p, to); else File.Move(p, to); return null; };
FakePhone phone = null!;

void Make(string path, string text = "hello", DateTime? when = null) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text); if (when is { } w) File.SetLastWriteTime(path, w); }
void Reset() { foreach (var d in new[] { "a", "b", "phone", "bin" }) { var x = Path.Combine(root, d); if (Directory.Exists(x)) Directory.Delete(x, true); Directory.CreateDirectory(x); } phone = new FakePhone(Path.Combine(root, "phone")); Fs.Usb = phone; en.SpeedLimit = 0; en.StuckAfter = TimeSpan.FromSeconds(45); }
Job Run(JobSpec s, Action<Question>? answer = null, int seconds = 40)
{
    var j = en.Add(s); var w = Stopwatch.StartNew();
    while (j.Active) { if (en.Pending is { } q) { if (answer is null) throw new Exception("asked something unexpected: " + q.Text); answer(q); while (en.Pending == q) Thread.Sleep(5); } if (w.Elapsed.TotalSeconds > seconds) throw new Exception("took too long, state " + j.State); Thread.Sleep(5); }
    while (en.Busy) Thread.Sleep(2);
    return j;
}
void Is(bool ok, string what) { if (!ok) throw new Exception("not true: " + what); }
void Eq<T>(T a, T b, string what) { if (!EqualityComparer<T>.Default.Equals(a, b)) throw new Exception($"{what}: got {a}, wanted {b}"); }
void Test(string name, Action t)
{
    Reset();
    try { t(); pass++; Console.WriteLine("ok    " + name); }
    catch (Exception e) { fail++; Console.WriteLine($"FAIL  {name}: {e.Message}"); foreach (var l in Log.Tail(12)) Console.WriteLine("      " + l); }
}
JobSpec Move(string dest, params string[] from) => new() { Kind = JobKind.Move, Dest = dest, Sources = from.ToList() };
JobSpec Copy(string dest, params string[] from) => new() { Kind = JobKind.Copy, Dest = dest, Sources = from.ToList() };

Test("moves to another drive, keeps the date, removes the original", () =>
{
    var when = new DateTime(2020, 5, 4, 3, 2, 1);
    Make(A("one.txt"), "abc", when);
    var j = Run(Move(B(""), A("one.txt")));
    Eq(j.DoneCount, 1, "done"); Is(!File.Exists(A("one.txt")), "original gone"); Eq(File.ReadAllText(B("one.txt")), "abc", "contents");
    Eq(File.GetLastWriteTime(B("one.txt")), when, "date"); Eq(Directory.GetFiles(B("")).Length, 1, "no temporary files left"); Eq(j.Fraction, 1.0, "progress");
});
Test("same drive: a folder moves in one go", () => { Make(A("x/f/1.txt")); Directory.CreateDirectory(A("y")); var j = Run(Move(A("y"), A("x/f"))); Eq(j.FilesTotal, 1, "one step"); Is(File.Exists(A("y/f/1.txt")) && !Directory.Exists(A("x/f")), "moved"); });
Test("a folder to another drive, with subfolders and an empty one; nothing left behind", () =>
{
    Make(A("f/1.txt")); Make(A("f/s/2.txt")); Directory.CreateDirectory(A("f/empty"));
    Run(Move(B(""), A("f")));
    Is(File.Exists(B("f/1.txt")) && File.Exists(B("f/s/2.txt")) && Directory.Exists(B("f/empty")), "all there"); Is(!Directory.Exists(A("f")), "source folder gone");
});
Test("one bad file on the phone: skipped with the reason, everything else moves", () =>
{
    for (int i = 0; i < 20; i++) Make(P($"DCIM/p{i}.jpg"), new string('x', 5000));
    phone.Damaged.Add("p3.jpg"); phone.CutShort.Add("p7.jpg");
    var j = Run(Move(B(""), "usb://k/DCIM"));
    Eq(j.DoneCount, 18, "done"); Eq(j.FailedCount, 2, "failed");
    Is(File.Exists(P("DCIM/p3.jpg")) && File.Exists(P("DCIM/p7.jpg")), "bad ones stay on the phone"); Is(!File.Exists(B("DCIM/p7.jpg")), "no half file"); Eq(Directory.GetFiles(B("DCIM")).Length, 18, "files there");
    Is(j.Problems.All(p => p.Reason!.Contains("damaged")), "says damaged"); Is(Directory.Exists(P("DCIM")), "folder with files in it stays");
});
Test("a file that makes the phone hang is given up on", () =>
{
    Make(P("a.jpg")); Make(P("b.jpg")); Make(P("c.jpg")); phone.Hangs.Add("b.jpg"); en.StuckAfter = TimeSpan.FromSeconds(1);
    var j = Run(Move(B(""), "usb://k/a.jpg", "usb://k/b.jpg", "usb://k/c.jpg"));
    Eq(j.DoneCount, 2, "done"); Eq(j.FailedCount, 1, "failed"); Is(phone.Aborts > 0, "told the phone to stop"); Is(j.Problems.First().Why == Why.Stuck, "says it got stuck");
});
Test("a file that always breaks the connection is skipped after three goes", () =>
{
    Make(P("a.jpg")); Make(P("b.jpg")); Make(P("c.jpg")); phone.KillsLink.Add("b.jpg");
    var j = Run(Move(B(""), "usb://k/a.jpg", "usb://k/b.jpg", "usb://k/c.jpg"));
    Eq(j.DoneCount, 2, "done"); Eq(j.FailedCount, 1, "failed"); Is(File.Exists(P("b.jpg")), "still on the phone");
});
Test("unplugged halfway: waits, then carries on", () =>
{
    for (int i = 0; i < 30; i++) Make(P($"d/{i}.jpg"), new string('x', 200_000));
    en.SpeedLimit = 6;
    var t = Task.Run(() => { Thread.Sleep(400); phone.Connected = false; Thread.Sleep(1200); phone.Connected = true; });
    var j = Run(Move(B(""), "usb://k/d")); Eq(j.DoneCount, 30, "done"); Eq(j.FailedCount, 0, "failed"); t.Wait();
});
foreach (bool after in new[] { false, true })
{
    string moment = after ? "just after" : "just before";
    Test($"unplugged {moment} the original is removed: still removes it", () =>
    {
        Make(P("a.jpg"), "one"); Make(P("b.jpg"), "two"); phone.DropAt = "delete"; phone.DropAfter = after;
        var j = Run(Move(B(""), "usb://k/a.jpg", "usb://k/b.jpg")); Eq(j.DoneCount, 2, "done"); Eq(j.FailedCount, 0, "failed"); Is(phone.DropAt is null, "it was unplugged");
        Is(!File.Exists(P("a.jpg")) && !File.Exists(P("b.jpg")), "originals gone"); Eq(string.Join(",", Directory.GetFiles(B("")).Select(Path.GetFileName).Order()), "a.jpg,b.jpg", "copies");
    });
    foreach (var step in new[] { "write", "rename" })
        Test($"unplugged {moment} the {step} on the phone: one whole copy, nothing half", () =>
        {
            Make(A("a.jpg"), "one"); phone.DropAt = step; phone.DropAfter = after;
            var j = Run(Move("usb://k/new", A("a.jpg"))); Eq(j.DoneCount, 1, "done"); Eq(j.FailedCount, 0, "failed"); Is(!File.Exists(A("a.jpg")), "original gone");
            Eq(string.Join(",", Directory.GetFiles(P("new")).Select(Path.GetFileName)), "a.jpg", "on the phone"); Eq(File.ReadAllText(P("new/a.jpg")), "one", "text");
        });
}
Test("already there: overwrite, skip and keep both, chosen one by one", () =>
{
    foreach (var n in new[] { "1", "2", "3" }) { Make(A(n + ".txt"), "new" + n); Make(B(n + ".txt"), "old" + n); }
    var j = Run(Move(B(""), A("1.txt"), A("2.txt"), A("3.txt")), q => { Eq(q.Conflicts.Count, 3, "asked about"); q.Reply(new() { [0] = Choice.Overwrite, [1] = Choice.Skip }, Choice.KeepBoth); });
    Eq(File.ReadAllText(B("1.txt")), "new1", "1"); Eq(File.ReadAllText(B("2.txt")), "old2", "2"); Is(File.Exists(A("2.txt")), "2 stays"); Eq(File.ReadAllText(B("3 (2).txt")), "new3", "3");
    Is(Directory.GetFiles(bin).Any(f => File.ReadAllText(f) == "old1"), "the replaced one is in the Recycle Bin"); Eq(j.SkippedCount, 1, "skipped");
});
Test("stopping at the question changes nothing", () => { Make(A("1.txt"), "n"); Make(B("1.txt"), "o"); var j = Run(Move(B(""), A("1.txt")), q => q.Stop()); Eq(j.State, JobState.Stopped, "state"); Eq(File.ReadAllText(B("1.txt")), "o", "kept"); Is(File.Exists(A("1.txt")), "source kept"); });
Test("copying into the same folder makes a second one", () => { Make(A("1.txt")); Run(Copy(A(""), A("1.txt"))); Is(File.Exists(A("1 (2).txt")), "copy"); });
Test("moving into the same folder does nothing", () => { Make(A("1.txt")); var j = Run(Move(A(""), A("1.txt"))); Eq(j.SkippedCount, 1, "skipped"); Is(File.Exists(A("1.txt")), "still there"); });
Test("a folder can't go inside itself", () => { Make(A("f/1.txt")); Directory.CreateDirectory(A("f/in")); var j = Run(Move(A("f/in"), A("f"))); Eq(j.FailedCount, 1, "failed"); Is(File.Exists(A("f/1.txt")), "untouched"); });
Test("names Windows can't use: explained, fixed and retried", () =>
{
    if (OperatingSystem.IsWindows()) return; // such a file can't be made on Windows to test with
    Make(P("what?.jpg"), "q"); Make(P("ok.jpg"));
    var j = Run(Move(B(""), "usb://k/what?.jpg", "usb://k/ok.jpg")); Eq(j.DoneCount, 1, "done"); var p = j.Problems.First(); Is(p.Reason!.Contains('?'), p.Reason!); Eq(p.Fix, "what_.jpg", "fix");
    var r = History.Get(j.Id)!; Run(Engine.Retry(r, History.Items(j.Id), true)!); Eq(File.ReadAllText(B("what_.jpg")), "q", "moved with the new name");
});
Test("a name too long for the phone (Japanese letters count as 3)", () =>
{
    string n = new string('絵', 84) + ".jpg"; // 256 bytes
    Is(NameRules.Problem(n, "usb://k") is not null, "too long on the phone"); Is(NameRules.Problem(n, "C:\\") is null, "fine on Windows"); Is(NameRules.Problem(NameRules.Fix(n, "usb://k"), "usb://k") is null, "the fix works");
    Is(NameRules.Problem(new string('a', 256), "C:\\") is not null, "Windows limit"); Is(NameRules.Problem("aux.txt", "C:\\") is not null, "reserved"); Is(NameRules.Problem("end.", "C:\\") is not null, "dot at the end");
    foreach (var bad in new[] { "a:b?.png", "con", "x. ", new string('b', 300) + ".png", "..." }) Is(NameRules.Problem(NameRules.Fix(bad, "C:\\"), "C:\\") is null, "fix for " + bad);
});
Test("two phone files that differ only in capitals are both kept", () =>
{
    if (OperatingSystem.IsWindows()) return;
    Make(P("d/Photo.jpg"), "1"); Make(P("d/photo.jpg"), "22"); Run(Move(B(""), "usb://k/d")); Eq(Directory.GetFiles(B("d")).Length, 2, "files");
});
Test("copied but the phone won't delete: says so, and a retry finishes it", () =>
{
    Make(P("a.jpg"), "abc"); phone.WontDelete.Add("a.jpg");
    var j = Run(Move(B(""), "usb://k/a.jpg")); Eq(j.FailedCount, 1, "failed"); Eq(j.Problems.First().Outcome, Outcome.CopiedOnly, "outcome"); Is(File.Exists(B("a.jpg")), "copied");
    phone.WontDelete.Clear(); var k = Run(Engine.Retry(History.Get(j.Id)!, History.Items(j.Id), false)!); Eq(k.DoneCount, 1, "done"); Is(!File.Exists(P("a.jpg")), "original gone"); Eq(Directory.GetFiles(B("")).Length, 1, "no second copy");
});
Test("full check: moves and compares every byte", () => { Make(P("a.bin"), new string('z', 3_000_000)); var s = Move(B(""), "usb://k/a.bin"); s.FullCheck = true; Eq(Run(s).DoneCount, 1, "phone"); Make(A("b.bin"), new string('y', 3_000_001)); s = Move(B(""), A("b.bin")); s.FullCheck = true; Eq(Run(s).DoneCount, 1, "drive"); Eq(new FileInfo(B("b.bin")).Length, 3_000_001L, "size"); });
Test("undo puts moved files back, and removes copies to the Recycle Bin", () =>
{
    Make(A("f/1.txt"), "1"); Make(A("f/s/2.txt"), "2");
    var j = Run(Move(B(""), A("f"))); var u = History.Undo(History.Get(j.Id)!); Run(u.spec!); Eq(File.ReadAllText(A("f/s/2.txt")), "2", "back"); Is(!File.Exists(B("f/1.txt")), "gone from there");
    Is(History.Undo(History.Get(j.Id)!).spec is null, "can't undo twice");
    j = Run(Copy(B("c"), A("f/1.txt"))); Run(History.Undo(History.Get(j.Id)!).spec!); Is(!File.Exists(B("c/1.txt")) && File.Exists(A("f/1.txt")), "copy undone");
});
Test("carries on after a crash without doing anything twice", () =>
{
    for (int i = 0; i < 6; i++) Make(A($"f/{i}.txt"), "n" + i);
    // what a crash leaves: two finished, one checked and named but its original not yet removed, one half-copied
    var r = new JobRecord { Id = "crash-1", Spec = Move(B(""), A("f")), Started = DateTime.Now, State = JobState.Running }; History.Save(r);
    Directory.CreateDirectory(B("f")); var lines = new List<string>();
    foreach (int i in new[] { 0, 1 }) { File.Move(A($"f/{i}.txt"), B($"f/{i}.txt")); lines.Add(System.Text.Json.JsonSerializer.Serialize(new ItemResult(A($"f/{i}.txt"), B($"f/{i}.txt"), 2, Outcome.Done), AppPaths.Line)); }
    File.WriteAllLines(Path.Combine(AppPaths.History, "crash-1.jsonl"), lines); File.Copy(A("f/2.txt"), B("f/2.txt")); File.WriteAllText(B("f/~orbit-12345678.part"), "half");
    Eq(Engine.Unfinished().Count, 1, "found"); var j = en.Resume(Engine.Unfinished()[0]); while (j.Active || en.Busy) Thread.Sleep(5);
    Eq(Directory.GetFiles(B("f")).Length, 6, "exactly six files"); Is(!Directory.Exists(A("f")), "source gone"); Eq(j.DoneCount, 6, "done"); Eq(Engine.Unfinished().Count, 0, "finished");
});
Test("removes the folder a move left empty, only when asked and never with something in it", () =>
{
    Make(A("p/f/1.txt")); Run(Move(B(""), A("p/f/1.txt"))); Is(Directory.Exists(A("p/f")), "left alone");
    Make(A("p/f/2.txt")); Make(A("p/g/3.txt")); Make(A("p/g/4.txt")); var s = Move(B(""), A("p/f/2.txt"), A("p/g/3.txt")); s.CleanFolders = true; Run(s); Is(!Directory.Exists(A("p/f")), "removed"); Is(Directory.Exists(A("p/g")), "kept: it has a file");
});
Test("pause, carry on, and the speed limit", () =>
{
    Make(P("big.bin"), new string('x', 4_000_000)); en.SpeedLimit = 4; var w = Stopwatch.StartNew();
    var j = en.Add(Move(B(""), "usb://k/big.bin")); Thread.Sleep(200); j.Pause(); Thread.Sleep(600); long at = j.BytesDone; Eq(j.State, JobState.Paused, "state"); Thread.Sleep(300); Eq(j.BytesDone, at, "nothing moves"); j.Resume();
    while (j.Active) Thread.Sleep(5); Is(w.Elapsed.TotalSeconds > 1.4, "slowed: " + w.Elapsed); Eq(j.DoneCount, 1, "done");
});
Test("stopping leaves no half files and keeps the original", () => { Make(P("big.bin"), new string('x', 8_000_000)); en.SpeedLimit = 4; var j = en.Add(Move(B(""), "usb://k/big.bin")); Thread.Sleep(400); j.Stop(); while (j.Active || en.Busy) Thread.Sleep(5); Eq(Directory.GetFiles(B("")).Length, 0, "nothing there"); Is(File.Exists(P("big.bin")), "still on the phone"); });
Test("PC to phone, and deleting on the phone", () => { Make(A("f/1.txt"), "1"); Run(Copy("usb://k/Pictures", A("f"))); Eq(File.ReadAllText(P("Pictures/f/1.txt")), "1", "there"); Run(new() { Kind = JobKind.Delete, Sources = { "usb://k/Pictures/f" } }); Is(!Directory.Exists(P("Pictures/f")), "deleted"); });
Test("renaming many: numbers, clashes, swaps", () =>
{
    Make(A("a.txt"), "A"); Make(A("b.txt"), "B"); var es = Fs.Local.List(A("")).OrderBy(e => e.Name).ToList();
    var p = new RenameRules { NewName = "pic #", Digits = 2 }.Preview(es, Array.Empty<string>()); Eq(p[1].name, "pic 02.txt", "numbered");
    Is(new RenameRules { NewName = "same", Find = " 00", Digits = 1 }.Preview(es, new[] { "same 1.txt" })[0].problem is not null, "clash noticed");
    var (done, bad) = RenameRules.Run(new[] { (es[0], "b.txt", (string?)null), (es[1], "a.txt", null) }); Eq(done.Count, 2, "swapped"); Eq(bad.Count, 0, "none failed"); Eq(File.ReadAllText(A("a.txt")), "B", "a is B");
    Is(new RenameRules { Find = "(", Pattern = true }.Preview(es, Array.Empty<string>())[0].problem is not null, "bad pattern");
});
Test("comparing two folders", () =>
{
    var t = DateTime.Now; Make(A("same.txt"), "1", t); Make(B("same.txt"), "1", t); Make(A("new.txt"), "12", t); Make(B("new.txt"), "1", t.AddDays(-1)); Make(A("mine.txt")); Make(B("theirs.txt"));
    var (x, y) = Compare.Folders(Fs.Local.List(A("")), A(""), Fs.Local.List(B("")), B("")); Eq(x[A("same.txt")], Mark.Same, "same"); Eq(x[A("new.txt")], Mark.Newer, "newer"); Eq(y[B("new.txt")], Mark.Older, "older"); Eq(x[A("mine.txt")], Mark.OnlyHere, "mine"); Eq(y[B("theirs.txt")], Mark.OnlyHere, "theirs");
});
Test("paths", () =>
{
    Eq(PathX.Parent("usb://k/Internal/DCIM"), "usb://k/Internal", "up"); Eq(PathX.Parent("usb://k"), PathX.ThisPc, "top"); Eq(PathX.Name("wifi://id/DCIM/"), "DCIM", "name"); Eq(PathX.Root("usb://k/a/b"), "usb://k", "root"); Eq(PathX.Rest("usb://k/a/b"), "a/b", "rest");
    Is(PathX.IsInside("usb://k/a/b", "usb://k/a") && !PathX.IsInside("usb://k/ab", "usb://k/a"), "inside"); Eq(string.Join(",", new[] { "10.png", "9.png", "a2", "A10" }.OrderBy(x => x, NaturalComparer.I)), "9.png,10.png,a2,A10", "order");
    if (OperatingSystem.IsWindows()) { Eq(PathX.Parent(@"C:\"), PathX.ThisPc, "drive"); Eq(PathX.Parent(@"C:\a"), @"C:\", "to the drive"); }
});
Test("a very long folder path works", () => { string deep = string.Join('/', Enumerable.Repeat(new string('d', 60), 7)); Make(A("src.txt"), "deep"); Run(Move(B(deep), A("src.txt"))); Eq(File.ReadAllText(B(deep + "/src.txt")), "deep", "there"); });

try { Directory.Delete(root, true); } catch { }
Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;
