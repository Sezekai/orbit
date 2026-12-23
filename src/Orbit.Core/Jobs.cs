using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Orbit.Core;

public enum JobKind { Copy, Move, Delete, Rename }
public enum JobState { Queued, Preparing, Asking, Running, Paused, Waiting, Finished, Stopped }
public enum Outcome { Done, Skipped, Failed, CopiedOnly }
public enum Choice { Overwrite, Skip, KeepBoth, FinishIfSame }

public sealed record Pair(string From, string To);

/// <summary>What was asked for: things to put into a folder, or exact from/to pairs (undo, retry, rename).</summary>
public sealed class JobSpec
{
    public JobKind Kind { get; set; }
    public List<string> Sources { get; set; } = new();
    public string? Dest { get; set; }
    public List<Pair>? Pairs { get; set; }
    public bool FullCheck { get; set; }
    public bool CleanFolders { get; set; }
    /// <summary>For retries: when the same file is already there, finish the move by removing the original.</summary>
    public bool FinishSame { get; set; }
    public string? UndoOf { get; set; }
    public string? By { get; set; }
}

public sealed record ItemResult(string From, string To, long Size, Outcome Outcome, string? Reason = null, Why Why = Why.Other, string? Fix = null, bool IsDir = false, DateTime At = default);

/// <summary>One line in the history, kept in history\id.json with every file in history\id.jsonl.</summary>
public sealed class JobRecord
{
    public string Id { get; set; } = "";
    public JobSpec Spec { get; set; } = new();
    public DateTime Started { get; set; }
    public DateTime? Ended { get; set; }
    public JobState State { get; set; }
    public int Files { get; set; }
    public int Done { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public long Bytes { get; set; }
    public double Seconds { get; set; }
    public string? Undone { get; set; }
    [JsonIgnore] public bool Unfinished => State is not (JobState.Finished or JobState.Stopped);

    [JsonIgnore]
    public string What
    {
        get
        {
            string verb = Spec.UndoOf is not null ? "Undid" : Spec.Kind switch { JobKind.Copy => "Copied", JobKind.Move => "Moved", JobKind.Delete => "Deleted", _ => "Renamed" };
            string n = Spec.UndoOf is not null ? Human.Count(Done, "change") : Human.Count(Done, "item");
            string to = Spec.Dest is { } d && Spec.Kind is JobKind.Copy or JobKind.Move && Spec.Dest is not null ? $" to {PathX.Name(Spec.Dest)}" : "";
            return $"{verb} {n}{to}";
        }
    }
}

public sealed record Conflict(int Index, Entry From, Entry To);

/// <summary>Something only the owner can decide. The transfer waits until <see cref="Reply"/>.</summary>
public sealed class Question
{
    public string Id { get; } = Guid.NewGuid().ToString("N")[..10];
    public required Job Job { get; init; }
    /// <summary>"conflicts" or "space".</summary>
    public required string Kind { get; init; }
    public string Text { get; init; } = "";
    public List<Conflict> Conflicts { get; init; } = new();
    internal readonly TaskCompletionSource<(Dictionary<int, Choice> each, Choice rest, bool stop)> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Reply(Dictionary<int, Choice>? each, Choice rest) => Done.TrySetResult((each ?? new(), rest, false));
    public void Stop() => Done.TrySetResult((new(), Choice.Skip, true));
}

/// <summary>A transfer in the queue. The numbers are read by the window (and the phone) a few times a second.</summary>
public sealed class Job
{
    public string Id { get; internal set; } = DateTime.Now.ToString("yyyyMMdd-HHmmss-") + Guid.NewGuid().ToString("N")[..4];
    public required JobSpec Spec { get; init; }
    public JobState State { get; internal set; }
    public DateTime Started { get; internal set; } = DateTime.Now;
    public DateTime? Ended { get; internal set; }
    public int FilesTotal { get; internal set; }
    public int FilesDone { get; internal set; }
    public int DoneCount { get; internal set; }
    public int SkippedCount { get; internal set; }
    public int FailedCount { get; internal set; }
    public long BytesTotal { get; internal set; }
    internal long _bytes;
    public long BytesDone => Interlocked.Read(ref _bytes);
    public string Current { get; internal set; } = "";
    public string Note { get; internal set; } = "";
    public string Summary { get; internal set; } = "";
    public ConcurrentQueue<ItemResult> Problems { get; } = new();
    /// <summary>How far along each problem happened, from 0 to 1, for the marks on the progress bar.</summary>
    public ConcurrentQueue<double> Marks { get; } = new();
    internal void Mark() => Marks.Enqueue(Math.Clamp(Units / Math.Max(1, UnitsTotal), 0, 1));
    public bool Resumed { get; internal set; }

