using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using Orbit.Core;

namespace Orbit.App.Platform;

/// <summary>
/// Phones (and cameras) on a cable. The phone knows its files by id, not by path, so what each folder holds is remembered
/// after it's read once: finding one photo among thousands is then instant instead of a new search of the whole folder.
/// </summary>
public sealed class UsbFs : Fs
{
    private sealed record Obj(string Id, string Name, bool IsDir, long Size, DateTime Modified, bool Hidden);

    private sealed class Phone
    {
        public required string PnpId, Key, Name;
        public IPortableDevice? Dev; public IPortableDeviceContent? Content; public IPortableDeviceProperties? Props; public IPortableDeviceResources? Res;
        public readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Obj>> Folders = new(StringComparer.OrdinalIgnoreCase);
        public readonly object OpenLock = new();
        public volatile bool Gone; public bool CanMove = true; public bool Open_;
    }

    private readonly ConcurrentDictionary<string, Phone> _phones = new();
    private readonly object _scan = new();
    private IPortableDeviceManager? _manager;
    private bool _noWpd;

    /// <summary>The phones plugged in now. Quick enough to call every couple of seconds.</summary>
    public List<(string key, string name)> Scan()
    {
        if (_noWpd) return new();
        lock (_scan)
        {
            try
            {
                _manager ??= Wpd.New<IPortableDeviceManager>("0AF10CEC-2ECD-4B92-9581-34F6AE0637F3");
                _manager.RefreshDeviceList();
                uint n = 0; _manager.GetDevices(null, ref n);
                var ids = new string[n];
                if (n > 0) _manager.GetDevices(ids, ref n);
                var now = new HashSet<string>();
                foreach (var id in ids.Take((int)n))
                {
                    if (id is null || id.Contains("wpdbusenumroot", StringComparison.OrdinalIgnoreCase) || id.Contains("swd#wpdbusenum", StringComparison.OrdinalIgnoreCase)) continue; // USB sticks already have a drive letter
                    string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToLowerInvariant())))[..8].ToLowerInvariant();
                    now.Add(key);
                    if (_phones.TryGetValue(key, out var p) && !p.Gone) continue;
                    _phones[key] = new Phone { PnpId = id, Key = key, Name = NameOf(id) };
                }
                foreach (var (k, p) in _phones) if (!now.Contains(k)) { p.Gone = true; _phones.TryRemove(k, out _); }
            }
            catch (Exception e) when (e is COMException or InvalidCastException or TypeLoadException)
            {
                if (_manager is null) { _noWpd = true; Log.Info("Windows has no phone support here (Media Feature Pack), so phones only work over Wi-Fi."); }
            }
            return _phones.Values.Select(p => (p.Key, p.Name)).OrderBy(p => p.Name).ToList();
        }
    }

    /// <summary>The phones found by the last <see cref="Scan"/>, without asking Windows again.</summary>
    public List<(string key, string name)> Known() => _phones.Values.Select(p => (p.Key, p.Name)).OrderBy(p => p.Name).ToList();

    private string NameOf(string id)
    {
        foreach (bool friendly in new[] { true, false })
            try
            {
                uint n = 0;
                if (friendly) _manager!.GetDeviceFriendlyName(id, null, ref n); else _manager!.GetDeviceDescription(id, null, ref n);
                if (n < 2) continue;
                var sb = new StringBuilder((int)n + 1);
                if (friendly) _manager!.GetDeviceFriendlyName(id, sb, ref n); else _manager!.GetDeviceDescription(id, sb, ref n);
                if (sb.ToString().Trim() is { Length: > 0 } s) return s;
            }
            catch { }
        return "Phone";
    }
    public string NameOfPhone(string path) => _phones.TryGetValue(PathX.Key(path), out var p) ? p.Name : "Phone";

    private Phone Get(string path)
    {
        if (!_phones.TryGetValue(PathX.Key(path), out var p) || p.Gone) throw Unplugged();
        lock (p.OpenLock)
        {
            if (p.Open_) return p;
            try
            {
                // the free-threaded kind, so every background thread can use it directly
                try { p.Dev = Wpd.New<IPortableDevice>("F7C0039A-4762-488A-B4B3-760EF9A1BA9B"); } catch { p.Dev = Wpd.New<IPortableDevice>("728A21C5-3D9E-48D7-9810-864848F0F404"); }
                var c = Wpd.Values();
                c.SetStringValue(ref Wpd.ClientName, "Orbit"); c.SetUnsignedIntegerValue(ref Wpd.ClientMajor, 1); c.SetUnsignedIntegerValue(ref Wpd.ClientMinor, 0); c.SetUnsignedIntegerValue(ref Wpd.ClientRevision, 0);
                c.SetUnsignedIntegerValue(ref Wpd.ClientSecurity, 0x20000);
                p.Dev.Open(p.PnpId, c);
                p.Dev.Content(out p.Content); p.Content.Properties(out p.Props); p.Content.Transfer(out p.Res);
                p.Open_ = true;
            }
            catch (COMException e) { throw new FileProblem(Why.DeviceGone, $"{p.Name} is plugged in but didn't let Orbit in. Unlock it and choose \"File transfer\" on it.", e); }
            return p;
        }
    }
    private static FileProblem Unplugged() => new(Why.DeviceGone, "The phone isn't connected. Plug it in, unlock it and choose \"File transfer\" on it.");

    /// <summary>Runs a request to the phone and turns its answer codes into something that can be explained.</summary>
    private static T Ask<T>(Phone p, Func<T> f)
    {
        try { return f(); }
        catch (COMException e)
        {
            int code = e.HResult & 0xFFFF;
            if ((uint)e.HResult is 0x8007001F or 0x80070490 or 0x80070015 or 0x800710DD or 0x8007048F or 0x80070079 or 0x800706BA && !Alive(p)) { Close(p); throw Unplugged(); }
            if (((uint)e.HResult & 0xFFFF0000u) == 0x80070000u && code is 5 or 13 or 112 or 2 or 3) throw;
            throw new FileProblem(code == 31 ? Why.Damaged : Why.Other, code == 31 ? "The phone couldn't read this file. It may be damaged: try opening it on the phone." : $"The phone refused (code 0x{e.HResult:X8}).", e);
        }
        catch (InvalidComObjectException) { throw Unplugged(); }
    }
    private static bool Alive(Phone p)
    {
        try { p.Props!.GetValues("DEVICE", Wpd.Keys(Wpd.Friendly), out _); return true; } catch { return false; }
    }
    private static void Close(Phone p)
    {
        lock (p.OpenLock) { if (!p.Open_) return; p.Open_ = false; p.Folders.Clear(); try { p.Dev!.Close(); } catch { } }
    }

    // ---- finding things ----
    private static readonly PropertyKey[] Wanted = { Wpd.ContentType, Wpd.Name, Wpd.FileName, Wpd.Size, Wpd.Modified, Wpd.Created, Wpd.Hidden };
    private static readonly ThreadLocal<IPortableDeviceKeyCollection> WantedKeys = new(() => Wpd.Keys(Wanted));

    private static Obj? Read(Phone p, string id)
    {
        IPortableDeviceValues v;
        try { p.Props!.GetValues(id, WantedKeys.Value, out v); }
        catch (COMException e) when ((uint)e.HResult is 0x80070490 or 0x80070002) { return null; } // it was deleted meanwhile
        try
        {
            v.GetGuidValue(ref Wpd.ContentType, out var type);
            string? name = null;
            bool storage = type == Wpd.Functional;
            if (!storage) v.GetStringValue(ref Wpd.FileName, out name);
            if (string.IsNullOrEmpty(name)) v.GetStringValue(ref Wpd.Name, out name);
            if (string.IsNullOrEmpty(name)) return null;
            bool dir = storage || type == Wpd.Folder;
            v.GetUnsignedLargeIntegerValue(ref Wpd.Size, out ulong size);
            var when = Date(v, ref Wpd.Modified) ?? Date(v, ref Wpd.Created) ?? DateTime.MinValue;
            v.GetBoolValue(ref Wpd.Hidden, out int hidden);
            return new Obj(id, name.Replace('/', '_'), dir, dir ? -1 : (long)size, when, hidden != 0 || name.StartsWith('.'));
        }
        finally { Marshal.ReleaseComObject(v); }
    }
    private static DateTime? Date(IPortableDeviceValues v, ref PropertyKey k)
    {
        if (v.GetValue(ref k, out var x) != 0) return null;
        try { return x.Type == 7 && x.Date > 1 ? DateTime.FromOADate(x.Date) : null; } catch { return null; } finally { PropVariant.PropVariantClear(ref x); }
    }

    private IEnumerable<Obj> Children(Phone p, string folder, string id)
    {
        var fresh = new ConcurrentDictionary<string, Obj>(StringComparer.OrdinalIgnoreCase);
        IEnumPortableDeviceObjectIDs en = Ask(p, () => { p.Content!.EnumObjects(0, id, null, out var x); return x; });
        try
        {
            var ids = new string[64];
            while (true)
            {
                uint got = 0;
                Ask(p, () => { en.Next(64, ids, ref got); return 0; });
                if (got == 0) break;
                for (int i = 0; i < got; i++)
                {
                    string one = ids[i];
                    if (Ask(p, () => Read(p, one)) is not { } o) continue;
                    // a phone can hold names that differ only in capitals: both are kept
                    string key = o.Name; int k = 2;
                    while (!fresh.TryAdd(key, o)) key = o.Name + "\0" + k++;
                    yield return o;
                }
            }
        }
        finally { Marshal.ReleaseComObject(en); }
        p.Folders[folder] = fresh;
    }

    private Obj? Find(Phone p, string path)
    {
        string rest = PathX.Rest(path);
        var at = new Obj("DEVICE", p.Name, true, -1, DateTime.MinValue, false);
        if (rest.Length == 0) return at;
        string folder = "";
        foreach (var part in rest.Split('/'))
        {
            if (!p.Folders.TryGetValue(folder, out var kids)) { foreach (var _ in Children(p, folder, at.Id)) { } kids = p.Folders[folder]; }
            if (!kids.TryGetValue(part, out var next)) return null;
            if (next.Name != part && kids.Values.FirstOrDefault(o => o.Name == part) is { } exact) next = exact;
            at = next; folder = folder.Length == 0 ? part : folder + "/" + part;
        }
        return at;
    }
    private Obj Need(Phone p, string path) => Find(p, path) ?? throw new FileProblem(Why.Missing, "It isn't on the phone any more. It may have been moved or deleted.");

    private void Forget(Phone p, string path)
    {
        string rest = PathX.Rest(path); int i = rest.LastIndexOf('/');
        if (p.Folders.TryGetValue(i < 0 ? "" : rest[..i], out var kids) && kids.FirstOrDefault(k => k.Value.Name == rest[(i + 1)..]) is { Key: { } key }) kids.TryRemove(key, out _);
        foreach (var f in p.Folders.Keys) if (f.Equals(rest, StringComparison.OrdinalIgnoreCase) || f.StartsWith(rest + "/", StringComparison.OrdinalIgnoreCase)) p.Folders.TryRemove(f, out _);
    }
    private static void Remember(Phone p, string folder, Obj o) { if (p.Folders.TryGetValue(PathX.Rest(folder), out var kids)) kids[o.Name] = o; }

    // ---- Fs ----
    public override IEnumerable<Entry> List(string folder)
    {
        var p = Get(folder);
        var f = Need(p, folder);
        bool any = false;
        foreach (var o in Children(p, PathX.Rest(folder), f.Id)) { any = true; yield return Entry(PathX.Join(folder, o.Name), o); }
        if (!any && PathX.Rest(folder).Length == 0) throw new FileProblem(Why.DeviceGone, $"{p.Name} isn't sharing its files yet. Unlock it, pull down its notifications, tap the USB one and choose \"File transfer\".");
    }
    private static Entry Entry(string path, Obj o) => new(path, o.Name, o.IsDir, o.Size, o.Modified, o.Hidden);

    public override Entry? Stat(string path) { var p = Get(path); return Find(p, path) is { } o ? Entry(path.TrimEnd('/'), o) : null; }

    public override Stream OpenRead(string path)
    {
        var p = Get(path); var o = Need(p, path);
        return Ask(p, () => { uint size = 0; p.Res!.GetStream(o.Id, ref Wpd.Data, 0, ref size, out var s); return new PhoneStream(s, o.Size, x => Ask(p, x)); });
    }

    /// <summary>The small picture the phone keeps for a photo or video, or null.</summary>
    public byte[]? Thumbnail(string path)
    {
        try
        {
            var p = Get(path); if (Find(p, path) is not { IsDir: false } o) return null;
            uint size = 0; p.Res!.GetStream(o.Id, ref Wpd.Thumbnail, 0, ref size, out var s);
            using var st = new PhoneStream(s, 0, x => x()); using var m = new MemoryStream(); st.CopyTo(m, 65536);
            return m.Length > 100 ? m.ToArray() : null;
        }
        catch { return null; }
    }

    public override void Write(string path, Stream source, long size, DateTime modified, CancellationToken ct)
    {
        var p = Get(path); string folder = PathX.Parent(path)!, name = PathX.Name(path); var f = Need(p, folder);
        var v = Wpd.Values();
        v.SetStringValue(ref Wpd.ParentId, f.Id); v.SetUnsignedLargeIntegerValue(ref Wpd.Size, (ulong)size);
        v.SetStringValue(ref Wpd.FileName, name); v.SetStringValue(ref Wpd.Name, name); v.SetGuidValue(ref Wpd.ContentType, ref Wpd.Generic);
        if (modified.Year > 1980) { var d = PropVariant.Of(modified); try { v.SetValue(ref Wpd.Modified, ref d); v.SetValue(ref Wpd.Created, ref d); } catch { } }
        uint best = 0; string? cookie = null;
        var s = Ask(p, () => { p.Content!.CreateObjectWithPropertiesAndData(v, out var x, ref best, ref cookie); return x; });
        try
        {
            var buf = new byte[Math.Clamp(best, 256 * 1024, 1 << 20)];
            IntPtr done = Marshal.AllocCoTaskMem(8);
            try
            {
                int n;
                while ((n = source.ReadAtLeast(buf, buf.Length, false)) > 0) { ct.ThrowIfCancellationRequested(); int k = n; Ask(p, () => { s.Write(buf, k, done); return 0; }); }
                Ask(p, () => { s.Commit(0); return 0; });
            }
            catch { try { ((IPortableDeviceDataStream)s).Cancel(); } catch { } throw; }
            finally { Marshal.FreeCoTaskMem(done); }
            Obj? made = null;
            try { ((IPortableDeviceDataStream)s).GetObjectID(out var id); made = Read(p, id); } catch { }
            if (made is not null) Remember(p, folder, made); else p.Folders.TryRemove(PathX.Rest(folder), out _);
        }
        finally { Marshal.ReleaseComObject(s); }
    }

    public override void CreateFolder(string path)
    {
        var p = Get(path); string folder = PathX.Parent(path)!, name = PathX.Name(path); var f = Need(p, folder);
        var v = Wpd.Values();
        v.SetStringValue(ref Wpd.ParentId, f.Id); v.SetStringValue(ref Wpd.Name, name); v.SetStringValue(ref Wpd.FileName, name); v.SetGuidValue(ref Wpd.ContentType, ref Wpd.Folder);
        string? id = null;
        Ask(p, () => { p.Content!.CreateObjectWithPropertiesOnly(v, ref id); return 0; });
        if (id is not null && Read(p, id) is { } o) { Remember(p, folder, o); p.Folders[PathX.Rest(path)] = new(StringComparer.OrdinalIgnoreCase); } else p.Folders.TryRemove(PathX.Rest(folder), out _);
    }

    public override void DeleteFile(string path) => Delete(path);
    public override void DeleteEmptyFolder(string path)
    {
        var p = Get(path); var o = Need(p, path);
        if (PathX.Rest(path).Split('/').Length < 2 || Children(p, PathX.Rest(path), o.Id).Any()) return;
        Delete(path);
    }
    private void Delete(string path)
    {
        var p = Get(path); var o = Need(p, path);
        Ask(p, () => { IPortableDevicePropVariantCollection? r = null; p.Content!.Delete(0, Wpd.Ids(o.Id), ref r); return 0; });
        Forget(p, path);
    }
    public override void Rename(string path, string newName)
    {
        if (NameRules.Problem(newName, path) is { } bad) throw new FileProblem(Why.Name, bad);
        var p = Get(path); var o = Need(p, path); string folder = PathX.Parent(path)!;
        if (Find(p, PathX.Join(folder, newName)) is { } there && there.Id != o.Id) throw new FileProblem(Why.Name, "There's already something with that name there.");
        var v = Wpd.Values(); v.SetStringValue(ref Wpd.FileName, newName);
        Ask(p, () =>
        {
            p.Props!.SetValues(o.Id, v, out var r);
            if (r is not null && r.GetErrorValue(ref Wpd.FileName, out int err) == 0 && err != 0) throw new FileProblem(Why.Denied, "The phone won't rename this file.");
            return 0;
        });
        Forget(p, path);
        if (Read(p, o.Id) is { } now) Remember(p, folder, now); else p.Folders.TryRemove(PathX.Rest(folder), out _);
    }

    public override bool SamePlace(string a, string b)
    {
        try
        {
            if (!PathX.IsUsb(a) || !PathX.IsUsb(b) || PathX.Root(a) != PathX.Root(b) || PathX.Rest(a).Split('/')[0] != PathX.Rest(b).Split('/')[0]) return false;
            var p = Get(a);
            return PathX.Name(a) == PathX.Name(b) && p.CanMove && Find(p, a) is { IsDir: false };
        }
        catch { return false; }
    }
    public override void MoveWithin(string from, string to)
    {
        var p = Get(from); var o = Need(p, from); var f = Need(p, PathX.Parent(to)!);
        try { IPortableDevicePropVariantCollection? r = null; p.Content!.Move(Wpd.Ids(o.Id), f.Id, ref r); }
        catch (COMException e) { p.CanMove = false; throw new FileProblem(Why.Changed, "This phone can't move files by itself, so it's copied instead.", e); }
        Forget(p, from); p.Folders.TryRemove(PathX.Rest(PathX.Parent(to)!), out _);
    }

    public override long? FreeSpace(string path)
    {
        try
        {
            var p = Get(path); string storage = PathX.Rest(path).Split('/')[0];
            if (Find(p, PathX.Root(path) + "/" + storage) is not { } o) return null;
            p.Props!.GetValues(o.Id, Wpd.Keys(Wpd.Free), out var v);
            return v.GetUnsignedLargeIntegerValue(ref Wpd.Free, out ulong free) == 0 ? (long)free : null;
        }
        catch { return null; }
    }
    public override bool IsAvailable(string path)
    {
        Scan();
        try
        {
            var p = Get(path);
            if (!Alive(p)) { Close(p); return false; }
            // plugged in but locked: it answers, and shows no storage
            string storage = PathX.Rest(path).Split('/')[0];
            return storage.Length == 0 || Find(p, PathX.Root(path) + "/" + storage) is not null || Reread(p, storage, path);
        }
        catch { return false; }
    }
    private bool Reread(Phone p, string storage, string path) { p.Folders.TryRemove("", out _); return Find(p, PathX.Root(path) + "/" + storage) is not null; }

    // a name can be given while uploading, and phones don't always allow renaming, so files are written under their own name
    public override bool TemporaryNames => false;
    public override void Abort(string path)
    {
        if (!_phones.TryGetValue(PathX.Key(path), out var p)) return;
        var t = Task.Run(() => { try { p.Res?.Cancel(); p.Content?.Cancel(); p.Dev?.Cancel(); } catch { } });
        if (!t.Wait(4000)) Log.Warn($"{p.Name} isn't answering. If this goes on, unplug it and plug it in again.");
        Close(p);
    }

    private sealed class PhoneStream(IStream s, long length, Func<Func<int>, int> ask) : Stream
    {
        private readonly IntPtr _got = Marshal.AllocCoTaskMem(8);
        private bool _closed;
        private byte[] _own = Array.Empty<byte>(); private int _at, _have; private bool _end;
        private long _total;
        public override int Read(byte[] b, int o, int c)
        {
            if (_at == _have)
            {
                if (_end) return 0;
                if (_own.Length == 0) _own = new byte[256 * 1024];
                _have = ask(() => { s.Read(_own, _own.Length, _got); return Marshal.ReadInt32(_got); });
                _at = 0; _total += _have;
                if (_have <= 0 || length > 0 && _total >= length) _end = true;
                if (_have <= 0) { _have = 0; return 0; }
            }
            int n = Math.Min(c, _have - _at);
            Buffer.BlockCopy(_own, _at, b, o, n); _at += n;
            return n;
        }
        protected override void Dispose(bool d) { if (_closed) return; _closed = true; try { Marshal.ReleaseComObject(s); } catch { } Marshal.FreeCoTaskMem(_got); base.Dispose(d); }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => length; public override long Position { get => _total; set => throw new NotSupportedException(); }
        public override void Flush() { } public override long Seek(long o, SeekOrigin r) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }
}
