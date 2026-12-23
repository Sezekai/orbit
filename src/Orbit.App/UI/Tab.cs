using System.Collections.Concurrent;
using System.IO;
using System.Windows.Threading;
using Orbit.Core;

namespace Orbit.App.UI;

/// <summary>One open folder: what's in it, how it's sorted and shown, what's selected, and where you've been.</summary>
public sealed class Tab
{
    public TabSpec Spec { get; }
    public string Path => Spec.Path;
    public List<Entry> Items { get; private set; } = new();
    private List<Entry> _all = new();
    public int AllCount => _all.Count;
    public HashSet<string> Selected { get; set; } = new();
    public int Focus { get; set; }
    public int Anchor { get; set; }
    public double Offset { get; set; }
    public string Filter { get; private set; } = "";
    public bool Loading { get; private set; }
    public string? Problem { get; private set; }
    public Dictionary<string, Mark>? Marks { get; set; }
    private readonly Stack<(string path, double offset, string? pick)> _back = new(), _forward = new();
    public bool CanBack => _back.Count > 0;
    public bool CanForward => _forward.Count > 0;
    private CancellationTokenSource? _cts;
    private readonly Dispatcher _ui = System.Windows.Application.Current.Dispatcher;
    private FileSystemWatcher? _watch; private DispatcherTimer? _soon;
    private string? _pick; private double _goto = -1;

    /// <summary>The list, the path or the state changed.</summary>
    public event Action? Changed;

    public Tab(TabSpec s) { Spec = s; }
    public string Title => Path == PathX.ThisPc ? "This PC" : PathX.Parent(Path) == PathX.ThisPc ? DriveName(Path) : PathX.Name(Path);

    public static string DriveName(string root)
    {
        if (PathX.IsUsb(root)) return (Fs.Usb as Platform.UsbFs)?.NameOfPhone(root) + " (cable)";
        if (PathX.IsWifi(root)) return Phone.Phones.NameOf(PathX.Key(root)) + " (Wi-Fi)";
        try { var d = new DriveInfo(root); string l = d.IsReady && d.VolumeLabel.Length > 0 ? d.VolumeLabel : d.DriveType == DriveType.Removable ? "USB drive" : "Local disk"; return $"{l} ({root.TrimEnd('\\')})"; } catch { return root; }
    }

    // ---- going places ----
    public void Go(string path, string? pick = null)
    {
        if (PathX.IsLocal(path) && path.Length == 2 && path[1] == ':') path += "\\";
        if (!PathX.Same(path, Path)) { _back.Push((Path, Offset, SelectedOne())); _forward.Clear(); }
        Open(path, pick, 0);
    }
    private string? SelectedOne() => Selected.Count == 1 ? Selected.First() : null;
    public void Back() { if (_back.TryPop(out var b)) { _forward.Push((Path, Offset, SelectedOne())); Open(b.path, b.pick, b.offset); } }
    public void Forward() { if (_forward.TryPop(out var b)) { _back.Push((Path, Offset, SelectedOne())); Open(b.path, b.pick, b.offset); } }
    public void Up() { if (PathX.Parent(Path) is { } p) Go(p, Path); }

    private void Open(string path, string? pick, double offset)
    {
        bool same = PathX.Same(path, Path) && Items.Count > 0;
        Spec.Path = path; _pick = pick; _goto = offset; Marks = null; Filter = "";
        if (!same) { _all = new(); Items = new(); Selected = new(); Focus = Anchor = 0; Offset = 0; }
        Load();
    }

    public void Close() { _cts?.Cancel(); _watch?.Dispose(); _soon?.Stop(); }

    public void Load(bool quiet = false)
    {
        _cts?.Cancel(); var cts = _cts = new CancellationTokenSource(); var ct = cts.Token; string path = Path; bool flat = Spec.Flat && path != PathX.ThisPc;
        Loading = true; if (!quiet) Problem = null; Changed?.Invoke(); Watch();
        Task.Run(() =>
        {
            var got = new List<Entry>(); string? bad = null; long last = Environment.TickCount64; bool first = !quiet;
            void Show(bool done)
            {
                var copy = done ? got : new List<Entry>(got);
                var sorted = Sorted(copy);
                _ui.BeginInvoke(() => { if (ct.IsCancellationRequested) return; Take(copy, sorted, done, bad); });
            }
            try
            {
                if (path == PathX.ThisPc) got = Computer();
                else
                {
                    var todo = new Stack<string>(); todo.Push(path);
                    while (todo.TryPop(out var f))
                    {
                        try
                        {
                            foreach (var e in Fs.For(f).List(f))
                            {
                                if (ct.IsCancellationRequested) return;
                                if (e.Name.StartsWith("~orbit-") && e.Name.EndsWith(".part")) continue;
                                if (e.IsDir && flat) { if (!e.IsLink && (Settings.I.ShowHidden || !e.Hidden)) todo.Push(e.Path); continue; }
                                got.Add(e);
                                if (!quiet && Environment.TickCount64 - last > (first ? 180 : 700)) { first = false; Show(false); last = Environment.TickCount64; }
                            }
                        }
                        catch (Exception e) when (flat && f != path && e is not OperationCanceledException) { }
                    }
                }
            }
            catch (Exception e) { bad = Reasons.Explain(e, path).Text; }
            if (!ct.IsCancellationRequested) Show(true);
        }, ct);
    }

