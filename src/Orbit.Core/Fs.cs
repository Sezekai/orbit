using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Orbit.Core;

/// <summary>Called as bytes go past; it's where pausing, the speed limit and stopping happen (it may wait, or throw to stop).</summary>
public delegate void Tick(long bytes);

/// <summary>
/// Somewhere files live: the PC's drives, a phone on a cable, a phone on the Wi-Fi. Everything here blocks, so it's called
/// from background threads. Problems are thrown and explained by <see cref="Reasons"/>.
/// </summary>
public abstract class Fs
{
    /// <summary>The files and folders in a folder.</summary>
    public abstract IEnumerable<Entry> List(string folder);
    /// <summary>One file or folder, or null when there's nothing there.</summary>
    public abstract Entry? Stat(string path);
    public abstract Stream OpenRead(string path);
    /// <summary>Writes a new file. It never replaces one.</summary>
    public abstract void Write(string path, Stream source, long size, DateTime modified, CancellationToken ct);
    public abstract void CreateFolder(string path);
    /// <summary>Removes a file for good (the original after a checked move, or on a phone, after asking).</summary>
    public abstract void DeleteFile(string path);
    /// <summary>Removes a folder only when it's empty.</summary>
    public abstract void DeleteEmptyFolder(string path);
    public abstract void Rename(string path, string newName);
    /// <summary>Whether a move between the two is only a change of place, with nothing copied.</summary>
    public virtual bool SamePlace(string a, string b) => false;
    public virtual void MoveWithin(string from, string to) => throw new NotSupportedException();
    public abstract long? FreeSpace(string path);
    /// <summary>Whether the drive or phone is there and answering.</summary>
    public abstract bool IsAvailable(string path);
    /// <summary>Whether a file can be written under a temporary name and renamed when it's checked.</summary>
    public virtual bool TemporaryNames => true;
    public virtual void SetModified(string path, DateTime when) { }
    /// <summary>The largest file the place can hold, when it has a limit (FAT32).</summary>
    public virtual long? LargestFile(string path) => null;
    /// <summary>Breaks off a read that has stopped answering.</summary>
    public virtual void Abort(string path) { }

    /// <summary>A fingerprint of the file as it is on the disk or phone now.</summary>
    public virtual byte[] Hash(string path, Tick tick, CancellationToken ct)
    {
        using var s = OpenRead(path);
        return HashStream(s, tick, ct);
    }

    protected static byte[] HashStream(Stream s, Tick tick, CancellationToken ct)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[1 << 20];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); h.AppendData(buf, 0, n); tick(n); }
        return h.GetHashAndReset();
    }

    // ---- which one a path belongs to ----
    public static LocalFs Local { get; } = new();
    public static Fs? Usb { get; set; }
    public static Fs? Wifi { get; set; }

    public static Fs For(string path) =>
        PathX.IsUsb(path) ? Usb ?? throw new FileProblem(Why.DeviceGone, "No phone is connected by cable.")
        : PathX.IsWifi(path) ? Wifi ?? throw new FileProblem(Why.DeviceGone, "The phone isn't connected over Wi-Fi.")
        : Local;
}

