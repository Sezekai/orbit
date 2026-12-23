using System.Diagnostics;
using System.Text.Json;

namespace Orbit.Core;

/// <summary>
/// Runs the queue, one transfer at a time, one file at a time: copy it under a temporary name, check it, give it its real name,
/// and only then remove the original. A file that can't be done is written down with the reason and the rest carries on.
/// </summary>
public sealed class Engine
{
    public static readonly Engine I = new();

    private readonly LinkedList<Job> _queue = new();
    private readonly object _lock = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;

    /// <summary>MB per second, 0 for no limit.</summary>
    public double SpeedLimit { get; set; }
    /// <summary>How long a phone may stay silent on one file before it's given up on.</summary>
    public TimeSpan StuckAfter { get; set; } = TimeSpan.FromSeconds(45);
    /// <summary>Sends things to the Recycle Bin and returns why not (null when they went). The Windows app fills this in.</summary>
    public Func<string, string?> Recycle { get; set; } = _ => "there's no Recycle Bin here";
    public Func<string, bool> HasRecycleBin { get; set; } = _ => false;
    public Action<bool>? KeepAwake { get; set; }
    /// <summary>Folders that are never removed for being empty (Downloads, Pictures…).</summary>
    public Func<string, bool> Protected { get; set; } = _ => false;

    public event Action? Changed;
    public event Action<Job>? Finished;
    /// <summary>A folder whose contents changed, so open lists can refresh.</summary>
    public event Action<string>? Touched;

    public Job? Current { get; private set; }
    public Question? Pending { get; private set; }
    public List<Job> Queue { get { lock (_lock) return _queue.ToList(); } }
    public bool Busy { get { lock (_lock) return Current is not null || _queue.Count > 0; } }

    public Job Add(JobSpec spec) => Enqueue(new Job { Spec = spec });
    private Job Enqueue(Job j)
    {
        lock (_lock)
        {
            _queue.AddLast(j);
            if (_thread is null) { _thread = new Thread(Loop) { IsBackground = true, Name = "Orbit: transfers" }; _thread.Start(); }
        }
        _wake.Set(); Changed?.Invoke();
        return j;
    }

    /// <summary>Transfers that were cut off by a crash or a restart.</summary>
    public static List<JobRecord> Unfinished() => History.All().Where(r => r.Unfinished).ToList();
    public Job Resume(JobRecord r) => Enqueue(new Job { Spec = r.Spec, Id = r.Id, Resumed = true, Started = r.Started });
    public static void GiveUp(JobRecord r) { r.State = JobState.Stopped; r.Ended = DateTime.Now; History.Save(r); }

    public void StopAll() { lock (_lock) { foreach (var j in _queue) { j.State = JobState.Stopped; } _queue.Clear(); } Current?.Stop(); Pending?.Stop(); Changed?.Invoke(); }
    public void Remove(Job j) { bool was; lock (_lock) was = _queue.Remove(j); if (was) j.State = JobState.Stopped; else { j.Stop(); if (Pending?.Job == j) Pending.Stop(); } Changed?.Invoke(); }

    private void Loop()
    {
        while (true)
        {
            Job? j = null;
            lock (_lock) if (_queue.First is { } n) { j = n.Value; _queue.RemoveFirst(); Current = j; }
            if (j is null) { _wake.WaitOne(); continue; }
            KeepAwake?.Invoke(true);
            try { new Run(this, j).Go(); }
            catch (Exception e) { Log.Crash(e, "transferring"); Log.Error("The transfer stopped because of a problem in Orbit: " + e.Message); j.State = JobState.Stopped; j.Summary = "Stopped by a problem in Orbit: " + e.Message; }
            lock (_lock) Current = null;
            if (Queue.Count == 0) KeepAwake?.Invoke(false);
            Changed?.Invoke(); Finished?.Invoke(j);
        }
    }

    private sealed class Item
    {
        public required string Src; public required string Dst; public Entry? Info; public Entry? There;
        public bool IsDir, Whole; public long Size; public DateTime Modified; public Choice? Do; public int Drops;
    }

    private sealed class Run(Engine en, Job j)
    {
        private readonly JobRecord rec = new();
        private StreamWriter? items;
        private readonly List<Item> plan = new();
        private readonly Dictionary<string, HashSet<string>> names = new(StringComparer.OrdinalIgnoreCase); // names used in each destination folder
        private readonly HashSet<string> made = new(StringComparer.OrdinalIgnoreCase), touched = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> broken = new(StringComparer.OrdinalIgnoreCase); // destination folders that couldn't be made
        private HashSet<string> before = new();
        private JobSpec S => j.Spec;
        private CancellationToken Ct => j.Cts.Token;
        private long limitStart; private double limitBytes;

