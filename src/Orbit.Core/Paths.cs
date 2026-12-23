namespace Orbit.Core;

/// <summary>A file or folder in a listing. Size is -1 when it isn't known (folders).</summary>
public sealed record Entry(string Path, string Name, bool IsDir, long Size, DateTime Modified, bool Hidden = false, bool IsLink = false)
{
    public string Ext => IsDir ? "" : PathX.Ext(Name);
}

/// <summary>
/// Paths, wherever they are. Local ones are ordinary Windows paths. A phone on a cable is usb://key/Internal storage/DCIM, a
/// phone on the Wi-Fi is wifi://id/DCIM, and "pc:" is the list of drives and phones.
/// </summary>
public static class PathX
{
    public const string ThisPc = "pc:";

    public static bool IsRemote(string p) => p.StartsWith("usb://", StringComparison.Ordinal) || p.StartsWith("wifi://", StringComparison.Ordinal);
    public static bool IsUsb(string p) => p.StartsWith("usb://", StringComparison.Ordinal);
    public static bool IsWifi(string p) => p.StartsWith("wifi://", StringComparison.Ordinal);
    public static bool IsLocal(string p) => !IsRemote(p) && p != ThisPc;

    public static string Join(string folder, string name) =>
        IsRemote(folder) ? folder.TrimEnd('/') + "/" + name.Replace('\\', '/').TrimStart('/') : System.IO.Path.Combine(folder, name);

    /// <summary>The folder above, or null for "pc:". A drive or phone sits under "pc:".</summary>
    public static string? Parent(string p)
    {
        if (p == ThisPc) return null;
        if (IsRemote(p))
        {
            int start = p.IndexOf("://", StringComparison.Ordinal) + 3;
            string t = p.TrimEnd('/');
            int i = t.LastIndexOf('/');
            return i <= start ? ThisPc : t[..i];
        }
        string trimmed = System.IO.Path.TrimEndingDirectorySeparator(p);
        return System.IO.Path.GetDirectoryName(trimmed) is { Length: > 0 } d ? d : ThisPc;
    }

    public static string Name(string p)
    {
        if (p == ThisPc) return "This PC";
        if (IsRemote(p)) { string t = p.TrimEnd('/'); return t[(t.LastIndexOf('/') + 1)..]; }
        string n = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(p));
        return n.Length == 0 ? p : n;
    }

    public static string Ext(string name)
    {
        int i = name.LastIndexOf('.');
        return i <= 0 || i == name.Length - 1 ? "" : name[(i + 1)..].ToLowerInvariant();
    }

    /// <summary>The drive or phone a path is on: "C:\", "usb://key", "wifi://id".</summary>
    public static string Root(string p)
    {
        if (!IsRemote(p)) return System.IO.Path.GetPathRoot(p) ?? p;
        int start = p.IndexOf("://", StringComparison.Ordinal) + 3;
        int i = p.IndexOf('/', start);
        return i < 0 ? p : p[..i];
    }

    /// <summary>The id between the scheme and the first slash of a phone's path.</summary>
    public static string Key(string p) { string r = Root(p); return r[(r.IndexOf("://", StringComparison.Ordinal) + 3)..]; }
    /// <summary>What comes after the phone's id, without a slash in front.</summary>
    public static string Rest(string p) { string r = Root(p); return p.Length <= r.Length ? "" : p[r.Length..].Trim('/'); }

    public static StringComparison Case(string p) => IsRemote(p) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
    public static bool Same(string a, string b) => string.Equals(Trim(a), Trim(b), Case(a));
    private static string Trim(string p) => IsRemote(p) ? p.TrimEnd('/') : p == ThisPc ? p : System.IO.Path.TrimEndingDirectorySeparator(p);

    /// <summary>True when <paramref name="p"/> is <paramref name="folder"/> or somewhere inside it.</summary>
    public static bool IsInside(string p, string folder)
    {
        string a = Trim(p), b = Trim(folder);
        if (string.Equals(a, b, Case(a))) return true;
        char sep = IsRemote(b) ? '/' : System.IO.Path.DirectorySeparatorChar;
        return a.StartsWith(b.EndsWith(sep) ? b : b + sep, Case(a));
    }

    /// <summary>The part of <paramref name="p"/> below <paramref name="folder"/>.</summary>
    public static string Relative(string p, string folder)
    {
        if (!IsInside(p, folder)) return Name(p);
        string b = Trim(folder);
        return p.Length <= b.Length ? "" : p[b.Length..].TrimStart('/', '\\');
    }
}

