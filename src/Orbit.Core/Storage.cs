using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Orbit.Core;

/// <summary>Where Orbit keeps its own things. ORBIT_DATA and ORBIT_ROOT replace them for tests.</summary>
public static class AppPaths
{
    public const string AppName = "Orbit";
    private static string? _data, _root;
    public static string DefaultData => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
    public static string PointerFile => Path.Combine(DefaultData, "data-location.txt");
    public static string Data
    {
        get
        {
            if (_data is not null) return _data;
            string? env = Environment.GetEnvironmentVariable("ORBIT_DATA");
            if (!string.IsNullOrWhiteSpace(env)) return _data = env;
            try { if (File.Exists(PointerFile) && File.ReadAllText(PointerFile).Trim() is { Length: > 0 } p) return _data = p; } catch { }
            return _data = DefaultData;
        }
    }
    /// <summary>The folder above App, where the program was unpacked.</summary>
    public static string Root
    {
        get
        {
            if (_root is not null) return _root;
            string? env = Environment.GetEnvironmentVariable("ORBIT_ROOT");
            if (!string.IsNullOrWhiteSpace(env)) return _root = env;
            var d = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('\\', '/'));
            return _root = d.Name.Equals("App", StringComparison.OrdinalIgnoreCase) && d.Parent is not null ? d.Parent.FullName : d.FullName;
        }
    }
    public static string Logs => Path.Combine(Data, "logs");
    public static string History => Path.Combine(Data, "history");
    public static string File_(string name) => Path.Combine(Data, name);

    public static void WriteSafely(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, true);
    }

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public static readonly JsonSerializerOptions Line = new() { Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static T Load<T>(string file) where T : new()
    {
        string p = File_(file);
        try { if (File.Exists(p)) return JsonSerializer.Deserialize<T>(File.ReadAllText(p), Json) ?? new(); }
        catch (Exception e)
        {
            Log.Warn($"{file} couldn't be read ({e.Message}), so it starts afresh. The old one was kept as {file}.broken.");
            try { File.Copy(p, p + ".broken", true); } catch { }
        }
        return new();
    }
    public static void Save<T>(string file, T value)
    {
        try { WriteSafely(File_(file), JsonSerializer.Serialize(value, Json)); }
        catch (Exception e) { Log.Error($"{file} couldn't be saved: {e.Message}"); }
    }
}

public enum LogKind { Info, Good, Warn, Error }
public sealed record LogLine(DateTime At, LogKind Kind, string Text)
{
    public override string ToString() => $"{At:HH:mm:ss}  {(Kind is LogKind.Warn ? "WARNING  " : Kind is LogKind.Error ? "ERROR  " : "")}{Text}";
}

/// <summary>What Orbit does, in memory for the log at the bottom, and in logs\orbit-….log (the last 8 runs).</summary>
public static class Log
{
    private const int Most = 4000;
    private static readonly object Gate = new();
    private static readonly Queue<LogLine> Lines = new();
    private static StreamWriter? _file;
    public static event Action<LogLine>? Added;
    public static long Count { get; private set; }

    public static void Start()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Logs);
            _file = new StreamWriter(new FileStream(Path.Combine(AppPaths.Logs, $"orbit-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
            foreach (var f in new DirectoryInfo(AppPaths.Logs).GetFiles("orbit-*.log").OrderByDescending(f => f.Name).Skip(8)) try { f.Delete(); } catch { }
        }
        catch { _file = null; }
    }
    public static List<LogLine> Tail(int max) { lock (Gate) return Lines.TakeLast(max).ToList(); }
    public static void Clear() { lock (Gate) Lines.Clear(); }
    public static void Info(string t) => Write(LogKind.Info, t);
    public static void Good(string t) => Write(LogKind.Good, t);
    public static void Warn(string t) => Write(LogKind.Warn, t);
    public static void Error(string t) => Write(LogKind.Error, t);
    private static void Write(LogKind k, string t)
    {
        var l = new LogLine(DateTime.Now, k, t);
        lock (Gate)
        {
            Lines.Enqueue(l); Count++;
            while (Lines.Count > Most) Lines.Dequeue();
            try { _file?.WriteLine(l); } catch { }
        }
        Added?.Invoke(l);
    }
    public static string? Crash(Exception? e, string doing)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Logs);
            string p = Path.Combine(AppPaths.Logs, $"crash-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt");
            File.WriteAllText(p, $"Orbit had a problem at {DateTime.Now} while {doing}.\r\n{e}\r\n\r\nLast lines of the log:\r\n{string.Join("\r\n", Tail(80))}");
            return p;
        }
        catch { return null; }
    }
}