        public void Go()
        {
            if (j.Resumed && History.Get(j.Id) is { } old)
            {
                var had = History.Items(j.Id);
                before = had.Where(i => i.Outcome == Outcome.Done).Select(i => i.From).ToHashSet();
                rec.Done = old.Done; j.DoneCount = before.Count; rec.Bytes = old.Bytes;
            }
            rec.Id = j.Id; rec.Spec = S; rec.Started = j.Started; rec.State = JobState.Running;
            History.Save(rec);
            items = History.OpenItems(j.Id);
            j.Clock.Start(); j.State = JobState.Preparing;
            string verb = S.Kind switch { JobKind.Copy => "Copying", JobKind.Move => "Moving", JobKind.Delete => "Deleting", _ => "Renaming" };
            Log.Info($"{(S.UndoOf is null ? verb : "Undoing")}{(S.Dest is null ? "" : " to " + S.Dest)}{(j.Resumed ? " (carrying on from before)" : "")}…");
            try
            {
                if (S.Kind == JobKind.Delete) Deletes();
                else { Prepare(); Ask(); Space(); j.State = JobState.Running; foreach (var it in plan) { Wait(); One(it); } Clean(); }
                j.State = JobState.Finished;
            }
            catch (OperationCanceledException) { j.State = JobState.Stopped; }
            finally { items?.Dispose(); j.Clock.Stop(); }
            Finish();
        }

        private void Finish()
        {
            j.Ended = DateTime.Now; j.Current = "";
            string verb = S.UndoOf is not null ? "Undid" : S.Kind switch { JobKind.Copy => "Copied", JobKind.Move => "Moved", JobKind.Delete => "Deleted", _ => "Renamed" };
            int left = Math.Max(0, j.FilesTotal - j.FilesDone);
            j.Summary = $"{(j.State == JobState.Stopped ? "Stopped. " : "")}{verb} {Human.Count(j.DoneCount, "item")}"
                + (j.SkippedCount > 0 ? $", skipped {j.SkippedCount}" : "") + (j.FailedCount > 0 ? $", {j.FailedCount} couldn't be done" : "")
                + (left > 0 && j.State == JobState.Stopped ? $", {left} not reached" : "") + $" · took {Human.Time(j.Elapsed)}";
            Keep(); rec.Ended = j.Ended; rec.State = j.State; History.Save(rec);
            if (S.UndoOf is { } u && j.State == JobState.Finished && j.DoneCount > 0 && History.Get(u) is { } o) { o.Undone = j.Id; History.Save(o); }
            foreach (var t in touched) en.Touched?.Invoke(t);
            if (j.FailedCount > 0) Log.Warn(j.Summary); else Log.Good(j.Summary);
        }
        private void Keep()
        {
            rec.Files = j.FilesTotal; rec.Done = j.DoneCount; rec.Skipped = j.SkippedCount; rec.Failed = j.FailedCount; rec.Bytes = j.BytesDone; rec.Seconds = j.Elapsed.TotalSeconds;
        }

