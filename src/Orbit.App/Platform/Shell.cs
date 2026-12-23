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
