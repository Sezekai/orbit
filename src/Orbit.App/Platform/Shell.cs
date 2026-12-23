using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Orbit.Core;

namespace Orbit.App.Platform;

/// <summary>The Recycle Bin.</summary>
public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT { public IntPtr hwnd; public uint wFunc; public string pFrom; public string? pTo; public ushort fFlags; [MarshalAs(UnmanagedType.Bool)] public bool aborted; public IntPtr map; public string? title; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetDriveType(string root);

    /// <summary>Windows gives every fixed drive a Recycle Bin.</summary>
    public static bool Has(string path)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } r && GetDriveType(r.EndsWith('\\') ? r : r + "\\") == 3; } catch { return false; }
    }

    /// <summary>Null when it went, or why it didn't.</summary>
    public static string? Send(string path)
    {
        if (!Has(path)) return "that drive has no Recycle Bin, and Orbit doesn't delete for good";
        if (path.Length >= 258) return "its folder path is too long for the Recycle Bin (rename or move it somewhere shorter first)";
        // silent, can be undone, and never "delete for good because it doesn't fit"
        var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0\0", fFlags = 0x4 | 0x10 | 0x40 | 0x400 | 0x4000 };
        int r = SHFileOperation(ref op);
        if (!File.Exists(path) && !Directory.Exists(path)) return null;
        string? who = Locks.Who(path);
        return op.aborted ? "it doesn't fit in the Recycle Bin, so it was kept" : who is not null ? $"it's open in {who}" : $"Windows said no (code {r}); it may be open in another program";
    }
}

/// <summary>Which programs have a file open, from Windows' Restart Manager.</summary>
public static class Locks
{
    [StructLayout(LayoutKind.Sequential)] private struct Proc { public int Id; public System.Runtime.InteropServices.ComTypes.FILETIME Start; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Info { public Proc Process; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string App; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service; public int Type, Status, Session; [MarshalAs(UnmanagedType.Bool)] public bool CanRestart; }
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint h, int flags, System.Text.StringBuilder key);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint h);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmRegisterResources(uint h, uint files, string[] names, uint apps, IntPtr a, uint services, IntPtr s);
    [DllImport("rstrtmgr.dll")] private static extern int RmGetList(uint h, out uint needed, ref uint count, [In, Out] Info[]? list, ref uint reasons);

    public static string? Who(string path)
    {
        if (!File.Exists(path)) return null;
        if (RmStartSession(out uint h, 0, new System.Text.StringBuilder(64)) != 0) return null;
        try
        {
            if (RmRegisterResources(h, 1, new[] { path }, 0, IntPtr.Zero, 0, IntPtr.Zero) != 0) return null;
            uint n = 0, why = 0;
            if (RmGetList(h, out uint need, ref n, null, ref why) != 234 || need == 0) return null;
            var list = new Info[need]; n = need;
            if (RmGetList(h, out _, ref n, list, ref why) != 0) return null;
            var names = list.Take((int)n).Select(i => i.Process.Id == Environment.ProcessId ? "Orbit" : i.App).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
            return names.Count == 0 ? null : string.Join(" and ", names);
        }
        catch { return null; }
        finally { RmEndSession(h); }
    }
}

public static class Awake
{
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint f);
    /// <summary>Stops the PC going to sleep while a transfer runs (called from the transfer thread).</summary>
    public static void Set(bool on) => SetThreadExecutionState(on ? 0x80000001u : 0x80000000u);
}

