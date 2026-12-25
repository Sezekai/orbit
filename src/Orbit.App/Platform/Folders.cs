using System.Collections.Concurrent;
using System.IO;
using System.IO.Enumeration;
using Orbit.Core;

namespace Orbit.App.Platform;

/// <summary>
/// How many items each folder holds, and the size of everything in it with its subfolders. Counted in the background: the
/// folders on screen first, then the others in the same place. The last answer is shown while a folder is counted again.
/// </summary>
public static class Folders
{
    /// <summary>Items is what you'd see on opening it (a subfolder counts as one). Files and Size include every subfolder.</summary>
    public sealed record Fact(int Items, int Hidden, int Subfolders, long Size, long Files, DateTime Counted, DateTime Added, TimeSpan Took = default) { public bool Sized => Size >= 0; }

    private static readonly ConcurrentDictionary<string, Fact> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> OldCount = new(StringComparer.OrdinalIgnoreCase), OldSize = new(StringComparer.OrdinalIgnoreCase);
    public static event Action<string>? Ready;
    /// <summary>All the sizes one list asked for are in.</summary>
    public static event Action<object>? AllIn;

    public static Fact? Of(string path) => Known.GetValueOrDefault(path);
    public static bool IsEmpty(string path) { try { return !new System.IO.Enumeration.FileSystemEnumerable<bool>(path, (ref System.IO.Enumeration.FileSystemEntry e) => true, new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }).Any(); } catch { return false; } }
    public static bool Can(string path) => path != PathX.ThisPc && !PathX.IsUsb(path);

    private sealed class Want { public string[] Seen = Array.Empty<string>(), All = Array.Empty<string>(); public bool Sizes, Told; public long Turn; public int CountAt, SizeAt; public void Again() { CountAt = SizeAt = 0; Told = false; } }
    private static readonly object Gate = new();
    private static readonly Dictionary<object, Want> Wants = new();
    private static readonly LinkedList<string> Asked = new();
    private static readonly ManualResetEventSlim More = new(false);
    private static bool _started; private static long _turn;

    public static void See(object owner, string[] seen, string[] all, bool sizes)
    {
        lock (Gate)
        {
            if (!Wants.TryGetValue(owner, out var w)) Wants[owner] = w = new();
            if (!ReferenceEquals(w.All, all)) w.Again(); w.Seen = seen; w.All = all; w.Sizes = sizes; w.Turn = ++_turn; Start();
        }
        More.Set();
    }
    public static void Leave(object owner) { lock (Gate) Wants.Remove(owner); }
    /// <summary>One folder, before anything else (the mouse is on it).</summary>
    public static void Ask(string path) { if (!Can(path)) return; lock (Gate) { Asked.Remove(path); Asked.AddFirst(path); while (Asked.Count > 3) Asked.RemoveLast(); Start(); } More.Set(); }
    /// <summary>Something in it changed, so it and every folder it's in are counted again when they're next seen.</summary>
    public static void Forget(string path) { lock (Gate) { for (string? p = path; p is not null && p != PathX.ThisPc; p = PathX.Parent(p)) if (Known.ContainsKey(p)) { OldCount.Add(p); OldSize.Add(p); } foreach (var w in Wants.Values) w.Again(); } More.Set(); }

    private static void Start()
    {
        if (_started) return; _started = true;
        new Thread(Count) { IsBackground = true, Name = "Orbit: folder counts", Priority = ThreadPriority.BelowNormal }.Start();
        new Thread(Add) { IsBackground = true, Name = "Orbit: folder sizes", Priority = ThreadPriority.Lowest }.Start();
    }
    private static bool NeedCount(string p) => !Known.TryGetValue(p, out var f) || f.Counted < DateTime.Now.AddMinutes(-15) || OldCount.Contains(p) && f.Counted < DateTime.Now.AddSeconds(-1);
    private static bool NeedSize(string p) => !Known.TryGetValue(p, out var f) || !f.Sized || f.Added < DateTime.Now.AddMinutes(-15) || OldSize.Contains(p) && f.Added < DateTime.Now.AddSeconds(-Math.Max(6, f.Took.TotalSeconds * 10)); // something being written all the time isn't added up all the time
    private static string? Next(bool sizes)
    {
        Func<string, bool> need = sizes ? NeedSize : NeedCount; object? done = null; string? found = null;
        lock (Gate)
        {
            found = Asked.FirstOrDefault(need);
            if (found is null) foreach (var (o, w) in Wants.OrderByDescending(w => w.Value.Turn)) { if (sizes && !w.Sizes) continue; found = w.Seen.FirstOrDefault(need); if (found is null) { int at = sizes ? w.SizeAt : w.CountAt; while (at < w.All.Length && !need(w.All[at])) at++; if (sizes) w.SizeAt = at; else w.CountAt = at; if (at < w.All.Length) found = w.All[at]; } if (found is not null) break; if (sizes && !w.Told) { w.Told = true; done = o; break; } }
        }
        if (done is not null) AllIn?.Invoke(done);
        return found;
    }
    private static bool Wanted(string p) { lock (Gate) return Asked.Contains(p) || Wants.Values.Any(w => w.Sizes && w.All.Contains(p, StringComparer.OrdinalIgnoreCase)); }

    private static void Count()
    {
        while (true)
        {
            if (Next(false) is not { } p) { More.Wait(1500); More.Reset(); continue; }
            lock (Gate) OldCount.Remove(p);
            int items = 0, hidden = 0, sub = 0;
            try
            {
                if (PathX.IsLocal(p)) foreach (var (dir, hid) in new FileSystemEnumerable<(bool, bool)>(p, (ref FileSystemEntry e) => (e.IsDirectory, (e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0), new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 })) { if (hid) hidden++; else { items++; if (dir) sub++; } }
                else foreach (var e in Fs.For(p).List(p)) { if (e.Hidden) hidden++; else { items++; if (e.IsDir) sub++; } }
            }
            catch { items = -1; }
            Known.AddOrUpdate(p, _ => new(items, hidden, sub, -1, 0, DateTime.Now, default), (_, f) => f with { Items = items, Hidden = hidden, Subfolders = sub, Counted = DateTime.Now });
            Ready?.Invoke(p);
        }
    }

    private static void Add()
    {
        var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }; int idle = 0;
        while (true)
        {
            // a transfer needs the disk more
            if (Engine.I.Current is { State: JobState.Running }) { Thread.Sleep(700); continue; }
            if (Next(true) is not { } p) { Thread.Sleep(700); if (++idle % 9 == 0) lock (Gate) foreach (var w in Wants.Values) w.SizeAt = 0; continue; }
            var began = System.Diagnostics.Stopwatch.StartNew(); lock (Gate) OldSize.Remove(p); long size = 0, files = 0; bool left = false; int n = 0;
            try
            {
                if (PathX.IsLocal(p))
                    foreach (var len in new FileSystemEnumerable<long>(p, (ref FileSystemEntry e) => e.IsDirectory ? -1 : e.Length, opt)) { if (len >= 0) { size += len; files++; } if (++n % 8192 == 0 && !Wanted(p)) { left = true; break; } }
                else
                {
                    var todo = new Stack<string>(); todo.Push(p);
                    while (todo.TryPop(out var d) && !left) { foreach (var e in Fs.For(d).List(d)) if (e.IsDir) todo.Push(e.Path); else { size += Math.Max(0, e.Size); files++; } if (!Wanted(p)) left = true; }
                }
            }
            catch { size = size > 0 ? size : 0; }
            if (left) continue;
            Known.AddOrUpdate(p, _ => new(-1, 0, 0, size, files, default, DateTime.Now, began.Elapsed), (_, f) => f with { Size = size, Files = files, Added = DateTime.Now, Took = began.Elapsed });
            Ready?.Invoke(p);
        }
    }

    /// <summary>"Empty", or what's in it and how big it is, as shown when the mouse rests on a folder.</summary>
    public static string Say(string path)
    {
        if (!Can(path)) return ""; var f = Of(path); if (f is null || f.Counted == default) return "Counting…"; if (f.Items < 0) return "This folder can't be opened"; if (f.Items == 0 && f.Hidden == 0) return "Empty folder";
        int files = f.Items - f.Subfolders; var l = new List<string>(); if (files > 0) l.Add(Human.Count(files, "file")); if (f.Subfolders > 0) l.Add(Human.Count(f.Subfolders, "folder")); if (f.Hidden > 0) l.Add($"{f.Hidden:N0} hidden");
        string s = (f.Items == 0 ? "Empty folder, apart from " : "") + string.Join(", ", l);
        return s + "\n" + (f.Sized ? $"Size: {Human.Size(f.Size)}" + (f.Subfolders > 0 ? $" ({Human.Count(f.Files, "file")} with subfolders)" : "") : "Size: adding it up…");
    }
}
