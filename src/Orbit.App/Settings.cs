using System.IO;
using Orbit.Core;

namespace Orbit.App;

public enum ViewMode { Details, List, Icons }

public sealed class TabSpec
{
    public string Path { get; set; } = PathX.ThisPc;
    public ViewMode View { get; set; } = ViewMode.Details;
    public int IconSize { get; set; } = 96;
    public string Sort { get; set; } = "name";
    public bool Desc { get; set; }
    public string Group { get; set; } = "";
    public bool Flat { get; set; }
    public bool Hidden { get; set; }
    public bool FoldersFirst { get; set; } = true;
    public bool Extensions { get; set; } = true;
    /// <summary>Folders show the size of everything in them, and how many items they hold.</summary>
    public bool Sizes { get; set; } = true;
    /// <summary>The details columns, left to right (the name is always first), and any widths that were changed.</summary>
    public List<string> Columns { get; set; } = new() { "date", "type", "size", "items" };
    public Dictionary<string, double> Widths { get; set; } = new();
    /// <summary>How wide the pane was when a column was dragged past its edge. Only then can the list scroll sideways.</summary>
    public double WideAt { get; set; }

    public TabSpec Copy() { var t = (TabSpec)MemberwiseClone(); t.Columns = new(Columns); t.Widths = new(Widths); return t; }
    /// <summary>Takes over everything about how <paramref name="v"/> looks, but not where it is.</summary>
    public void LookLike(TabSpec v) { string p = Path; var c = v.Copy(); foreach (var x in typeof(TabSpec).GetProperties()) x.SetValue(this, x.GetValue(c)); Path = p; }
    public bool LooksLike(TabSpec v)
    {
        static string K(TabSpec t) => $"{t.View}|{(t.View == ViewMode.Icons ? t.IconSize : 0)}|{t.Sort}|{t.Desc}|{t.Group}|{t.Flat}|{t.Hidden}|{t.FoldersFirst}|{t.Extensions}|{t.Sizes}|{string.Join(",", t.Columns)}|{string.Join(",", t.Widths.OrderBy(w => w.Key).Select(w => $"{w.Key}{w.Value:0}"))}";
        return K(this) == K(v);
    }
}
public sealed class PaneSpec { public List<TabSpec> Tabs { get; set; } = new(); public int Active { get; set; } }
public sealed class LayoutSpec { public string Name { get; set; } = ""; public List<PaneSpec> Panes { get; set; } = new(); public int Active { get; set; } }

public sealed class Settings
{
    public static Settings I { get; private set; } = new();
    private const string File_ = "settings.json";

    public List<string> Pinned { get; set; } = new();
    public List<string> Shelf { get; set; } = new();
    public LayoutSpec? Home { get; set; }
    public LayoutSpec? Last { get; set; }
    public List<LayoutSpec> Layouts { get; set; } = new();
    /// <summary>How folders look, unless they have a view of their own.</summary>
    public TabSpec Default { get; set; } = new();
    public Dictionary<string, TabSpec> FolderViews { get; set; } = new();
    /// <summary>What's open in the sidebar's tree.</summary>
    public List<string> Expanded { get; set; } = new();
    public int Version { get; set; }
    /// <summary>From version 1.0, where these were the same for every folder. Read once, then part of each view.</summary>
    public bool ShowHidden { get; set; }
    public bool ShowExtensions { get; set; } = true;
    public bool FoldersFirst { get; set; } = true;
    public bool Thumbnails { get; set; } = true;
    public bool ConfirmDelete { get; set; } = true;

    public bool FullCheck { get; set; }
    public bool CleanFolders { get; set; }
    public bool LimitOn { get; set; }
    public double LimitMb { get; set; } = 20;
    public int StuckSeconds { get; set; } = 45;
    public bool KeepAwake { get; set; } = true;

    public bool PhoneOn { get; set; } = true;
    public int PhonePort { get; set; } = 47851;
    public bool Background { get; set; }

    public bool Sidebar { get; set; } = true;
    public double SidebarWidth { get; set; } = 210;
    public bool Preview { get; set; }
    public double PreviewWidth { get; set; } = 300;
    public double LogHeight { get; set; } = 180;
    public double[]? Window { get; set; }
    public bool Maximised { get; set; }
    public bool CheckUpdates { get; set; } = true;
    public string LastVersion { get; set; } = "";
    public string Theme { get; set; } = "Dark grey";

    public static void Load() { I = AppPaths.Load<Settings>(File_); I.Upgrade(); I.Apply(); }
    private void Upgrade()
    {
        if (Version >= 2) return; Version = 2;
        var all = new List<TabSpec> { Default }; foreach (var l in Layouts.Append(Home).Append(Last)) if (l is not null) all.AddRange(l.Panes.SelectMany(p => p.Tabs));
        foreach (var t in all) { t.Hidden = ShowHidden; t.Extensions = ShowExtensions; t.FoldersFirst = FoldersFirst; }
        SaveNow();
    }

    // ---- saved views ----
    private static string Key(string path) => PathX.IsLocal(path) ? path.TrimEnd('\\').ToLowerInvariant() : path;
    public TabSpec? ViewOf(string path) => FolderViews.GetValueOrDefault(Key(path));
    /// <summary>A folder as it should look when it's opened: its own saved view, or the default.</summary>
    public TabSpec SpecFor(string path) { var t = (ViewOf(path) ?? Default).Copy(); t.Path = path; if (path == PathX.ThisPc) t.Flat = false; return t; }
    public void SaveView(string path, TabSpec v) { var c = v.Copy(); c.Path = path; FolderViews[Key(path)] = c; Save(); }
    public void ForgetView(string path) { FolderViews.Remove(Key(path)); Save(); }
    private static System.Windows.Threading.DispatcherTimer? _later;
    /// <summary>Saves shortly after, so a slider doesn't write the file fifty times.</summary>
    public void Save()
    {
        Apply();
        if (_later is null) { _later = new() { Interval = TimeSpan.FromMilliseconds(400) }; _later.Tick += (_, _) => { _later.Stop(); SaveNow(); }; }
        _later.Stop(); _later.Start();
    }
    public void SaveNow() => AppPaths.Save(File_, this);
    private void Apply()
    {
        LimitMb = Math.Clamp(LimitMb, 0.5, 2000); StuckSeconds = Math.Clamp(StuckSeconds, 15, 600);
        Engine.I.SpeedLimit = LimitOn ? LimitMb : 0;
        Engine.I.StuckAfter = TimeSpan.FromSeconds(StuckSeconds);
    }
}