        private void Result(ItemResult r)
        {
            r = r with { At = DateTime.Now };
            switch (r.Outcome)
            {
                case Outcome.Done: j.DoneCount++; Log.Good($"{(S.UndoOf is not null ? "Put back" : S.Kind switch { JobKind.Copy => "Copied", JobKind.Move => "Moved", JobKind.Delete => "Deleted", _ => "Renamed" })}: {PathX.Name(r.From)}{(r.Reason is null ? "" : " (" + r.Reason + ")")}"); break;
                case Outcome.Skipped: j.SkippedCount++; Log.Info($"Skipped: {PathX.Name(r.From)} ({r.Reason})"); break;
                default: j.FailedCount++; j.Problems.Enqueue(r); j.Mark(); Log.Warn($"{(r.Outcome == Outcome.CopiedOnly ? "Copied but not removed" : "Couldn't be done")}: {r.From}. {r.Reason}"); break;
            }
            try { items?.WriteLine(JsonSerializer.Serialize(r, AppPaths.Line)); } catch { }
        }
        private void Bad(string from, string to, Reason why, long size = 0, string? fix = null, bool dir = false)
        {
            j.FilesDone++;
            Result(new(from, to, size, Outcome.Failed, why.Text, why.Why, fix, dir));
        }

        // ---- waiting: pause, the speed limit, a phone that went away ----
        private void Wait()
        {
            Ct.ThrowIfCancellationRequested();
            if (j.Gate.IsSet) return;
            var was = j.State; j.State = JobState.Paused; j.Clock.Stop(); en.Changed?.Invoke();
            j.Gate.Wait(Ct);
            j.State = was; j.Clock.Start(); limitStart = 0; en.Changed?.Invoke();
            Interlocked.Exchange(ref j.LastTick, Stopwatch.GetTimestamp());
        }
        private void Moved(long n)
        {
            Interlocked.Add(ref j._bytes, n);
            Interlocked.Exchange(ref j.LastTick, Stopwatch.GetTimestamp());
            Wait();
            double max = en.SpeedLimit * 1_000_000;
            if (max <= 0) { limitStart = 0; return; }
            if (limitStart == 0 || Stopwatch.GetElapsedTime(limitStart).TotalSeconds > 5) { limitStart = Stopwatch.GetTimestamp(); limitBytes = 0; }
            limitBytes += n;
            double ahead = limitBytes / max - Stopwatch.GetElapsedTime(limitStart).TotalSeconds;
            if (ahead > 0.005) { Ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Min(ahead, 2))); Interlocked.Exchange(ref j.LastTick, Stopwatch.GetTimestamp()); }
            Ct.ThrowIfCancellationRequested();
        }
        private void WaitForDevice(params string[] paths)
        {
            var was = j.State; j.State = JobState.Waiting; j.Clock.Stop();
            string gone = paths.FirstOrDefault(p => !Up(p)) ?? paths[0];
            j.Note = PathX.IsRemote(gone) ? "The phone was disconnected. Connect it again and Orbit carries on by itself." : $"The drive {PathX.Root(gone)} was disconnected. Connect it again and Orbit carries on by itself.";
            Log.Warn(j.Note); en.Changed?.Invoke();
            while (true)
            {
                if (Ct.WaitHandle.WaitOne(1500)) Ct.ThrowIfCancellationRequested();
                if (paths.All(Up)) break;
            }
            Log.Info("It's connected again, so the transfer carries on.");
            j.Note = ""; j.State = was; j.Clock.Start(); en.Changed?.Invoke();
            Interlocked.Exchange(ref j.LastTick, Stopwatch.GetTimestamp());
        }
        private static bool Up(string p) { try { return Fs.For(p).IsAvailable(p); } catch { return false; } }

        // ---- the plan ----
        private void Prepare()
        {
            if (S.Pairs is { } pairs) foreach (var p in pairs) Expand(p.From, p.To);
            else foreach (var s in S.Sources) Expand(s, PathX.Join(S.Dest!, PathX.Name(s)));
            j.Current = "";
        }

        private void Expand(string from, string to)
        {
            Wait();
            j.Current = PathX.Name(from);
            Entry? e;
            while (true)
            {
                try { e = Fs.For(from).Stat(from); break; }
                catch (Exception x) when (x is not OperationCanceledException)
                {
                    if (!Up(from)) { WaitForDevice(from); continue; }
                    j.FilesTotal++; Bad(from, to, Reasons.Explain(x, from)); return;
                }
            }
            if (e is null)
            {
                if (before.Contains(from)) return;
                j.FilesTotal++; Bad(from, to, new(Why.Missing, "It isn't there any more. It may have been moved or deleted.")); return;
            }
            Expand(e, to);
        }