    internal readonly CancellationTokenSource Cts = new();
    internal readonly ManualResetEventSlim Gate = new(true);
    internal readonly Stopwatch Clock = new();
    internal long LastTick = Stopwatch.GetTimestamp();
    public TimeSpan Elapsed => Clock.Elapsed;
    public bool Active => State is not (JobState.Finished or JobState.Stopped);
    /// <summary>How long nothing has moved, while it should.</summary>
    public TimeSpan Quiet => State is JobState.Running ? Stopwatch.GetElapsedTime(Interlocked.Read(ref LastTick)) : TimeSpan.Zero;

    private const long PerFile = 200_000; // small files take time too, so each counts as a bit of data
    private double Units => BytesDone + (double)FilesDone * PerFile;
    private double UnitsTotal => BytesTotal + (double)FilesTotal * PerFile;
    public double Fraction => State == JobState.Finished ? 1 : FilesTotal == 0 ? 0 : Math.Min(0.99, Units / Math.Max(1, UnitsTotal));

    private readonly Queue<(double t, double units, long bytes)> _samples = new();
    /// <summary>Speed over the last few seconds, and the time left at that rate (null until it's known).</summary>
    public (double bytesPerSecond, TimeSpan? left) Rate()
    {
        lock (_samples)
        {
            double t = Clock.Elapsed.TotalSeconds;
            if (_samples.Count == 0 || t - _samples.Last().t > 0.2) _samples.Enqueue((t, Units, BytesDone));
            while (_samples.Count > 2 && t - _samples.Peek().t > 8) _samples.Dequeue();
            var a = _samples.Peek(); double dt = t - a.t;
            if (dt < 0.8) return (0, null);
            double u = (Units - a.units) / dt;
            return (Math.Max(0, (BytesDone - a.bytes) / dt), u > 0 ? TimeSpan.FromSeconds(Math.Min(359999, (UnitsTotal - Units) / u)) : null);
        }
    }

    public string Title
    {
        get
        {
            string verb = Spec.UndoOf is not null ? "Undoing" : Spec.Kind switch { JobKind.Copy => "Copying", JobKind.Move => "Moving", JobKind.Delete => "Deleting", _ => "Renaming" };
            return Spec.Dest is { } d ? $"{verb} to {PathX.Name(d)}" : verb;
        }
    }

    public void Pause() { if (State is JobState.Running or JobState.Queued or JobState.Preparing) Gate.Reset(); }
    public void Resume() => Gate.Set();
    public bool PauseAsked => !Gate.IsSet;
    public void Stop() { Cts.Cancel(); Gate.Set(); }
}

/// <summary>The history on disk. Every file is written down as it finishes, so a crash loses nothing.</summary>
public static class History
{
    private const int Keep = 400;
    private static readonly object Gate = new();
    private static string Head(string id) => Path.Combine(AppPaths.History, id + ".json");
    private static string Items_(string id) => Path.Combine(AppPaths.History, id + ".jsonl");
    public static event Action? Changed;

