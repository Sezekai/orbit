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
    public TabSpec Copy() => (TabSpec)MemberwiseClone();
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
    /// <summary>How a new tab looks.</summary>
    public TabSpec Default { get; set; } = new();
    public bool ShowHidden { get; set; }
    public bool ShowExtensions { get; set; } = true;
    public bool FolderSizes { get; set; }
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

    public static void Load() { I = AppPaths.Load<Settings>(File_); I.Apply(); }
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