public sealed partial class LocalFs : Fs
{
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false };

    public override IEnumerable<Entry> List(string folder)
    {
        foreach (var i in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", Everything))
            if (From(i) is { } e) yield return e;
    }

    private static Entry? From(FileSystemInfo i)
    {
        try
        {
            var a = i.Attributes;
            bool dir = (a & FileAttributes.Directory) != 0;
            // a link: only real links and junctions count, not the reparse points OneDrive uses for its files
            bool link = (a & FileAttributes.ReparsePoint) != 0 && i.LinkTarget is not null;
            return new Entry(i.FullName, i.Name, dir, dir ? -1 : ((FileInfo)i).Length, i.LastWriteTime,
                (a & FileAttributes.Hidden) != 0 || !OperatingSystem.IsWindows() && i.Name.StartsWith('.'), link);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public override Entry? Stat(string path)
    {
        var f = new FileInfo(path);
        if (f.Exists) return From(f);
        var d = new DirectoryInfo(path);
        return d.Exists ? From(d) : null;
    }

    public override Stream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);

    public override void Write(string path, Stream source, long size, DateTime modified, CancellationToken ct)
    {
        using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.SequentialScan))
        {
            if (size > 0) f.SetLength(size); // room is kept for it, so a full drive shows at once
            var buf = new byte[1 << 20];
            long done = 0; int n;
            while ((n = source.Read(buf, 0, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); f.Write(buf, 0, n); done += n; }
            if (done != size) f.SetLength(done);
        }
        SetModified(path, modified);
    }

    /// <summary>Drive to drive: Windows' own copy, the one File Explorer uses.</summary>
    public void Copy(string from, string to, Tick tick, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            var i = new FileInfo(from);
            using var s = new TickStream(OpenRead(from), tick);
            Write(to, s, i.Length, i.LastWriteTime, ct);
            return;
        }
        Exception? stopped = null; long last = 0;
        uint Progress(long total, long moved, long a, long b, uint c, uint reason, IntPtr h1, IntPtr h2, IntPtr d)
        {
            try { ct.ThrowIfCancellationRequested(); long n = moved - last; last = moved; if (n > 0) tick(n); return 0; }
            catch (Exception e) { stopped = e; return 1; }
        }
        CopyProgress cb = Progress;
        int cancel = 0;
        bool ok = CopyFileExW(Long(from), Long(to), cb, IntPtr.Zero, ref cancel, 1 /* never replace */);
        int err = Marshal.GetLastWin32Error();
        GC.KeepAlive(cb);
        if (stopped is not null) throw stopped;
        if (!ok) throw new IOException(new System.ComponentModel.Win32Exception(err).Message, unchecked((int)0x80070000) | err);
        if ((File.GetAttributes(to) & FileAttributes.ReadOnly) == 0) SetModified(to, File.GetLastWriteTime(from));
    }

    private delegate uint CopyProgress(long total, long moved, long streamSize, long streamMoved, uint stream, uint reason, IntPtr src, IntPtr dst, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CopyFileExW(string from, string to, CopyProgress progress, IntPtr data, ref int cancel, int flags);

    /// <summary>The form of a path Windows accepts at any length.</summary>
    public static string Long(string p)
    {
        if (!OperatingSystem.IsWindows() || p.StartsWith(@"\\?\")) return p;
        p = Path.GetFullPath(p);
        return p.StartsWith(@"\\") ? @"\\?\UNC\" + p[2..] : @"\\?\" + p;
    }

    public override void CreateFolder(string path) => Directory.CreateDirectory(path);

    public override void DeleteFile(string path)
    {
        var f = new FileInfo(path);
        if (f.Exists && f.IsReadOnly) f.IsReadOnly = false;
        File.Delete(path);
    }
    public override void DeleteEmptyFolder(string path)
    {
        if (Directory.EnumerateFileSystemEntries(path).Any()) return;
        var d = new DirectoryInfo(path);
        if ((d.Attributes & FileAttributes.ReadOnly) != 0) d.Attributes &= ~FileAttributes.ReadOnly;
        Directory.Delete(path, false);
    }
    public override void Rename(string path, string newName)
    {
        string to = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))!, newName);
        MoveWithin(path, to);
    }

    public override bool SamePlace(string a, string b) => PathX.IsLocal(a) && PathX.IsLocal(b) && Volume(a) is { } x && Volume(b) is { } y && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);

    /// <summary>For the tests: a folder that counts as another drive.</summary>
    public static string? OtherDrive { get; set; }

    private static string? Volume(string p)
    {
        if (OtherDrive is { } o && p.StartsWith(o, StringComparison.OrdinalIgnoreCase)) return o;
        if (!OperatingSystem.IsWindows()) return "/";
        var sb = new System.Text.StringBuilder(1024);
        return GetVolumePathNameW(Path.GetFullPath(p), sb, sb.Capacity) ? sb.ToString() : Path.GetPathRoot(p);
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNameW(string file, System.Text.StringBuilder volume, int size);

    /// <summary>A change of place on the same drive. It never replaces a file.</summary>
    public override void MoveWithin(string from, string to)
    {
        if (Directory.Exists(from))
        {
            // a change of capitals only: Windows needs a step in between
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && from != to)
            {
                string mid = from + "~orbit";
                Directory.Move(from, mid); Directory.Move(mid, to);
            }
            else Directory.Move(from, to);
        }
        else File.Move(from, to, false);
    }

    public override long? FreeSpace(string path)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return new DriveInfo("/").AvailableFreeSpace;
            return GetDiskFreeSpaceExW(path.EndsWith('\\') ? path : path + "\\", out long free, out _, out _) ? free : null;
        }
        catch { return null; }
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(string dir, out long free, out long total, out long allFree);

    public override long? LargestFile(string path)
    {
        try { return OperatingSystem.IsWindows() && Path.GetPathRoot(path) is { Length: 3 } r && new DriveInfo(r).DriveFormat is "FAT32" or "FAT" ? uint.MaxValue : null; }
        catch { return null; }
    }

    public override bool IsAvailable(string path)
    {
        string? r = Path.GetPathRoot(path);
        try { return string.IsNullOrEmpty(r) || Directory.Exists(r); } catch { return false; }
    }

    public override void SetModified(string path, DateTime when)
    {
        try { if (when.Year > 1980) File.SetLastWriteTime(path, when); } catch { }
    }

    /// <summary>Reads what's really on the disk, not what Windows still has in memory from writing it.</summary>
    public override unsafe byte[] Hash(string path, Tick tick, CancellationToken ct)
    {
        const int size = 1 << 20, align = 4096;
        if (!OperatingSystem.IsWindows()) return base.Hash(path, tick, ct);
        FileStream? raw = null;
        try { raw = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 0, (FileOptions)0x20000000 /* unbuffered */); }
        catch (Exception e) when (e is IOException or ArgumentException) { return base.Hash(path, tick, ct); }
        void* p = NativeMemory.AlignedAlloc(size, align);
        try
        {
            using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var span = new Span<byte>(p, size);
            long at = 0, len = raw.Length;
            while (at < len)
            {
                ct.ThrowIfCancellationRequested();
                int n = RandomAccess.Read(raw.SafeFileHandle, span, at);
                if (n <= 0) break;
                h.AppendData(span[..n]); at += n; tick(n);
            }
            return h.GetHashAndReset();
        }
        finally { NativeMemory.AlignedFree(p); raw.Dispose(); }
    }
}

/// <summary>Counts what is read through it.</summary>
public sealed class TickStream(Stream inner, Tick tick) : Stream
{
    public long Total { get; private set; }
    public override int Read(byte[] b, int o, int c) { int n = inner.Read(b, o, c); if (n > 0) { Total += n; tick(n); } return n; }
    public override int Read(Span<byte> b) { int n = inner.Read(b); if (n > 0) { Total += n; tick(n); } return n; }
    public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) { int n = await inner.ReadAsync(b, ct); if (n > 0) { Total += n; tick(n); } return n; }
    public override Task<int> ReadAsync(byte[] b, int o, int c, CancellationToken ct) => ReadAsync(b.AsMemory(o, c), ct).AsTask();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => Total; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long o, SeekOrigin r) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
    public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    protected override void Dispose(bool d) { if (d) inner.Dispose(); base.Dispose(d); }
}