    public static void Save(JobRecord r)
    {
        try { AppPaths.WriteSafely(Head(r.Id), JsonSerializer.Serialize(r, AppPaths.Json)); }
        catch (Exception e) { Log.Error("The history couldn't be saved: " + e.Message); }
        Changed?.Invoke();
    }
    internal static StreamWriter? OpenItems(string id)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.History);
            return new StreamWriter(new FileStream(Items_(id), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        }
        catch (Exception e) { Log.Error("The history couldn't be written: " + e.Message); return null; }
    }
    public static JobRecord? Get(string id)
    {
        if (id.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) return null;
        try { return JsonSerializer.Deserialize<JobRecord>(File.ReadAllText(Head(id)), AppPaths.Json); } catch { return null; }
    }
    public static List<JobRecord> All()
    {
        var list = new List<JobRecord>();
        if (!Directory.Exists(AppPaths.History)) return list;
        foreach (var f in Directory.EnumerateFiles(AppPaths.History, "*.json"))
            if (Get(Path.GetFileNameWithoutExtension(f)) is { } r) list.Add(r);
        return list.OrderByDescending(r => r.Started).ThenByDescending(r => r.Id).ToList();
    }
    public static List<ItemResult> Items(string id, int max = int.MaxValue)
    {
        var list = new List<ItemResult>();
        if (id.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) return list;
        try
        {
            using var s = new StreamReader(new FileStream(Items_(id), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            while (list.Count < max && s.ReadLine() is { } l)
                try { if (JsonSerializer.Deserialize<ItemResult>(l, AppPaths.Line) is { } i) list.Add(i); } catch { } // the last line may be cut short by a crash
        }
        catch { }
        return list;
    }
    public static void Forget(string id)
    {
        lock (Gate) { try { File.Delete(Head(id)); File.Delete(Items_(id)); } catch { } }
        Changed?.Invoke();
    }
    public static void Clear() { foreach (var r in All().Where(r => !r.Unfinished)) { try { File.Delete(Head(r.Id)); File.Delete(Items_(r.Id)); } catch { } } Changed?.Invoke(); }
    public static void Tidy() { foreach (var r in All().Where(r => !r.Unfinished).Skip(Keep)) { try { File.Delete(Head(r.Id)); File.Delete(Items_(r.Id)); } catch { } } }

    /// <summary>Writes down something done outside the queue (a rename).</summary>
    public static void Note(JobKind kind, List<Pair> pairs)
    {
        var r = new JobRecord { Id = DateTime.Now.ToString("yyyyMMdd-HHmmss-") + Guid.NewGuid().ToString("N")[..4], Spec = new() { Kind = kind }, Started = DateTime.Now, Ended = DateTime.Now, State = JobState.Finished, Files = pairs.Count, Done = pairs.Count };
        using (var w = OpenItems(r.Id)) foreach (var p in pairs) w?.WriteLine(JsonSerializer.Serialize(new ItemResult(p.From, p.To, 0, Outcome.Done, At: DateTime.Now), AppPaths.Line));
        Save(r);
    }

    /// <summary>What would undo a finished job, or why it can't be undone.</summary>
    public static (JobSpec? spec, string why) Undo(JobRecord r)
    {
        if (r.Unfinished) return (null, "It hasn't finished yet.");
        if (r.Undone is not null) return (null, "It has already been undone.");
        if (r.Spec.Kind == JobKind.Delete) return (null, "Deleted files are in the Recycle Bin: restore them from there.");
        var done = Items(r.Id).Where(i => i.Outcome == Outcome.Done && i.To.Length > 0).ToList();
        if (done.Count == 0) return (null, "Nothing was changed, so there's nothing to undo.");
        if (r.Spec.Kind == JobKind.Copy) return (new JobSpec { Kind = JobKind.Delete, Sources = done.Select(i => i.To).ToList(), UndoOf = r.Id }, "");
        done.Reverse();
        return (new JobSpec { Kind = JobKind.Move, Pairs = done.Select(i => new Pair(i.To, i.From)).ToList(), UndoOf = r.Id }, "");
    }

    public static string Export(string id)
    {
        var r = Get(id); var sb = new System.Text.StringBuilder();
        if (r is null) return "";
        sb.AppendLine($"{r.What}  ({r.Started:yyyy-MM-dd HH:mm:ss}, took {Human.Time(TimeSpan.FromSeconds(r.Seconds))})");
        sb.AppendLine($"Done {r.Done}, skipped {r.Skipped}, failed {r.Failed}, {Human.Size(r.Bytes)}").AppendLine();
        foreach (var i in Items(id)) sb.AppendLine($"{i.Outcome}\t{i.From}\t{i.To}\t{Human.Size(i.Size)}\t{i.Reason}");
        return sb.ToString();
    }
}