/// <summary>Things Windows' own shell does: opening, properties, its right-click menu.</summary>
public static class Shell
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO { public int cbSize; public uint fMask; public IntPtr hwnd; public string? lpVerb, lpFile, lpParameters, lpDirectory; public int nShow; public IntPtr hInstApp, lpIDList; public string? lpClass; public IntPtr hkeyClass; public uint dwHotKey; public IntPtr hIcon, hProcess; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO i);

    public static string? Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = File.Exists(path) ? Path.GetDirectoryName(path)! : "" })?.Dispose(); return null; }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return null; } // cancelled
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1155) { OpenWith(path); return null; }
        catch (Exception e) { return Reasons.Explain(e, path).Text; }
    }
    public static void OpenWith(string path) => Process.Start(new ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {path}") { UseShellExecute = false })?.Dispose();
    public static void ShowInExplorer(string path) => Process.Start(new ProcessStartInfo("explorer.exe", Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
    public static void Properties(string path)
    {
        var i = new SHELLEXECUTEINFO { cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(), fMask = 0xC, lpVerb = "properties", lpFile = path, nShow = 5 };
        ShellExecuteEx(ref i);
    }
    public static void Terminal(string folder)
    {
        try { Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{folder.TrimEnd('\\')}\"") { UseShellExecute = true })?.Dispose(); }
        catch { try { Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = folder })?.Dispose(); } catch { } }
    }

    // ---- the folders Windows knows ----
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint f, IntPtr t, out IntPtr p);
    public static string? Known(string guid)
    {
        if (SHGetKnownFolderPath(new Guid(guid), 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }
    public static List<(string name, string path, string icon)> KnownFolders()
    {
        var l = new List<(string, string, string)>();
        void Add(string n, string g, string i) { if (Known(g) is { } p && Directory.Exists(p)) l.Add((n, p, i)); }
        Add("Desktop", "B4BFCC3A-DB2C-424C-B029-7FE99A87C641", "\uE8FC"); Add("Downloads", "374DE290-123F-4565-9164-39C4925E467B", "\uE896"); Add("Documents", "FDD39AD0-238F-46AF-ADB4-6C85480369C7", "\uE8A5");
        Add("Pictures", "33E28130-4E1E-4676-835A-98395C3BC3BB", "\uE8B9"); Add("Videos", "18989B1D-99B5-455B-841C-AB7C74E4DDFC", "\uE8B2"); Add("Music", "4BD8D571-6D19-48D3-BE97-422220080E43", "\uE8D6");
        return l;
    }

    // ---- Windows' own right-click menu ----
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void ParseDisplayName(IntPtr h, IntPtr b, [MarshalAs(UnmanagedType.LPWStr)] string n, IntPtr e, out IntPtr pidl, IntPtr a); void EnumObjects(IntPtr h, int f, out IntPtr e);
        void BindToObject(IntPtr p, IntPtr b, ref Guid r, out IntPtr o); void BindToStorage(IntPtr p, IntPtr b, ref Guid r, out IntPtr o); [PreserveSig] int CompareIDs(IntPtr l, IntPtr a, IntPtr b);
        void CreateViewObject(IntPtr h, ref Guid r, out IntPtr o); void GetAttributesOf(uint n, IntPtr[] a, ref uint f);
        void GetUIObjectOf(IntPtr h, uint n, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] a, ref Guid r, IntPtr x, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }
    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu { [PreserveSig] int QueryContextMenu(IntPtr m, uint i, uint first, uint last, uint f); void InvokeCommand(ref CMINVOKECOMMANDINFO i); void GetCommandString(IntPtr c, uint t, IntPtr r, IntPtr n, uint m); }
    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2 { [PreserveSig] int QueryContextMenu(IntPtr m, uint i, uint first, uint last, uint f); void InvokeCommand(ref CMINVOKECOMMANDINFO i); void GetCommandString(IntPtr c, uint t, IntPtr r, IntPtr n, uint m); [PreserveSig] int HandleMenuMsg(uint m, IntPtr w, IntPtr l); }
    [StructLayout(LayoutKind.Sequential)] private struct CMINVOKECOMMANDINFO { public int cbSize, fMask; public IntPtr hwnd, lpVerb, lpParameters, lpDirectory; public int nShow, dwHotKey; public IntPtr hIcon; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string n, IntPtr b, out IntPtr pidl, uint i, out uint o);
    [DllImport("shell32.dll")] private static extern int SHBindToParent(IntPtr pidl, [MarshalAs(UnmanagedType.LPStruct)] Guid r, [MarshalAs(UnmanagedType.IUnknown)] out object f, out IntPtr last);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr m, uint f, int x, int y, IntPtr h, IntPtr p);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    /// <summary>The menu File Explorer shows ("Show more options"), for files in one folder.</summary>
    public static void WindowsMenu(IReadOnlyList<string> paths, Window owner)
    {
        var full = new List<IntPtr>(); var kids = new List<IntPtr>(); IShellFolder? folder = null; IntPtr menu = IntPtr.Zero;
        var h = new WindowInteropHelper(owner).Handle; var src = HwndSource.FromHwnd(h);
        try
        {
            foreach (var p in paths)
            {
                if (SHParseDisplayName(p, IntPtr.Zero, out var id, 0, out _) != 0) continue;
                full.Add(id);
                if (SHBindToParent(id, new Guid("000214E6-0000-0000-C000-000000000046"), out var f, out var last) != 0) continue;
                folder ??= (IShellFolder)f; kids.Add(last);
            }
            if (folder is null || kids.Count == 0) return;
            var iid = new Guid("000214E4-0000-0000-C000-000000000046");
            folder.GetUIObjectOf(h, (uint)kids.Count, kids.ToArray(), ref iid, IntPtr.Zero, out var o);
            var cm = (IContextMenu)o; var cm2 = o as IContextMenu2;
            menu = CreatePopupMenu();
            cm.QueryContextMenu(menu, 0, 1, 0x7FFF, 0x100);
            IntPtr Hook(IntPtr hw, int m, IntPtr w, IntPtr l, ref bool handled) { if (cm2 is not null && m is 0x117 or 0x2B or 0x2C) { cm2!.HandleMenuMsg((uint)m, w, l); handled = m != 0x117; } return IntPtr.Zero; }
            HwndSourceHook hook = Hook; src?.AddHook(hook);
            GetCursorPos(out var at);
            int cmd = TrackPopupMenuEx(menu, 0x100, at.X, at.Y, h, IntPtr.Zero);
            src?.RemoveHook(hook);
            if (cmd > 0) { var i = new CMINVOKECOMMANDINFO { cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFO>(), hwnd = h, lpVerb = cmd - 1, nShow = 1 }; cm.InvokeCommand(ref i); }
        }
        catch (Exception e) { Log.Warn("Windows' own menu couldn't be shown: " + e.Message); }
        finally { if (menu != IntPtr.Zero) DestroyMenu(menu); foreach (var id in full) Marshal.FreeCoTaskMem(id); }
    }
}

