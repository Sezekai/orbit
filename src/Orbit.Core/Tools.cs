using System.Text.RegularExpressions;

namespace Orbit.Core;

/// <summary>Renaming many files at once: find and replace, text before and after, numbers, capitals.</summary>
public sealed class RenameRules
{
    public string Find { get; set; } = "";
    public string Replace { get; set; } = "";
    public bool Pattern { get; set; }
    public string Before { get; set; } = "";
    public string After { get; set; } = "";
    /// <summary>A whole new name; # becomes the number.</summary>
    public string NewName { get; set; } = "";
    public int Start { get; set; } = 1;
    public int Digits { get; set; } = 3;
    /// <summary>"", "lower", "upper" or "title".</summary>
    public string Case { get; set; } = "";
    public string NewExt { get; set; } = "";

    public string Apply(string name, bool isDir, int index)
    {
        string ext = isDir ? "" : Path.GetExtension(name), stem = ext.Length == name.Length ? name : name[..^ext.Length];
        if (ext.Length == name.Length) ext = "";
        string num = (Start + index).ToString().PadLeft(Math.Clamp(Digits, 1, 9), '0');
        if (NewName.Length > 0) stem = NewName.Contains('#') ? NewName.Replace("#", num) : NewName + " " + num;
        if (Find.Length > 0)
            stem = Pattern ? Regex.Replace(stem, Find, Replace, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)) : stem.Replace(Find, Replace, StringComparison.CurrentCultureIgnoreCase);
        stem = Case switch { "lower" => stem.ToLower(), "upper" => stem.ToUpper(), "title" => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(stem.ToLower()), _ => stem };
        stem = Before.Replace("#", num) + stem + After.Replace("#", num);
        if (NewExt.Length > 0 && !isDir) ext = "." + NewExt.TrimStart('.');
        return stem + ext;
    }

    /// <summary>The new names, each with what's wrong with it (or null).</summary>
    public List<(Entry entry, string name, string? problem)> Preview(IReadOnlyList<Entry> files, IEnumerable<string> others)
    {
        var list = new List<(Entry, string, string?)>();
        var used = new HashSet<string>(others, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < files.Count; i++)
        {
            string n; string? bad;
            try { n = Apply(files[i].Name, files[i].IsDir, i); bad = NameRules.Problem(n, PathX.Parent(files[i].Path) ?? ""); }
            catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException) { n = files[i].Name; bad = "The pattern in Find isn't valid."; }
            if (bad is null && !used.Add(n)) bad = "Another file has this name.";
            list.Add((files[i], n, bad));
        }
        return list;
    }

    /// <summary>Does the renaming (through temporary names when files swap names). Returns how many, and what went wrong.</summary>
    public static (List<Pair> done, List<(string, string)> failed) Run(IEnumerable<(Entry entry, string name, string? problem)> plan)
    {
        var done = new List<Pair>(); var failed = new List<(string, string)>(); var second = new List<(string at, string from, string name)>();
        var todo = plan.Where(p => p.problem is null && p.name != p.entry.Name).ToList();
        var now = todo.Select(p => p.entry.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (e, name, _) in todo)
        {
            string to = PathX.Join(PathX.Parent(e.Path)!, name);
            try
            {
                if (now.Contains(to) && !PathX.Same(to, e.Path)) { string mid = $"~orbit-{Guid.NewGuid().ToString("N")[..8]}.part"; Fs.For(e.Path).Rename(e.Path, mid); second.Add((PathX.Join(PathX.Parent(e.Path)!, mid), e.Path, name)); }
                else { Fs.For(e.Path).Rename(e.Path, name); done.Add(new(e.Path, to)); }
            }
            catch (Exception x) { failed.Add((e.Name, Reasons.Explain(x, e.Path).Text)); }
        }
        foreach (var (at, from, name) in second)
            try { Fs.For(at).Rename(at, name); done.Add(new(from, PathX.Join(PathX.Parent(from)!, name))); }
            catch (Exception x)
            {
                try { Fs.For(at).Rename(at, PathX.Name(from)); failed.Add((PathX.Name(from), Reasons.Explain(x, at).Text)); }
                catch { failed.Add((PathX.Name(from), $"It's now called {PathX.Name(at)}, because something else took its name.")); }
            }
        if (done.Count > 0) History.Note(JobKind.Rename, done);
        return (done, failed);
    }
}

public enum Mark { None, OnlyHere, Newer, Older, Different, Same }

public static class Compare
{
    /// <summary>What each file in <paramref name="a"/> is, next to the files in <paramref name="b"/>. Keys are names, or paths below the folder in flat view.</summary>
    public static (Dictionary<string, Mark> a, Dictionary<string, Mark> b) Folders(IEnumerable<Entry> a, string rootA, IEnumerable<Entry> b, string rootB)
    {
        static Dictionary<string, Entry> By(IEnumerable<Entry> l, string root)
        {
            var d = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in l) d[PathX.Relative(e.Path, root).Replace('/', '\\')] = e;
            return d;
        }
        var x = By(a, rootA); var y = By(b, rootB);
        var ma = new Dictionary<string, Mark>(); var mb = new Dictionary<string, Mark>();
        foreach (var (k, e) in x)
        {
            if (!y.TryGetValue(k, out var o)) { ma[e.Path] = Mark.OnlyHere; continue; }
            if (e.IsDir || o.IsDir) { ma[e.Path] = mb[o.Path] = e.IsDir == o.IsDir ? Mark.Same : Mark.Different; continue; }
            double dt = (e.Modified - o.Modified).TotalSeconds;
            // phones and FAT drives round times, and a whole hour is only a clock change
            bool sameTime = Math.Abs(dt) <= 3 || Math.Abs(Math.Abs(dt) - 3600) <= 3;
            if (e.Size == o.Size) { ma[e.Path] = mb[o.Path] = Mark.Same; }
            else if (sameTime) { ma[e.Path] = mb[o.Path] = Mark.Different; }
            else { ma[e.Path] = dt > 0 ? Mark.Newer : Mark.Older; mb[o.Path] = dt > 0 ? Mark.Older : Mark.Newer; }
        }
        foreach (var (k, e) in y) if (!x.ContainsKey(k)) mb[e.Path] = Mark.OnlyHere;
        return (ma, mb);
    }
}
