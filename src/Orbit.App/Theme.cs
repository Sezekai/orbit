using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Orbit.Core;

namespace Orbit.App;

/// <summary>Every colour, the font and the sizes. Themes are kept in appearance.json and can be exported as files.</summary>
public sealed class Theme
{
    public string Name { get; set; } = "Dark grey";
    public Dictionary<string, string> Colours { get; set; } = new();
    public string Font { get; set; } = "Segoe UI";
    public double TextSize { get; set; } = 13;
    /// <summary>File names (and the other columns) in the file list.</summary>
    public double NameSize { get; set; } = 12;
    public double RowHeight { get; set; } = 22;
    /// <summary>Folders look as they do in File Explorer, instead of being drawn in the theme's colour.</summary>
    public bool WindowsFolders { get; set; } = true;
    public double IconScale { get; set; } = 1;
    public double Corners { get; set; } = 4;
    /// <summary>Each pane's header in its own colour.</summary>
    public bool ColourPanes { get; set; }

    public Theme Copy(string? name = null) { var t = JsonSerializer.Deserialize<Theme>(JsonSerializer.Serialize(this))!; if (name is not null) t.Name = name; return t; }
    public string this[string k] => Colours.TryGetValue(k, out var v) && Themes.Valid(v) ? v : Themes.Base[k];
}

public static class Themes
{
    /// <summary>Everything that can be coloured: key, group, name and what it is.</summary>
    public static readonly (string key, string group, string label)[] Parts =
    {
        ("ground", "Window", "Title and menu bar"), ("bars", "Window", "Toolbars and tab bars"), ("side", "Window", "Sidebar"), ("pane", "Window", "File list"), ("popup", "Window", "Menus and pop-ups"),
        ("button", "Window", "Buttons"), ("hover", "Window", "Under the mouse"), ("field", "Window", "Text boxes"), ("line", "Window", "Lines"), ("line2", "Window", "Strong lines"),
        ("text", "Text", "Text"), ("sec", "Text", "Second text"), ("faint", "Text", "Faint text"),
        ("accent", "Highlights", "Main buttons and ticks"), ("onaccent", "Highlights", "Text on main buttons"), ("select", "Highlights", "Selected files"), ("edge", "Highlights", "Edge of the active pane"), ("progress", "Highlights", "Progress bar"), ("space", "Highlights", "Used space on a drive"), ("danger", "Highlights", "Delete button, full drives, errors on the progress bar"),
        ("log", "Log", "Log background"), ("good", "Log", "Done"), ("warn", "Log", "Warnings"), ("bad", "Log", "Problems"),
        ("folder", "File icons", "Folders"), ("picture", "File icons", "Pictures"), ("video", "File icons", "Videos"), ("audio", "File icons", "Music"), ("document", "File icons", "Documents"), ("archive", "File icons", "ZIP and RAR"), ("program", "File icons", "Programs"), ("other", "File icons", "Everything else"),
        ("pane1", "Pane colours", "Pane 1"), ("pane2", "Pane colours", "Pane 2"), ("pane3", "Pane colours", "Pane 3"), ("pane4", "Pane colours", "Pane 4"), ("pane5", "Pane colours", "Pane 5"), ("pane6", "Pane colours", "Pane 6"),
    };

    private static Dictionary<string, string> D(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).ToDictionary(p => p[0], p => "#" + p[1]);

    public static readonly Dictionary<string, string> Base = D(
        "ground=17191c bars=1b1d21 side=16181b pane=131518 popup=1d2024 button=24272c hover=292d33 field=101214 line=292c31 line2=3a3e45 text=e4e6e9 sec=a4a9b1 faint=82878f " +
        "accent=5aa9e6 onaccent=08131c select=1f435f edge=5aa9e6 progress=35b558 space=35b558 danger=d13438 log=101214 good=8fcf9a warn=e8bd6a bad=f09a98 " +
        "folder=d9b26a picture=7fb8a4 video=a08fd0 audio=d08fb4 document=8fb0d8 archive=c9a27c program=9aa3ae other=8b9099 pane1=5aa9e6 pane2=7fc89a pane3=d9a86a pane4=c48fd6 pane5=e08a8a pane6=6fc6c6");

