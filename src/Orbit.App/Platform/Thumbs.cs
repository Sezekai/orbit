using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Orbit.Core;

namespace Orbit.App.Platform;

/// <summary>Small pictures for files: Windows' own thumbnails and icons, or the ones a phone keeps. Made on background threads.</summary>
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
    private static readonly HashSet<string> OwnIcon = new("exe lnk url msi".Split(' '));
    public static bool IsPicture(string ext) => Pictures.Contains(ext);
    public static bool IsVideo(string ext) => Videos.Contains(ext);
    public static bool Wants(Entry e, int px = 256) => e.IsDir ? Themes.Current.WindowsFolders && PathX.IsLocal(e.Path) && PathX.Parent(e.Path) != PathX.ThisPc : (Pictures.Contains(e.Ext) || Videos.Contains(e.Ext) || (OwnIcon.Contains(e.Ext) || Papers.Has(e.Ext, Bucket(px))) && PathX.IsLocal(e.Path));

    // ---- what's been loaded ----
    /// <summary>One file's picture. Small ones (lists) are kept apart from big ones, so changing the view never waits.</summary>
    private sealed class Pic { public ImageSource? Image; public int Size; public bool None; public long Used, Bytes; }
    private static readonly ConcurrentDictionary<string, Pic> Cache = new();
    private static long _clock, _bytes;
    public static event Action<string>? Ready;
    /// <summary>How much memory pictures may use. Windows keeps its own copies on disk, so ones that are dropped come back quickly.</summary>
    public static long Budget { get; set; } = 480L << 20;

    private static readonly int[] Buckets = { 32, 64, 96, 128, 192, 256, 384, 512, 768, 1024 };
    private static int Bucket(int s) { foreach (int b in Buckets) if (s <= b) return b; return 1024; }
    private static string Key(Entry e, bool small) => $"{(small ? 's' : 'b')}|{e.Path}|{e.Modified.Ticks}|{e.Size}";

    /// <summary>The picture, if there's one good enough; <paramref name="exact"/> is false while a sharper one is still to come.</summary>
    public static ImageSource? Peek(Entry e, int size, out bool exact)
    {
        size = Bucket(size); bool small = size <= 64; exact = false;
        if (Cache.TryGetValue(Key(e, small), out var p)) { p.Used = Interlocked.Increment(ref _clock); if (p.None) { exact = true; return null; } if (p.Size >= size) { exact = true; return p.Image; } }
        if (Cache.TryGetValue(Key(e, !small), out var q) && !q.None && (p is null || q.Size > p.Size)) { q.Used = Interlocked.Increment(ref _clock); return q.Image; }
        return p?.Image;
    }
    /// <summary>The picture if it's ready; otherwise it's asked for and <see cref="Ready"/> says when it comes.</summary>
    public static ImageSource? Get(Entry e, int size)
    {
        var i = Peek(e, size, out bool ok);
        if (!ok) { lock (Gate) { if (!Odd.Any(o => o.e.Path == e.Path && o.size == size)) Odd.AddLast((e, size)); } Wake(); }
        return i;
    }

    // ---- the order they're made in: what's on screen from top to bottom, then the rest of the folder ----
    private sealed class Want { public (Entry e, int size)[] Seen = Array.Empty<(Entry, int)>(); public int At; public IReadOnlyList<Entry> Rest = Array.Empty<Entry>(); public int RestSize, RestAt; public long Turn; }
    private static readonly object Gate = new();
    private static readonly Dictionary<object, Want> Wants_ = new();
    private static readonly LinkedList<(Entry e, int size)> Odd = new();
    private static readonly HashSet<string> Busy = new();
    private static bool _started; private static long _turn;
    private const int Workers = 4;

    /// <summary>What a list is showing now and still misses. Replaces what it asked for before, so scrolling past files doesn't load them first.</summary>
    public static void See(object owner, (Entry, int)[] missing)
    {
        lock (Gate) { if (!Wants_.TryGetValue(owner, out var w)) { if (missing.Length == 0) return; Wants_[owner] = w = new(); } w.Seen = missing; w.At = 0; w.Turn = ++_turn; }
        if (missing.Length > 0) Wake();
    }
    /// <summary>Everything else in the folder, loaded once what's on screen is done.</summary>
    public static void Rest(object owner, IReadOnlyList<Entry> all, int size)
    {
        size = Bucket(size); lock (Gate) { if (!Wants_.TryGetValue(owner, out var w)) Wants_[owner] = w = new(); if (ReferenceEquals(w.Rest, all) && w.RestSize == size) return; w.Rest = all; w.RestSize = size; w.RestAt = 0; }
        Wake();
    }
    public static void Leave(object owner) { lock (Gate) Wants_.Remove(owner); }
    /// <summary>How many of the folder's files have been looked at, for the tests.</summary>
    public static int RestLeft(object owner) { lock (Gate) return Wants_.TryGetValue(owner, out var w) ? w.Rest.Count - w.RestAt : 0; }

    private static readonly SemaphoreSlim More = new(0, Workers);
    private static void Wake()
    {
        lock (Gate) if (!_started) { _started = true; for (int i = 0; i < Workers; i++) { int n = i; var t = new Thread(() => Work(n)) { IsBackground = true, Name = "Orbit: thumbnails", Priority = ThreadPriority.BelowNormal }; t.SetApartmentState(ApartmentState.STA); t.Start(); } }
        try { while (More.CurrentCount < Workers) More.Release(); } catch (SemaphoreFullException) { }
    }

    private static bool Have(Entry e, int size) { size = Bucket(size); return Cache.TryGetValue(Key(e, size <= 64), out var p) && (p.None || p.Size >= size); }
    private static (Entry e, int size, bool rest)? Next(int worker)
    {
        lock (Gate)
        {
            while (Odd.First is { } o) { Odd.RemoveFirst(); if (!Have(o.Value.e, o.Value.size) && Busy.Add(o.Value.e.Path)) return (o.Value.e, o.Value.size, false); }
            foreach (var w in Wants_.Values.OrderByDescending(w => w.Turn))
                while (w.At < w.Seen.Length) { var (e, s) = w.Seen[w.At++]; if (!Have(e, s) && Busy.Add(e.Path)) return (e, s, false); }
            // two are always free for what's on screen, and a transfer goes before files nobody is looking at
            if (worker >= Workers / 2 || Engine.I.Current is { State: JobState.Running }) return null;
            foreach (var w in Wants_.Values.OrderByDescending(w => w.Turn))
                for (int n = 0; w.RestAt < w.Rest.Count; n++) { if (n > 250) return (null!, 0, true); var e = w.Rest[w.RestAt++]; if (Wants(e, w.RestSize) && !Have(e, w.RestSize) && Busy.Add(e.Path)) return (e, w.RestSize, true); }
            return null;
        }
    }

    private static readonly SemaphoreSlim OnePhone = new(1);
    private static void Work(int worker)
    {
        while (true)
        {
            if (Next(worker) is not { } j) { More.Wait(2000); continue; }
            if (j.e is null) continue; // a long run of files that are loaded already; the lock was let go in between
            int size = Bucket(j.size); ImageSource? img = null; bool busyPhone = false;
            try
            {
                // a phone on a cable can only do so much at once, so a transfer goes first
                if (PathX.IsUsb(j.e.Path) && Engine.I.Current is { State: JobState.Running }) { busyPhone = true; Thread.Sleep(40); }
                else img = PathX.IsRemote(j.e.Path) ? FromPhone(j.e, size) : j.e.IsDir ? FolderPicture(j.e.Path, size) : Papers.Has(j.e.Ext, size) ? Papers.Make(j.e.Path, j.e.Ext, size) : FromWindows(j.e.Path, size, OwnIcon.Contains(j.e.Ext));
            }
            catch { }
            if (!busyPhone && !(j.rest && _bytes > Budget * 3 / 4)) Keep(j.e, size, img);
            lock (Gate) Busy.Remove(j.e.Path);
            if (img is not null || !busyPhone) Ready?.Invoke(j.e.Path);
        }
    }
    /// <summary>What shape a file's picture has, so a row can be as tall as its tallest one. Kept when the picture itself is dropped.</summary>
    public readonly record struct Shape(float High, int Most, int From);
    private static readonly ConcurrentDictionary<string, Shape> Shapes = new();
    public static Shape? ShapeOf(Entry e) => Shapes.TryGetValue($"{e.Path}|{e.Modified.Ticks}|{e.Size}", out var s) ? s : null;
    private static void Keep(Entry e, int size, ImageSource? img)
    {
        if (Shapes.Count > 300_000) Shapes.Clear(); var sh = new Shape(0, int.MaxValue, 0); if (img is BitmapSource q) { float m = Math.Max(q.PixelWidth, q.PixelHeight); sh = new(q.PixelHeight / m, m < size * 0.97 && !e.IsDir ? (int)m : int.MaxValue, size); } // a small copy is a pixel off either way, so the biggest one seen says the shape
        Shapes.AddOrUpdate($"{e.Path}|{e.Modified.Ticks}|{e.Size}", sh, (_, had) => had.From > sh.From ? had : sh);
        long b = img is BitmapSource s ? (long)s.PixelWidth * s.PixelHeight * 4 : 200; string k = Key(e, size <= 64);
        if (Cache.TryGetValue(k, out var old)) Interlocked.Add(ref _bytes, -old.Bytes);
        Cache[k] = new Pic { Image = img, Size = size, None = img is null, Bytes = b, Used = Interlocked.Increment(ref _clock) }; Interlocked.Add(ref _bytes, b);
        if (_bytes <= Budget) return;
        lock (Cache)
        {
            if (_bytes <= Budget) return;
            foreach (var c in Cache.OrderBy(c => c.Value.Used).ToList()) { if (_bytes < Budget * 7 / 10) break; if (Cache.TryRemove(c.Key, out var gone)) Interlocked.Add(ref _bytes, -gone.Bytes); }
        }
    }

    /// <summary>
    /// A folder as File Explorer draws it: its own icon if it has one, paper in it, or empty. Some versions of Windows give the
    /// same plain folder either way; then one with something in it gives null here, and Orbit draws the paper itself.
    /// </summary>
    public static BitmapSource? FolderPicture(string path, int size)
    {
        if (Trimmed(path, size) is not { } own) return null; byte[] plain;
        lock (Plain) if (!Plain.TryGetValue(size, out plain!)) { string none = Path.Combine(Path.GetTempPath(), "Orbit", "empty"); Directory.CreateDirectory(none); Plain[size] = plain = Trimmed(none, size)?.px ?? Array.Empty<byte>(); }
        if (own.px.AsSpan().SequenceEqual(plain) && !IsEmpty(path)) return null;
        var c = BitmapSource.Create(own.w, own.h, 96, 96, PixelFormats.Pbgra32, null, own.px, own.w * 4); c.Freeze(); return c;
    }
    private static readonly Dictionary<int, byte[]> Plain = new();
    private static bool IsEmpty(string path) { try { return !new System.IO.Enumeration.FileSystemEnumerable<bool>(path, (ref System.IO.Enumeration.FileSystemEntry e) => true, new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }).Any(); } catch { return false; } }
    /// <summary>The icon without the empty space around it, so it can fill its box.</summary>
    private static (byte[] px, int w, int h)? Trimmed(string path, int size)
    {
        var b = FromWindows(path, Math.Max(size, 48), true); if (b is null) return null; if (b.Format != PixelFormats.Pbgra32) b = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
        int w = b.PixelWidth, h = b.PixelHeight; var px = new byte[w * h * 4]; b.CopyPixels(px, w * 4, 0); int l = w, t = h, r = -1, d = -1;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 40) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > d) d = y; }
        return r <= l || d <= t ? (px, w, h) : (Cut(px, w, l, t, r - l + 1, d - t + 1), r - l + 1, d - t + 1);
    }
    private static byte[] Cut(byte[] px, int w, int l, int t, int cw, int ch) { var o = new byte[cw * ch * 4]; for (int y = 0; y < ch; y++) Buffer.BlockCopy(px, ((y + t) * w + l) * 4, o, y * cw * 4, cw * 4); return o; }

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
            // some icons come with their colours not yet multiplied by how see-through they are; read the wrong way, their edges are jagged
            bool alpha = false, straight = false; for (int k = 3; k < bits.Length; k += 4) { byte al = bits[k]; if (al != 0) alpha = true; if (bits[k - 1] > al || bits[k - 2] > al || bits[k - 3] > al) straight = true; if (alpha && straight) break; }
            var img = BitmapSource.Create(b.W, b.H, 96, 96, alpha ? straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, bits, b.W * 4);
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