        private void Expand(Entry e, string to)
        {
            if (before.Contains(e.Path)) return;
            if (NameRules.Problem(PathX.Name(to), PathX.Parent(to) ?? to) is { } bad && !PathX.Same(e.Path, to))
            {
                j.FilesTotal++; Bad(e.Path, to, new(Why.Name, bad), Math.Max(0, e.Size), NameRules.Fix(PathX.Name(to), PathX.Parent(to) ?? to), e.IsDir); return;
            }
            bool move = S.Kind != JobKind.Copy;
            if (!e.IsDir) { Add(new Item { Src = e.Path, Dst = to, Info = e, Size = Math.Max(0, e.Size), Modified = e.Modified }); return; }

            if (PathX.Same(e.Path, to) && !move) to = PathX.Join(PathX.Parent(to)!, Free(to, true));
            else if (PathX.Same(e.Path, to) && e.Path == to) { j.FilesTotal++; j.FilesDone++; Result(new(e.Path, to, 0, Outcome.Skipped, "it's already there", IsDir: true)); return; }
            else if (PathX.IsInside(to, e.Path) && !PathX.Same(e.Path, to)) { j.FilesTotal++; Bad(e.Path, to, new(Why.Other, "A folder can't go inside itself."), dir: true); return; }

            Entry? there = null;
            try { there = Fs.For(to).Stat(to); } catch { }
            if (there is { IsDir: false }) { j.FilesTotal++; Bad(e.Path, to, new(Why.Name, "There's already a file with this folder's name there."), fix: Free(to, true), dir: true); return; }
            if (move && (there is null || PathX.Same(e.Path, to)) && Fs.For(e.Path).SamePlace(e.Path, to)) { Add(new Item { Src = e.Path, Dst = to, Info = e, IsDir = true, Whole = true, Modified = e.Modified }); return; }
            if (e.IsLink) { j.FilesTotal++; Bad(e.Path, to, new(Why.Other, "It's a link to another folder, which Orbit doesn't follow. Move or copy the folder it points to instead."), dir: true); return; }

            plan.Add(new Item { Src = e.Path, Dst = to, Info = e, IsDir = true, Modified = e.Modified });
            List<Entry> inside;
            while (true)
            {
                Wait();
                try { inside = Fs.For(e.Path).List(e.Path).ToList(); break; }
                catch (Exception x) when (x is not OperationCanceledException)
                {
                    if (!Up(e.Path)) { WaitForDevice(e.Path); continue; }
                    j.FilesTotal++; Bad(e.Path, to, Reasons.Explain(x, e.Path), dir: true); return;
                }
            }
            foreach (var c in inside) Expand(c, PathX.Join(to, c.Name));
        }

        private void Add(Item it)
        {
            j.FilesTotal++; j.BytesTotal += it.Size;
            string folder = PathX.Parent(it.Dst)!, name = PathX.Name(it.Dst);
            if (it.Src == it.Dst || PathX.Same(it.Src, it.Dst) && S.Kind == JobKind.Copy)
            {
                if (S.Kind == JobKind.Copy) { it.Dst = PathX.Join(folder, Free(it.Dst, it.IsDir)); Names(folder).Add(PathX.Name(it.Dst)); plan.Add(it); }
                else { j.FilesTotal--; j.BytesTotal -= it.Size; Result(new(it.Src, it.Dst, it.Size, Outcome.Skipped, "it's already there")); }
                return;
            }
            var used = Names(folder);
            if (used.Contains(name) && !PathX.Same(it.Src, it.Dst))
            {
                Entry? there = null;
                try { there = Fs.For(it.Dst).Stat(it.Dst); } catch { }
                // two files in this same transfer end up with one name (a phone allows Photo.jpg beside photo.jpg): keep both
                if (there is null) it.Dst = PathX.Join(folder, Free(it.Dst, it.IsDir));
                else it.There = there;
            }
            Names(folder).Add(PathX.Name(it.Dst));
            plan.Add(it);
        }