    private static Theme T(string name, string changes, bool panes = false) { var c = new Dictionary<string, string>(Base); foreach (var (k, v) in D(changes)) c[k] = v; return new() { Name = name, Colours = c, ColourPanes = panes }; }

    public static readonly List<Theme> BuiltIn = new()
    {
        T("Dark grey", ""),
        T("Black", "ground=000000 bars=060607 side=000000 pane=000000 popup=0c0c0e button=151518 hover=1c1c20 field=070708 line=1c1c1f line2=313136 text=eeeeee sec=a6a6ab faint=828288 accent=e6e6e6 onaccent=0a0a0a select=2b2b30 edge=c8c8cc log=000000 folder=c9c9ce picture=b4b4ba video=b4b4ba audio=b4b4ba document=b4b4ba archive=b4b4ba program=b4b4ba other=94949a"),
        T("Multicolour", "ground=16161d bars=1b1b24 side=17151f pane=121219 popup=1e1e29 button=272735 hover=2d2d3d field=0f0f15 line=2b2b3a line2=3e3e54 text=eeedf5 sec=aeabc0 faint=8a879e accent=ff8f5a onaccent=1d0d05 select=3a2f63 edge=ff8f5a log=0f0f15 good=5fe39a warn=ffcc55 bad=ff7d8c folder=ffc24d picture=4fd1a5 video=b18cff audio=ff7ac0 document=62b0ff archive=ff9a5c program=7fe0ea other=a7a5bb pane1=62b0ff pane2=4fd1a5 pane3=ffc24d pane4=ff7ac0 pane5=b18cff pane6=ff8f5a", true),
        T("Midnight blue", "ground=0b1222 bars=0f182c side=0a1120 pane=080e1b popup=121d35 button=1a2744 hover=1f2f52 field=070c18 line=1c2942 line2=2e4066 text=e6edf9 sec=9db0cf faint=788bac accent=6fb1ff onaccent=06111f select=1d4278 edge=6fb1ff log=070c18 folder=8fb8f0 document=a9c4ea"),
        T("Forest", "ground=0f1712 bars=131d17 side=0e1611 pane=0b120e popup=17231b button=1e2d23 hover=253729 field=0a100c line=203026 line2=34493a text=e6f1e8 sec=a1b8a6 faint=7d9483 accent=7fcf8c onaccent=07150a select=234d2f edge=7fcf8c log=0a100c folder=c9bb74 document=9cc7b8"),
        T("Light", "ground=e9ebee bars=f3f4f6 side=eceef1 pane=ffffff popup=ffffff button=ffffff hover=e2e6eb field=ffffff line=d8dce1 line2=b9bfc7 text=1c1f24 sec=505761 faint=696f79 accent=1f6fb5 onaccent=ffffff select=cfe4f7 edge=1f6fb5 progress=2b9348 space=2b9348 danger=c42b1c log=fafbfc good=22753a warn=8a5a00 bad=b3312f folder=b57f1c picture=1f8a68 video=6b4fc0 audio=b03f84 document=2f6db5 archive=a05d22 program=59626d other=6d747e pane1=1f6fb5 pane2=22753a pane3=a05d22 pane4=8a3fb0 pane5=b3312f pane6=0f7d7d"),
    };

    private sealed class Store { public int Version { get; set; } public Theme? Current { get; set; } public List<Theme> Saved { get; set; } = new(); }
    private static Store _s = new();
    public static Theme Current { get; private set; } = BuiltIn[0];
    public static List<Theme> Saved => _s.Saved;
    public static event Action? Changed;