    private void Take(List<Entry> all, List<Entry> sorted, bool done, string? bad)
    {
        _all = all; Items = sorted; Loading = !done; if (done) Problem = bad;
        if (Filter.Length > 0) Items = Items.Where(Matches).ToList();
        if (Selected.Count > 0 && done) { var here = Items.Select(e => e.Path).ToHashSet(); Selected.RemoveWhere(p => !here.Contains(p)); }
        if (_pick is { } p && Items.FindIndex(e => PathX.Same(e.Path, p)) is >= 0 and var i) { Selected = new() { Items[i].Path }; Focus = Anchor = i; Wanted = i; _pick = null; }
        if (_goto >= 0 && done) { Offset = _goto; _goto = -1; }
        if (done) Sizes();
        Changed?.Invoke();
    }
    /// <summary>An item to scroll to, once.</summary>
    public int Wanted { get; set; } = -1;
    public void PickNext(string path) => _pick = path;

    private void Watch()
    {
        _watch?.Dispose(); _watch = null;
        if (!PathX.IsLocal(Path) || !Directory.Exists(Path)) return;
        try
        {
            var w = new FileSystemWatcher(Path) { IncludeSubdirectories = Spec.Flat, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 32768 };
            void Hit(object s, FileSystemEventArgs e) { if (e.Name?.Contains("~orbit-") != true) _ui.BeginInvoke(Soon); }
            w.Created += Hit; w.Deleted += Hit; w.Renamed += (s, e) => _ui.BeginInvoke(Soon); w.Changed += Hit; w.Error += (_, _) => _ui.BeginInvoke(Soon); w.EnableRaisingEvents = true; _watch = w;
        }
        catch { }
    }
    /// <summary>Reads the folder again in a moment; many changes at once make one reload.</summary>
    public void Soon()
    {
        if (_soon is null) { _soon = new() { Interval = TimeSpan.FromMilliseconds(700) }; _soon.Tick += (_, _) => { if (Loading) return; _soon.Stop(); Load(true); }; }
        if (!_soon.IsEnabled) { _soon.Interval = TimeSpan.FromMilliseconds(_all.Count > 20000 ? 4000 : 700); _soon.Start(); }
    }

    // ---- This PC ----
    private Dictionary<string, (long free, long total)> _space = new();
    private List<Entry> Computer()
    {
        var l = new List<Entry>(); var sp = new Dictionary<string, (long, long)>();
        foreach (var d in DriveInfo.GetDrives()) try { if (!d.IsReady) continue; sp[d.Name] = (d.AvailableFreeSpace, d.TotalSize); l.Add(new(d.Name, DriveName(d.Name), true, -1, default)); } catch { }
        foreach (var (k, n) in (Fs.Usb as Platform.UsbFs)?.Scan() ?? new()) l.Add(new("usb://" + k, n + " (cable)", true, -1, default));
        foreach (var p in Phone.Phones.List()) l.Add(new("wifi://" + p.Id, p.Name + " (Wi-Fi)", true, -1, default, !Phone.Phones.Online(p)));
        _space = sp; return l;
    }
    public string SpaceOf(Entry e) => _space.TryGetValue(e.Path, out var s) ? $"{Human.Size(s.free)} free" : PathX.IsWifi(e.Path) ? e.Hidden ? "Not connected" : "Connected" : "";

