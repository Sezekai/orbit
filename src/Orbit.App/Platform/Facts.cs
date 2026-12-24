using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Orbit.Core;

namespace Orbit.App.Platform;

/// <summary>What a file has to say about itself (resolution, length, pages…), read by Windows the way File Explorer does.</summary>
public static class Facts
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PKEY { public Guid F; public int P; public PKEY(string g, int p) { F = new Guid(g); P = p; } }
    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        void BindToHandler(IntPtr b, ref Guid h, ref Guid r, out IntPtr o); void GetParent(out IntPtr p); void GetDisplayName(uint n, out IntPtr s); void GetAttributes(uint m, out uint a); void Compare(IntPtr i, uint h, out int o);
        void GetPropertyStore(int f, ref Guid r, out IntPtr o); void GetPropertyStoreWithCreateObject(int f, IntPtr u, ref Guid r, out IntPtr o); void GetPropertyStoreForKeys(IntPtr k, uint n, int f, ref Guid r, out IntPtr o); void GetPropertyDescriptionList(ref PKEY k, ref Guid r, out IntPtr o);
        void Update(IntPtr b); void GetProperty(ref PKEY k, IntPtr v); void GetCLSID(ref PKEY k, out Guid g); void GetFileTime(ref PKEY k, out long t); [PreserveSig] int GetInt32(ref PKEY k, out int v);
        [PreserveSig] int GetString(ref PKEY k, out IntPtr s); [PreserveSig] int GetUInt32(ref PKEY k, out uint v); [PreserveSig] int GetUInt64(ref PKEY k, out ulong v); [PreserveSig] int GetBool(ref PKEY k, out int v);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void SHCreateItemFromParsingName(string p, IntPtr b, [MarshalAs(UnmanagedType.LPStruct)] Guid r, [MarshalAs(UnmanagedType.Interface)] out IShellItem2 f);

    private const string Img = "6444048F-4C8B-11D1-8B70-080036B11A03", Vid = "64440491-4C8B-11D1-8B70-080036B11A03", Aud = "64440490-4C8B-11D1-8B70-080036B11A03", Mus = "56A3372E-CE9C-11D2-9F0E-006097C686F6", Sum = "F29F85E0-4FF9-1068-AB91-08002B27B3D9", Ver = "0CEF7D53-FA64-11D1-A203-0000F81FEDEE", Lnk = "B9B4B3FC-2B51-4A42-B5D8-324146AFCF25";

    private static readonly ConcurrentDictionary<string, List<(string, string)>> Known = new();
    private static string Key(Entry e) => $"{e.Path}|{e.Modified.Ticks}|{e.Size}";

    /// <summary>What's known already, or null.</summary>
    public static List<(string label, string value)>? Of(Entry e) => Known.GetValueOrDefault(Key(e));

    /// <summary>Everything that applies to this kind of file, never throwing.</summary>
    public static async Task<List<(string label, string value)>> Read(Entry e)
    {
        if (Of(e) is { } k) return k; var t = new TaskCompletionSource<List<(string, string)>>();
        var th = new Thread(() => { var l = new List<(string, string)>(); try { if (PathX.IsLocal(e.Path) && !e.IsDir) Fill(e, l); } catch { } t.SetResult(l); }) { IsBackground = true, Name = "Orbit: file details" }; th.SetApartmentState(ApartmentState.STA); th.Start();
        var got = await t.Task; if (Known.Count > 4000) Known.Clear(); Known[Key(e)] = got; return got;
    }

    private static void Fill(Entry e, List<(string, string)> l)
    {
        string kind = Kinds.Kind(e); IShellItem2? i = null; try { SHCreateItemFromParsingName(e.Path, IntPtr.Zero, new Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), out i); } catch { }
        uint U(string g, int p) { var k = new PKEY(g, p); return i is not null && i.GetUInt32(ref k, out uint v) == 0 ? v : 0; }
        ulong L(string g, int p) { var k = new PKEY(g, p); return i is not null && i.GetUInt64(ref k, out ulong v) == 0 ? v : 0; }
        string T(string g, int p) { var k = new PKEY(g, p); if (i is null || i.GetString(ref k, out var s) != 0 || s == IntPtr.Zero) return ""; try { return Marshal.PtrToStringUni(s)?.Trim() ?? ""; } finally { Marshal.FreeCoTaskMem(s); } }
        void Add(string a, string b) { if (b.Length > 0) l.Add((a, b)); }
        void Length() { ulong d = L(Aud, 3); if (d > 0) Add("Length", Human.Time(TimeSpan.FromTicks((long)d))); }
        try
        {
            switch (kind)
            {
                case "picture":
                    uint w = U(Img, 3), h = U(Img, 4);
                    if (w == 0 || h == 0) try { using var s = new FileStream(e.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]; w = (uint)f.PixelWidth; h = (uint)f.PixelHeight; } catch { }
                    if (w > 0 && h > 0) Add("Resolution", $"{w} × {h}"); break;
                case "video":
                    uint vw = U(Vid, 3), vh = U(Vid, 4), fps = U(Vid, 6); if (vw > 0 && vh > 0) Add("Resolution", $"{vw} × {vh}"); Length(); if (fps > 0) Add("Frame rate", $"{fps / 1000.0:0.##} per second"); break;
                case "audio":
                    Add("Title", T(Sum, 2)); Add("Artist", T(Mus, 2)); Add("Album", T(Mus, 4)); Length(); uint br = U(Aud, 4); if (br > 0) Add("Quality", $"{br / 1000} kbps"); break;
                case "archive":
                    if (e.Ext is "zip" or "cbz") { using var z = ZipFile.OpenRead(e.Path); int n = z.Entries.Count(x => x.Name.Length > 0); Add(e.Ext == "cbz" ? "Pages" : "Inside", e.Ext == "cbz" ? n.ToString("N0") : Human.Count(n, "file")); } break;
                case "program":
                    if (e.Ext == "lnk") Add("Opens", T(Lnk, 2)); else { Add("What it is", T(Ver, 3)); Add("Version", T(Ver, 4)); } break;
                case "document":
                    Add("Title", T(Sum, 2)); Add("Author", T(Sum, 4)); uint pg = U(Sum, 14); if (pg > 0) Add("Pages", pg.ToString("N0")); break;
            }
        }
        finally { if (i is not null) Marshal.ReleaseComObject(i); }
    }

    /// <summary>The same in one line, for the bar at the bottom. What speaks for itself goes without a label.</summary>
    public static string Line(Entry e, IEnumerable<(string label, string value)>? more, long size)
    {
        var l = new List<string>(); if (e.IsDir) { l.Add("Folder"); if (Folders.Say(e.Path) is { Length: > 0 } s) l.AddRange(s.Split('\n')); else if (size > 0) l.Add(Human.Size(size)); }
        else { l.Add(Kinds.Type(e)); foreach (var (a, b) in more ?? Array.Empty<(string, string)>()) l.Add(a is "Resolution" or "Length" or "Quality" ? b : a is "Frame rate" ? b.Replace(" per second", " fps") : a is "Pages" ? b + (b == "1" ? " page" : " pages") : a is "Inside" ? b + " inside" : $"{a}: {(b.Length > 50 ? b[..50] + "…" : b)}"); l.Add(Human.Size(Math.Max(0, e.Size))); }
        if (e.Modified.Year >= 1980) l.Add($"modified {e.Modified:d MMMM yyyy, HH:mm}"); return string.Join("   ·   ", l);
    }

    /// <summary>The lines shown when the mouse rests on something.</summary>
    public static string Say(Entry e, IEnumerable<(string label, string value)>? more, string folder = "")
    {
        if (PathX.Parent(e.Path) == PathX.ThisPc) return e.Name; var l = new List<string> { e.Name };
        if (e.IsDir) { var s = Folders.Say(e.Path); if (s.Length > 0) l.Add(s); } else { l.Add("Type: " + Kinds.Type(e)); foreach (var (a, b) in more ?? Array.Empty<(string, string)>()) l.Add($"{a}: {(b.Length > 90 ? b[..90] + "…" : b)}"); l.Add("Size: " + Human.Size(Math.Max(0, e.Size))); }
        if (e.Modified.Year >= 1980) l.Add($"Modified: {e.Modified:d MMMM yyyy, HH:mm}"); if (folder.Length > 0) l.Add("In: " + folder); return string.Join("\n", l);
    }
}