/// <summary>What a name may look like where it's going, and a name that would work when it may not.</summary>
public static class NameRules
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };
    private const string BadChars = "<>:\"/\\|?*";

    /// <summary>Why <paramref name="name"/> can't be used at <paramref name="destination"/>, or null when it can.</summary>
    public static string? Problem(string name, string destination)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The name is empty.";
        if (name is "." or "..") return "That isn't a name a file can have.";
        if (PathX.IsRemote(destination))
        {
            // Android allows 255 bytes, and a Japanese letter is 3 of them
            int bytes = System.Text.Encoding.UTF8.GetByteCount(name);
            if (bytes > 255) return $"The name is too long for the phone ({bytes} bytes; the most is 255, and letters like Japanese ones count as 3).";
            var bad = name.Where(c => BadChars.Contains(c) || c < 32).Distinct().ToArray();
            return bad.Length > 0 ? $"The phone doesn't allow {List(bad)} in a name." : null;
        }
        if (name.Length > 255) return $"The name is too long ({name.Length} characters; the most Windows allows is 255).";
        var chars = name.Where(c => BadChars.Contains(c) || c < 32).Distinct().ToArray();
        if (chars.Length > 0) return $"Windows doesn't allow {List(chars)} in a name.";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Windows doesn't allow a name to end with a dot or a space.";
        if (Reserved.Contains(name.Split('.')[0].TrimEnd())) return $"\"{name.Split('.')[0]}\" is a name Windows keeps for itself.";
        return null;
    }

    private static string List(char[] cs) => string.Join(" ", cs.Select(c => c < 32 ? "a hidden character" : c.ToString()));

    /// <summary>A name as close as possible to <paramref name="name"/> that works at the destination.</summary>
    public static string Fix(string name, string destination)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in name) sb.Append(c < 32 ? '_' : c switch { ':' => '-', '"' => '\'', '/' or '\\' or '|' => '-', '<' => '(', '>' => ')', '?' or '*' => '_', _ => c });
        string s = sb.ToString().Trim().TrimEnd('.', ' ');
        if (s.Length == 0) s = "file";
        if (Reserved.Contains(s.Split('.')[0].TrimEnd())) s = "_" + s;
        string ext = System.IO.Path.GetExtension(s);
        if (ext.Length > 16) ext = "";
        string stem = s[..^ext.Length];
        bool Fits(string x) => PathX.IsRemote(destination) ? System.Text.Encoding.UTF8.GetByteCount(x) <= 240 : x.Length <= 200;
        if (!Fits(stem + ext))
        {
            while (stem.Length > 1 && !Fits(stem + ext))
                stem = stem[..^(char.IsLowSurrogate(stem[^1]) && stem.Length > 2 ? 2 : 1)];
            stem = stem.TrimEnd('.', ' ');
        }
        return stem + ext;
    }

    /// <summary>"name (2).ext", "name (3).ext"… the first that <paramref name="taken"/> says is free.</summary>
    public static string Free(string name, bool isDir, Func<string, bool> taken)
    {
        if (!taken(name)) return name;
        string ext = isDir ? "" : System.IO.Path.GetExtension(name), stem = ext.Length == name.Length ? name : name[..^ext.Length];
        if (ext.Length == name.Length) ext = "";
        for (int i = 2; ; i++)
        {
            string tail = $" ({i}){ext}", s = stem;
            // leave room for the number, so a long name doesn't become too long
            while (s.Length > 1 && (s.Length + tail.Length > 255 || System.Text.Encoding.UTF8.GetByteCount(s + tail) > 255 && System.Text.Encoding.UTF8.GetByteCount(name) <= 255))
                s = s[..^(char.IsLowSurrogate(s[^1]) && s.Length > 2 ? 2 : 1)];
            if (!taken(s + tail)) return s + tail;
        }
    }
}