    public static void Load()
    {
        _s = AppPaths.Load<Store>("appearance.json");
        if (_s.Version < 2)
        {
            // 1.1: a green progress bar, and rows as close together as File Explorer's (unless they'd been changed)
            _s.Version = 2; foreach (var t in _s.Saved.Append(_s.Current)) if (t is not null) { t.Colours["progress"] = t.Name == "Light" ? "#2b9348" : Base["progress"]; if (t.RowHeight == 26) t.RowHeight = 22; }
        }
        Use(_s.Current ?? BuiltIn[0], false);
    }
    public static void SaveStore() { _s.Current = Current; AppPaths.Save("appearance.json", _s); }

    public static bool Valid(string? s) => s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);
    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
    public static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    public static double Contrast(Color a, Color b)
    {
        static double L(Color c) { static double F(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B); }
        double x = L(a), y = L(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    public static void Use(Theme t, bool save = true)
    {
        t.TextSize = Math.Clamp(t.TextSize, 10, 20); t.NameSize = Math.Clamp(t.NameSize, 8, 20); t.RowHeight = Math.Clamp(t.RowHeight, 18, 48); t.Corners = Math.Clamp(t.Corners, 0, 12); t.IconScale = Math.Clamp(t.IconScale, 0.8, 2);
        Current = t;
        var r = Application.Current.Resources;
        foreach (var (k, _, _) in Parts) { var b = new SolidColorBrush(C(t[k])); b.Freeze(); r["c." + k] = b; }
        r["f.ui"] = FontOf(t.Font); r["s.text"] = t.TextSize; r["s.small"] = t.TextSize - 1; r["s.title"] = t.TextSize + 3;
        r["s.control"] = Math.Round(t.TextSize * 1.25 + 12); r["r.control"] = new CornerRadius(t.Corners); r["r.popup"] = new CornerRadius(Math.Min(12, t.Corners * 1.5 + 2));
        if (save) SaveStore();
        Changed?.Invoke();
    }
    public static FontFamily FontOf(string name) => name == "Inter" ? new FontFamily(new Uri("pack://application:,,,/"), "./Assets/Fonts/inter/#Inter") : new FontFamily(name + ", Segoe UI");
    public static readonly FontFamily Mono = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/jetbrains-mono/#JetBrains Mono");

    public static string Export(Theme t) => JsonSerializer.Serialize(new { orbit = 1, theme = t }, AppPaths.Json);
    /// <summary>Reads Orbit's own theme files, and the ones the other apps export.</summary>
    public static Theme? Import(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json); var r = d.RootElement;
            if (r.TryGetProperty("theme", out var own)) return own.Deserialize<Theme>(AppPaths.Json);
            if (!r.TryGetProperty("background", out var bg)) return null;
            var t = BuiltIn[0].Copy(r.TryGetProperty("name", out var n) ? n.GetString() ?? "Imported" : "Imported");
            void Map(JsonElement e, string from, params string[] to) { if (e.TryGetProperty(from, out var v) && v.GetString() is { } s && Valid(s)) foreach (var k in to) t.Colours[k] = s; }
            Map(bg, "ground", "ground"); Map(bg, "rail", "side"); Map(bg, "panel", "bars", "popup"); Map(bg, "raised", "button"); Map(bg, "raised2", "hover"); Map(bg, "field", "pane", "field", "log");
            Map(bg, "line", "line"); Map(bg, "line2", "line2"); Map(bg, "text", "text"); Map(bg, "sec", "sec"); Map(bg, "faint", "faint");
            if (r.TryGetProperty("states", out var st)) { Map(st, "ok", "good"); Map(st, "warn", "warn"); Map(st, "danger", "bad"); }
            if (r.TryGetProperty("accent", out var a) && a.TryGetProperty("stops", out var stops) && stops.GetArrayLength() > 0 && stops[0].GetString() is { } acc && Valid(acc))
            {
                foreach (var k in new[] { "accent", "edge" }) t.Colours[k] = acc;
                t.Colours["select"] = Hex(Mix(C(t["pane"]), C(acc), 0.28)); t.Colours["onaccent"] = Contrast(C(acc), Colors.White) > 4.5 ? "#ffffff" : "#0b0c0f";
            }
            return t;
        }
        catch { return null; }
    }
}