/// <summary>Small pictures for files: Windows' own thumbnails and icons, or the ones a phone keeps. Made on background threads, the newest request first.</summary>
public static class Thumbs
{
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE s, int flags, out IntPtr bmp); }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int W, H; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void SHCreateItemFromParsingName(string p, IntPtr b, [MarshalAs(UnmanagedType.LPStruct)] Guid r, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory f);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int Type, W, H, Stride; public ushort Planes, Bpp; public IntPtr Bits; }
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int n, out BITMAP b);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER i, uint use);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public uint Size; public int W, H; public ushort Planes, Bpp; public uint Comp, Img; public int X, Y; public uint Used, Imp; public uint Extra; }

    private static readonly HashSet<string> Pictures = new("jpg jpeg jfif png gif bmp webp avif heic heif tif tiff ico svg psd jxl dng cr2 nef arw".Split(' '));
    private static readonly HashSet<string> Videos = new("mp4 m4v mkv webm mov avi wmv flv mpg mpeg 3gp ts m2ts".Split(' '));
    private static readonly HashSet<string> OwnIcon = new("exe lnk url msi pdf".Split(' '));
    public static bool IsPicture(string ext) => Pictures.Contains(ext);
    public static bool IsVideo(string ext) => Videos.Contains(ext);
    public static bool Wants(Entry e) => !e.IsDir && (Pictures.Contains(e.Ext) || Videos.Contains(e.Ext) || OwnIcon.Contains(e.Ext) && PathX.IsLocal(e.Path));

    private sealed class Slot { public ImageSource? Image; public long Used; public bool Done; }
    private static readonly ConcurrentDictionary<string, Slot> Cache = new();
    private static readonly LinkedList<(string key, Entry e, int size)> Wanted = new();
    private static readonly SemaphoreSlim More = new(0);
    private static long _clock; private static bool _started;
    public static event Action<string>? Ready;
    public static int Most { get; set; } = 1500;

    private static int Bucket(int s) => s <= 32 ? 32 : s <= 64 ? 64 : s <= 128 ? 128 : s <= 256 ? 256 : 512;

    /// <summary>The picture if it's ready; otherwise it's asked for and <see cref="Ready"/> says when it comes.</summary>
    public static ImageSource? Get(Entry e, int size)
    {
        size = Bucket(size);
        string key = $"{size}|{e.Path}|{e.Modified.Ticks}|{e.Size}";
        if (Cache.TryGetValue(key, out var s)) { s.Used = ++_clock; return s.Image; }
        Cache[key] = new Slot { Used = ++_clock };
        lock (Wanted)
        {
            Wanted.AddFirst((key, e, size));
            while (Wanted.Count > 600) { Cache.TryRemove(Wanted.Last!.Value.key, out _); Wanted.RemoveLast(); }
            if (!_started) { _started = true; for (int i = 0; i < 3; i++) { var t = new Thread(Work) { IsBackground = true, Name = "Orbit: thumbnails", Priority = ThreadPriority.BelowNormal }; t.SetApartmentState(ApartmentState.STA); t.Start(); } }
        }
        More.Release();
        // something of another size will do until then
        foreach (int other in new[] { 256, 128, 512, 64, 32 }) if (other != size && Cache.TryGetValue($"{other}|{e.Path}|{e.Modified.Ticks}|{e.Size}", out var o) && o.Image is not null) return o.Image;
        return null;
    }

    private static readonly SemaphoreSlim OnePhone = new(1);
    private static void Work()
    {
        while (true)
        {
            More.Wait();
            (string key, Entry e, int size) j;
            lock (Wanted) { if (Wanted.First is null) continue; j = Wanted.First.Value; Wanted.RemoveFirst(); }
            ImageSource? img = null;
            // a transfer goes first: a phone on a cable can only do so much at once
            if (PathX.IsUsb(j.e.Path) && Engine.I.Current is { State: JobState.Running }) { Cache.TryRemove(j.key, out _); Thread.Sleep(20); continue; }
            try { img = PathX.IsRemote(j.e.Path) ? FromPhone(j.e, j.size) : FromWindows(j.e.Path, j.size, OwnIcon.Contains(j.e.Ext)); } catch { }
            if (Cache.TryGetValue(j.key, out var s)) { s.Image = img; s.Done = true; }
            if (Cache.Count > Most) foreach (var old in Cache.Where(c => c.Value.Done).OrderBy(c => c.Value.Used).Take(Most / 4).Select(c => c.Key).ToList()) Cache.TryRemove(old, out _);
            if (img is not null) Ready?.Invoke(j.e.Path);
        }
    }

    public static BitmapSource? FromWindows(string path, int size, bool icon = false)
    {
        SHCreateItemFromParsingName(path, IntPtr.Zero, new Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), out var f);
        IntPtr bmp = IntPtr.Zero;
        try
        {
            int r = f.GetImage(new SIZE { W = size, H = size }, icon ? 0 : 0x8 /* only a real thumbnail */, out bmp);
            if (r != 0 || bmp == IntPtr.Zero) return null;
            GetObject(bmp, Marshal.SizeOf<BITMAP>(), out var b);
            var i = new BITMAPINFOHEADER { Size = 40, W = b.W, H = -b.H, Planes = 1, Bpp = 32 };
            var bits = new byte[b.W * b.H * 4];
            var dc = GetDC(IntPtr.Zero);
            try { GetDIBits(dc, bmp, 0, (uint)b.H, bits, ref i, 0); } finally { ReleaseDC(IntPtr.Zero, dc); }
            bool alpha = false; for (int k = 3; k < bits.Length; k += 4) if (bits[k] != 0) { alpha = true; break; }
            var img = BitmapSource.Create(b.W, b.H, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, bits, b.W * 4);
            img.Freeze(); return img;
        }
        finally { if (bmp != IntPtr.Zero) DeleteObject(bmp); Marshal.ReleaseComObject(f); }
    }

    private static ImageSource? FromPhone(Entry e, int size)
    {
        byte[]? data = null;
        if (PathX.IsUsb(e.Path)) { OnePhone.Wait(); try { data = (Fs.Usb as UsbFs)?.Thumbnail(e.Path); } finally { OnePhone.Release(); } }
        else data = (Fs.Wifi as Phone.WifiFs)?.Thumbnail(e.Path, size);
        return data is null ? null : Decode(data, size);
    }
    public static BitmapSource? Decode(byte[] data, int max)
    {
        var b = new BitmapImage();
        using var m = new MemoryStream(data);
        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; if (max > 0) b.DecodePixelWidth = max; b.StreamSource = m; b.EndInit(); b.Freeze();
        return b;
    }
}