        private HashSet<string> Names(string folder)
        {
            if (names.TryGetValue(folder, out var n)) return n;
            n = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                var fs = Fs.For(folder);
                if (fs.Stat(folder) is { IsDir: true })
                    foreach (var e in fs.List(folder))
                    {
                        // a half-copied file left by the run that was cut off
                        if (j.Resumed && e.Name.StartsWith("~orbit-") && e.Name.EndsWith(".part")) { try { fs.DeleteFile(e.Path); } catch { } continue; }
                        n.Add(e.Name);
                    }
            }
            catch { }
            return names[folder] = n;
        }
        private string Free(string path, bool dir) { var used = Names(PathX.Parent(path)!); return NameRules.Free(PathX.Name(path), dir, used.Contains); }

        // ---- questions ----
        private void Ask()
        {
            var clash = plan.Where(i => i.There is not null).ToList();
            foreach (var c in clash.ToList())
            {
                if (c.There!.IsDir != c.IsDir) { c.Do = Choice.KeepBoth; clash.Remove(c); }
                else if (S.UndoOf is not null) { c.Do = Choice.KeepBoth; clash.Remove(c); }
                else if (S.Kind == JobKind.Move && (S.FinishSame || j.Resumed) && c.There.Size == c.Size) { c.Do = Choice.FinishIfSame; clash.Remove(c); }
            }
            if (clash.Count == 0) return;
            var q = new Question { Job = j, Kind = "conflicts", Text = $"{Human.Count(clash.Count, "file")} already exist{(clash.Count == 1 ? "s" : "")} there.", Conflicts = clash.Select((c, i) => new Conflict(i, c.Info!, c.There!)).ToList() };
            var (each, rest) = Put(q);
            for (int i = 0; i < clash.Count; i++) clash[i].Do = each.TryGetValue(i, out var c) ? c : rest;
        }

        private (Dictionary<int, Choice>, Choice) Put(Question q)
        {
            var was = j.State; j.State = JobState.Asking; j.Clock.Stop(); en.Pending = q; en.Changed?.Invoke();
            try
            {
                q.Done.Task.Wait(Ct);
                var (each, rest, stop) = q.Done.Task.Result;
                if (stop) { j.Stop(); Ct.ThrowIfCancellationRequested(); }
                return (each, rest);
            }
            finally { en.Pending = null; j.State = was; j.Clock.Start(); en.Changed?.Invoke(); }
        }

        private void Space()
        {
            foreach (var g in plan.Where(i => !i.IsDir && i.Do != Choice.Skip && i.Do != Choice.FinishIfSame && !(S.Kind != JobKind.Copy && Fs.For(i.Src).SamePlace(i.Src, i.Dst))).GroupBy(i => PathX.IsWifi(i.Dst) || PathX.IsUsb(i.Dst) ? PathX.Root(i.Dst) + "/" + PathX.Rest(i.Dst).Split('/')[0] : PathX.Root(i.Dst)))
            {
                long need = g.Sum(i => i.Size);
                long? free = null;
                try { string at = PathX.Parent(g.First().Dst)!; free = Fs.For(at).FreeSpace(PathX.IsRemote(at) ? at : PathX.Root(at)); } catch { }
                if (free is { } f && need > f)
                    Put(new Question { Job = j, Kind = "space", Text = $"This needs {Human.Size(need)}, but only {Human.Size(f)} is free on {PathX.Name(g.Key)}. You can carry on with as much as fits, and the rest stays where it is." });
            }
        }

        // ---- one file ----
        private void One(Item it)
        {
            string name = PathX.Name(it.Src);
            if (it.IsDir && !it.Whole) { MakeFolder(it.Dst, it.Src); return; }
            j.Current = name;
            if (it.Do == Choice.Skip) { j.FilesDone++; Interlocked.Add(ref j._bytes, it.Size); Result(new(it.Src, it.Dst, it.Size, Outcome.Skipped, "a file with this name is already there")); return; }
            if (it.Do == Choice.KeepBoth && it.There is not null) { it.Dst = PathX.Join(PathX.Parent(it.Dst)!, Free(it.Dst, it.IsDir)); Names(PathX.Parent(it.Dst)!).Add(PathX.Name(it.Dst)); }
            long start = j.BytesDone;
            for (int attempt = 1; ; attempt++)
            {
                Wait();
                if (halves.Count > 0) ClearHalves();
                try
                {
                    string? note = Do(it, out bool onlyCopied);
                    j.FilesDone++;
                    Interlocked.Exchange(ref j._bytes, start + it.Size);
                    touched.Add(PathX.Parent(it.Src)!); touched.Add(PathX.Parent(it.Dst)!);
                    Result(new(it.Src, it.Dst, it.Size, onlyCopied ? Outcome.CopiedOnly : Outcome.Done, note, IsDir: it.IsDir));
                    return;
                }
                catch (OperationCanceledException) when (Ct.IsCancellationRequested) { Interlocked.Exchange(ref j._bytes, start); throw; }
                catch (Exception e)
                {
                    Interlocked.Exchange(ref j._bytes, start);
                    var why = Reasons.Explain(e, it.Src);
                    // the phone or drive went away: wait for it, then try this file again. If the same file does it
                    // every time, the file is the problem, so it's skipped.
                    if (!Up(it.Src) || !Up(it.Dst) || why.Why == Why.DeviceGone)
                    {
                        if (++it.Drops < 3) { WaitForDevice(it.Src, it.Dst); continue; }
                        why = new(Why.Damaged, "The connection broke every time this file was read, so the file is probably damaged. Try opening it on the phone.");
                        WaitForDevice(it.Src, it.Dst);
                    }
                    else if (why.Why is Why.Other or Why.Changed && attempt < 3) { Ct.WaitHandle.WaitOne(400 * attempt); continue; }
                    if (halves.Count > 0) ClearHalves();
                    Interlocked.Add(ref j._bytes, it.Size);
                    Bad(it.Src, it.Dst, why, it.Size, why.Why == Why.Name ? NameRules.Fix(PathX.Name(it.Dst), PathX.Parent(it.Dst)!) : null, it.IsDir);
                    return;
                }
            }
        }

        private bool MakeFolder(string folder, string? like = null)
        {
            if (made.Contains(folder)) return true;
            string? up = PathX.Parent(folder);
            if (broken.Contains(folder) || up is not null && broken.Contains(up)) { broken.Add(folder); return false; }
            try
            {
                var fs = Fs.For(folder);
                if (fs.Stat(folder) is null)
                {
                    if (up is not null && up != PathX.ThisPc && !made.Contains(up) && fs.Stat(up) is null && !MakeFolder(up)) { broken.Add(folder); return false; }
                    fs.CreateFolder(folder);
                    if (up is not null) touched.Add(up);
                }
                made.Add(folder);
                return true;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (!Up(folder)) { WaitForDevice(folder); return MakeFolder(folder, like); }
                broken.Add(folder);
                Log.Warn($"The folder {folder} couldn't be made. {Reasons.Explain(e, folder).Text}");
                return false;
            }
        }

        private string? Do(Item it, out bool onlyCopied)
        {
            onlyCopied = false;
            var from = Fs.For(it.Src); var to = Fs.For(it.Dst);
            string folder = PathX.Parent(it.Dst)!;
            bool move = S.Kind != JobKind.Copy;
            if (!MakeFolder(folder)) throw new FileProblem(Why.Denied, "The folder it goes into couldn't be made.");

            if (it.Do == Choice.FinishIfSame)
            {
                if (from.Stat(it.Src) is not { } a || to.Stat(it.Dst) is not { } b || a.Size != b.Size || !Guard(it.Src, () => from.Hash(it.Src, Quietly, Ct)).AsSpan().SequenceEqual(Guard(it.Dst, () => to.Hash(it.Dst, Quietly, Ct))))
                {
                    it.Dst = PathX.Join(folder, Free(it.Dst, false)); Names(folder).Add(PathX.Name(it.Dst)); it.Do = null; it.There = null; // different after all: keep both
                }
                else { from.DeleteFile(it.Src); return "the same file was already there"; }
            }

            if (move && from.SamePlace(it.Src, it.Dst))
            {
                if (it.Do == Choice.Overwrite) PutAside(it.Dst);
                else if (!PathX.Same(it.Src, it.Dst) && to.Stat(it.Dst) is not null) it.Dst = PathX.Join(folder, LateName(it.Dst, it.IsDir));
                Surely(it.Src, () => from.MoveWithin(it.Src, it.Dst), () => from.Stat(it.Src) is null && to.Stat(it.Dst) is not null);
                return null;
            }

            if (to.LargestFile(it.Dst) is { } most && it.Size > most) throw new FileProblem(Why.TooBig, "The file is too big for that drive (a FAT32 drive can't hold files over 4 GB).");
            var first = from.Stat(it.Src) ?? throw new FileProblem(Why.Missing, "It isn't there any more. It may have been moved or deleted.");
            long size = Math.Max(0, first.Size);
            if (it.Do != Choice.Overwrite && to.Stat(it.Dst) is not null) it.Dst = PathX.Join(folder, LateName(it.Dst, false));
            string tmp = to.TemporaryNames || it.Do == Choice.Overwrite ? PathX.Join(folder, $"~orbit-{Guid.NewGuid().ToString("N")[..8]}.part") : it.Dst;
            bool written = false;
            try
            {
                Interlocked.Exchange(ref j.LastTick, Stopwatch.GetTimestamp());
                if (from is LocalFs l && to is LocalFs) { written = true; l.Copy(it.Src, tmp, Moved, Ct); }
                else if (PathX.IsUsb(it.Src) && PathX.IsUsb(it.Dst) && PathX.Root(it.Src) == PathX.Root(it.Dst))
                {
                    // a phone on a cable can't send and receive at once, so the file waits on the PC in between
                    string mid = Path.Combine(Path.GetTempPath(), $"~orbit-{Guid.NewGuid().ToString("N")[..8]}.part");
                    try
                    {
                        Guard(it.Src, () => { using var s = new TickStream(from.OpenRead(it.Src), n => Moved(n - n / 2)); Fs.Local.Write(mid, s, size, it.Modified, Ct); return 0; });
                        if (new FileInfo(mid).Length != size) throw new FileProblem(Why.Damaged, "Only part of the file could be read, so it's probably damaged.");
                        written = true;
                        Guard(it.Dst, () => { using var s = new TickStream(Fs.Local.OpenRead(mid), n => Moved(n / 2)); to.Write(tmp, s, size, it.Modified, Ct); return 0; });
                    }
                    finally { try { File.Delete(mid); } catch { } }
                }
                else Guard(PathX.IsRemote(it.Src) ? it.Src : it.Dst, () =>
                {
                    using var s = new TickStream(from.OpenRead(it.Src), Moved);
                    written = true;
                    to.Write(tmp, s, size, it.Modified, Ct);
                    if (s.Total != size) throw new FileProblem(Why.Damaged, $"Only {Human.Size(s.Total)} of its {Human.Size(size)} could be read, so the file is probably damaged.");
                    return 0;
                });
                var got = to.Stat(tmp) ?? throw new FileProblem(Why.Changed, "The copy disappeared before it could be checked.");
                if (got.Size >= 0 && got.Size != size) throw new FileProblem(Why.Damaged, $"The copy came out the wrong size ({Human.Size(got.Size)} instead of {Human.Size(size)}).");
                if (from.Stat(it.Src) is { } now && (now.Size != first.Size || now.Modified != first.Modified)) throw new FileProblem(Why.Changed, "The file was changed by something else while it was being copied.");
                if (S.FullCheck)
                {
                    j.Note = "Checking " + PathX.Name(it.Src);
                    var a = Guard(it.Src, () => from.Hash(it.Src, Quietly, Ct)); var b = Guard(it.Dst, () => to.Hash(tmp, Quietly, Ct));
                    j.Note = "";
                    if (!a.AsSpan().SequenceEqual(b)) throw new FileProblem(Why.Damaged, "The copy doesn't match the original. The drive, cable or memory may be faulty.");
                }
                if (it.Do == Choice.Overwrite && to.Stat(it.Dst) is not null) PutAside(it.Dst);
                if (tmp != it.Dst) Surely(it.Dst, () => to.Rename(tmp, PathX.Name(it.Dst)), () => to.Stat(tmp) is null && to.Stat(it.Dst)?.Size == got.Size);
                written = false; // it's in place now, so nothing below may take it away
                Surely(it.Dst, () => to.SetModified(it.Dst, first.Modified), () => false);
            }
            catch
            {
                j.Note = "";
                if (written) try { if (to.Stat(tmp) is not null) to.DeleteFile(tmp); } catch { halves.Add(tmp); }
                throw;
            }
            if (!move) return null;
            try
            {
                // the original only goes if it's still the file that was copied
                Surely(it.Src, () => { if (from.Stat(it.Src) is { } o && (o.Size != first.Size || o.Modified != first.Modified)) throw new FileProblem(Why.Changed, "It was changed by something else after it was copied."); from.DeleteFile(it.Src); }, () => from.Stat(it.Src) is null);
                return null;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                onlyCopied = true;
                return "It was copied and checked, but the original couldn't be removed. " + Reasons.Explain(e, it.Src).Text;
            }
        }

        /// <summary>
        /// A last small step (a rename, removing the original) that must not be lost when a phone or drive disconnects at that very
        /// moment: it waits, looks whether the step happened after all, and does it again if it didn't.
        /// </summary>
        private void Surely(string path, Action step, Func<bool> happened)
        {
            for (int n = 1; ; n++)
            {
                try { if (n > 1 && happened()) return; step(); return; }
                catch (Exception e) when (e is not OperationCanceledException && n < 4 && (!Up(path) || Reasons.Explain(e, path).Why == Why.DeviceGone)) { WaitForDevice(path); }
            }
        }
        /// <summary>Half-copied files that couldn't be cleared up because their device had gone.</summary>
        private readonly HashSet<string> halves = new();
        private void ClearHalves() { foreach (var h in halves.ToList()) try { if (!Up(h)) continue; var fs = Fs.For(h); if (fs.Stat(h) is not null) fs.DeleteFile(h); halves.Remove(h); } catch { } }

        private string LateName(string path, bool dir) { var fs = Fs.For(path); string f = PathX.Parent(path)!; string n = NameRules.Free(PathX.Name(path), dir, x => Names(f).Contains(x) || fs.Stat(PathX.Join(f, x)) is not null); Names(f).Add(n); return n; }

        /// <summary>The file being replaced goes to the Recycle Bin where there is one.</summary>
        private void PutAside(string path)
        {
            if (PathX.IsLocal(path) && en.HasRecycleBin(path)) { if (en.Recycle(path) is { } no) throw new FileProblem(Why.Locked, "The file already there couldn't be replaced: " + no + "."); }
            else Fs.For(path).DeleteFile(path);
        }
        private void Quietly(long n) { Interlocked.Exchange(ref j.LastTick, Stopwatch.GetTimestamp()); Wait(); }

        /// <summary>Runs something that reads from a phone on its own thread, so a file the phone chokes on can be given up on.</summary>
        private T Guard<T>(string path, Func<T> work)
        {
            if (!PathX.IsRemote(path)) return work();
            Interlocked.Exchange(ref j.LastTick, Stopwatch.GetTimestamp());
            var t = Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            while (!((IAsyncResult)t).AsyncWaitHandle.WaitOne(250))
            {
                if (j.State != JobState.Running || Stopwatch.GetElapsedTime(Interlocked.Read(ref j.LastTick)) < en.StuckAfter) continue;
                try { Fs.For(path).Abort(path); } catch { }
                if (!((IAsyncResult)t).AsyncWaitHandle.WaitOne(8000)) _ = t.ContinueWith(x => x.Exception, TaskScheduler.Default);
                throw new FileProblem(Why.Stuck, "The phone stopped sending this file partway, so the file is probably damaged. Try opening it on the phone.");
            }
            return t.GetAwaiter().GetResult();
        }

        // ---- after a move ----
        private void Clean()
        {
            if (S.Kind != JobKind.Move) return;
            // the folders that were moved: gone once they're empty, so one with a skipped file in it stays
            for (int i = plan.Count - 1; i >= 0; i--)
                if (plan[i] is { IsDir: true, Whole: false } d && !broken.Contains(d.Dst)) Remove(d.Src);
            for (int i = 0; i < plan.Count; i++) if (plan[i] is { IsDir: true, Whole: false } d && d.Modified.Year > 1980) try { Fs.For(d.Dst).SetModified(d.Dst, d.Modified); } catch { }
            if (!S.CleanFolders || S.UndoOf is not null) return;
            foreach (var up in S.Sources.Select(PathX.Parent).Where(p => p is not null and not PathX.ThisPc).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string top = PathX.Root(up!);
                bool shallow = PathX.IsRemote(up!) ? PathX.Rest(up!).Split('/').Length < 3 : PathX.Same(up!, top);
                if (!shallow && !en.Protected(up!) && !PathX.IsInside(S.Dest ?? "", up!)) Remove(up!, true);
            }
        }
        private void Remove(string folder, bool say = false)
        {
            try
            {
                var fs = Fs.For(folder);
                if (fs.Stat(folder) is null || fs.List(folder).Any()) return;
                fs.DeleteEmptyFolder(folder); touched.Add(PathX.Parent(folder)!);
                if (say) Log.Info($"Removed the empty folder {folder}");
            }
            catch (Exception e) { Log.Warn($"The empty folder {folder} couldn't be removed. {Reasons.Explain(e, folder).Text}"); }
        }

        // ---- deleting ----
        private void Deletes()
        {
            j.State = JobState.Running; j.FilesTotal = S.Sources.Count;
            foreach (var p in S.Sources)
            {
                Wait(); j.Current = PathX.Name(p); Interlocked.Exchange(ref j.LastTick, Stopwatch.GetTimestamp());
                try
                {
                    var fs = Fs.For(p); var e = fs.Stat(p);
                    if (e is null) { if (S.UndoOf is null) Bad(p, "", new(Why.Missing, "It isn't there any more.")); else { j.FilesDone++; Result(new(p, "", 0, Outcome.Skipped, "it isn't there any more")); } continue; }
                    if (PathX.IsLocal(p))
                    {
                        if (en.Recycle(p) is { } no) throw new FileProblem(Why.Locked, "It couldn't go to the Recycle Bin: " + no + ".");
                    }
                    else Erase(fs, e);
                    j.FilesDone++; touched.Add(PathX.Parent(p)!);
                    Result(new(p, "", Math.Max(0, e.Size), Outcome.Done, IsDir: e.IsDir));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e) { Bad(p, "", Reasons.Explain(e, p)); }
            }
        }
        private void Erase(Fs fs, Entry e)
        {
            Wait();
            if (!e.IsDir) { fs.DeleteFile(e.Path); return; }
            foreach (var c in fs.List(e.Path).ToList()) Erase(fs, c);
            fs.DeleteEmptyFolder(e.Path);
        }
    }

    /// <summary>What trying the failed files again looks like: the same places, with names that work where the name was the trouble.</summary>
    public static JobSpec? Retry(JobRecord r, IEnumerable<ItemResult> problems, bool fixNames)
    {
        var pairs = problems.Where(p => p.Outcome is Outcome.Failed or Outcome.CopiedOnly)
            .Select(p => new Pair(p.From, fixNames && p.Fix is { } f && PathX.Parent(p.To) is { } up ? PathX.Join(up, f) : p.To)).ToList();
        if (pairs.Count == 0) return null;
        return r.Spec.Kind == JobKind.Delete
            ? new JobSpec { Kind = JobKind.Delete, Sources = pairs.Select(p => p.From).ToList() }
            : new JobSpec { Kind = r.Spec.Kind, Pairs = pairs, Dest = r.Spec.Dest, FullCheck = r.Spec.FullCheck, FinishSame = true };
    }
}