    // ---- order, groups, filter ----
    private List<Entry> Sorted(IEnumerable<Entry> l)
    {
        if (Path != PathX.ThisPc && !Settings.I.ShowHidden) l = l.Where(e => !e.Hidden);
        var list = l.ToList(); if (Path == PathX.ThisPc && Spec.Sort == "name") return (Spec.Desc ? list.OrderByDescending(e => e.Path) : list.OrderBy(e => PathX.IsRemote(e.Path)).ThenBy(e => e.Path)).ToList(); int dir = Spec.Desc ? -1 : 1; bool ff = Settings.I.FoldersFirst; var names = NaturalComparer.I; string g = Spec.Group;
        int By(Entry a, Entry b) => Spec.Sort switch { "date" => a.Modified.CompareTo(b.Modified), "size" => SizeOf(a).CompareTo(SizeOf(b)), "type" => string.Compare(Kinds.Type(a), Kinds.Type(b), StringComparison.CurrentCultureIgnoreCase), "folder" => names.Compare(FolderOf(a), FolderOf(b)), _ => 0 };
        try
        {
            list.Sort((a, b) =>
            {
                if (g.Length > 0) { int c = GroupKey(a).CompareTo(GroupKey(b)); if (c != 0) return c; }
                if (ff && a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
                int r = By(a, b); return r != 0 ? r * dir : names.Compare(a.Name, b.Name) * (Spec.Sort == "name" ? dir : 1);
            });
        }
        catch (InvalidOperationException) { } // sizes arrived while sorting; the next sort puts it right
        return list;
    }
    private IComparable GroupKey(Entry e) => Spec.Group switch
    {
        "date" => -DateRank(e.Modified), "size" => e.IsDir ? -1 : e.Size < 1 << 20 ? 0 : e.Size < 10 << 20 ? 1 : e.Size < 100 << 20 ? 2 : e.Size < 1 << 30 ? 3 : 4,
        "type" => (e.IsDir ? " " : "") + Kinds.Type(e), _ => e.Name.Length > 0 && char.IsLetter(e.Name[0]) ? char.ToUpperInvariant(e.Name[0]).ToString() : "#",
    };
    private static int DateRank(DateTime d)
    {
        var t = DateTime.Today; if (d >= t) return 1_000_000; if (d >= t.AddDays(-1)) return 999_999; if (d >= t.AddDays(-7)) return 999_998; return d.Year * 100 + d.Month;
    }
    public string GroupOf(Entry e) => Spec.Group switch
    {
        "date" => DateRank(e.Modified) switch { 1_000_000 => "Today", 999_999 => "Yesterday", 999_998 => "The last week", _ => e.Modified.Year < 1980 ? "No date" : e.Modified.ToString("MMMM yyyy") },
        "size" => GroupKey(e) switch { -1 => "Folders", 0 => "Under 1 MB", 1 => "1 to 10 MB", 2 => "10 to 100 MB", 3 => "100 MB to 1 GB", _ => "Over 1 GB" },
        "type" => e.IsDir ? "Folders" : Kinds.Type(e), "name" => (string)GroupKey(e), _ => "",
    };
    public void Resort() { Items = Sorted(_all); if (Filter.Length > 0) Items = Items.Where(Matches).ToList(); Changed?.Invoke(); }
    public void SetFilter(string f) { Filter = f.Trim(); Resort(); }
    private bool Matches(Entry e) => Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => w.Contains('*') || w.Contains('?') ? System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(w, e.Name) : e.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase));

    public string Shown(Entry e) => Settings.I.ShowExtensions || e.IsDir || Path == PathX.ThisPc || e.Ext.Length == 0 ? e.Name : System.IO.Path.GetFileNameWithoutExtension(e.Name);
    public string FolderOf(Entry e) => PathX.Relative(PathX.Parent(e.Path) ?? "", Path).Replace('/', '\\');
    public bool IsCut(string p) => Clips.CutNow.Contains(p);
    public List<Entry> SelectedEntries() => Items.Where(e => Selected.Contains(e.Path)).ToList();

    // ---- folder sizes ----
    private static readonly ConcurrentDictionary<string, (long size, DateTime at)> Known = new(StringComparer.OrdinalIgnoreCase);
    public long SizeOf(Entry e) => !e.IsDir ? e.Size : Settings.I.FolderSizes && Known.TryGetValue(e.Path, out var k) ? k.size : -1;
    private void Sizes()
    {
        if (!Settings.I.FolderSizes || !PathX.IsLocal(Path) || _cts is null) return;
        var ct = _cts.Token; var dirs = Items.Where(e => e.IsDir && !e.IsLink && !(Known.TryGetValue(e.Path, out var k) && k.at > DateTime.Now.AddMinutes(-3))).Select(e => e.Path).ToList();
        if (dirs.Count == 0) return;
        Task.Run(() =>
        {
            long last = Environment.TickCount64; var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var d in dirs)
            {
                long sum = 0;
                try { foreach (var f in new DirectoryInfo(d).EnumerateFiles("*", opt)) { if (ct.IsCancellationRequested) return; try { sum += f.Length; } catch { } } } catch { continue; }
                Known[d] = (sum, DateTime.Now);
                if (Environment.TickCount64 - last > 500) { last = Environment.TickCount64; _ui.BeginInvoke(() => { if (!ct.IsCancellationRequested) Changed?.Invoke(); }); }
            }
            _ui.BeginInvoke(() => { if (!ct.IsCancellationRequested) { if (Spec.Sort == "size") Resort(); else Changed?.Invoke(); } });
        }, ct);
    }
}
