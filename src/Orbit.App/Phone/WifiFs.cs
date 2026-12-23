using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Orbit.Core;

namespace Orbit.App.Phone;

/// <summary>A paired phone's files over the home Wi-Fi: the Orbit app on the phone answers these.</summary>
public sealed class WifiFs : Fs
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(4), UseProxy = false, PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20) }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _stop = new();

    private static PairedPhone Phone(string path) => Phones.Get(PathX.Key(path)) ?? throw new FileProblem(Why.DeviceGone, "That phone isn't paired with this PC any more.");
    private static string Address(PairedPhone p, string what, string path, string more = "") => $"http://{p.Ip}:{p.Port}/fs/{what}?path={Uri.EscapeDataString(PathX.Rest(path))}{more}";
    /// <summary>An address a video player can use by itself.</summary>
    public string Url(string path) { var p = Phone(path); return Address(p, "read", path, "&t=" + p.Key); }

    private HttpResponseMessage Send(HttpMethod m, string what, string path, string more = "", HttpContent? body = null, int seconds = 25, HttpCompletionOption how = HttpCompletionOption.ResponseContentRead, CancellationToken ct = default)
    {
        var p = Phone(path); using var r = new HttpRequestMessage(m, Address(p, what, path, more)) { Content = body }; r.Headers.Authorization = new("Bearer", p.Key); using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.GetOrAdd(p.Id, _ => new()).Token); if (seconds > 0) limit.CancelAfter(TimeSpan.FromSeconds(seconds)); HttpResponseMessage a;
        try { a = Http.Send(r, how, limit.Token); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or TaskCanceledException) { if (e.InnerException is FileProblem or OperationCanceledException && ct.IsCancellationRequested) throw e.InnerException!; throw new FileProblem(Why.DeviceGone, $"{p.Name} isn't answering over Wi-Fi. Open Orbit on the phone and check it's on the same Wi-Fi.", e); }
        if (a.IsSuccessStatusCode) return a;
        using (a) { string text = "The phone said no."; var why = Why.Other; try { using var d = JsonDocument.Parse(Read(a)); text = d.RootElement.GetProperty("error").GetString() ?? text; if (d.RootElement.TryGetProperty("why", out var w)) Enum.TryParse(w.GetString(), out why); } catch { } throw new FileProblem((int)a.StatusCode == 401 ? Why.DeviceGone : why, text); }
    }
    private static string Read(HttpResponseMessage a) { using var s = new StreamReader(a.Content.ReadAsStream()); return s.ReadToEnd(); }
    private static Entry From(JsonElement e, string folder) { string n = e.GetProperty("n").GetString()!; bool d = e.GetProperty("d").GetBoolean(); return new(PathX.Join(folder, n), n, d, d ? -1 : e.GetProperty("s").GetInt64(), DateTimeOffset.FromUnixTimeMilliseconds(e.GetProperty("m").GetInt64()).LocalDateTime, n.StartsWith('.')); }

    public override IEnumerable<Entry> List(string folder) { using var a = Send(HttpMethod.Get, "list", folder, seconds: 90); using var d = JsonDocument.Parse(Read(a)); return d.RootElement.EnumerateArray().Select(e => From(e, folder)).ToList(); }
    public override Entry? Stat(string path) { if (PathX.Rest(path).Length == 0) return new(path, Phones.NameOf(PathX.Key(path)), true, -1, default); using var a = Send(HttpMethod.Get, "stat", path); using var d = JsonDocument.Parse(Read(a)); return d.RootElement.ValueKind == JsonValueKind.Null ? null : From(d.RootElement, PathX.Parent(path)!) with { Path = path.TrimEnd('/') }; }
    public override Stream OpenRead(string path) => new Steady(this, path);

    /// <summary>A download that picks up where it was when the Wi-Fi drops for a moment.</summary>
    private sealed class Steady : Stream
    {
        private readonly WifiFs _fs; private readonly string _path; private HttpResponseMessage? _a; private Stream? _s; private long _at; private readonly long _size;
        public Steady(WifiFs fs, string path) { _fs = fs; _path = path; Open(); _size = _a!.Content.Headers.ContentLength ?? -1; }
        private void Open() { Close_(); _a = _fs.Send(HttpMethod.Get, "read", _path, "&from=" + _at, seconds: 0, how: HttpCompletionOption.ResponseHeadersRead); _s = _a.Content.ReadAsStream(); }
        private void Close_() { _s?.Dispose(); _a?.Dispose(); _s = null; _a = null; }
        public override int Read(byte[] b, int o, int c)
        {
            for (int tries = 0; ; tries++)
            {
                try { if (_s is null) Open(); int n = _s!.Read(b, o, c); if (n == 0 && _size >= 0 && _at < _size) throw new IOException("cut short"); _at += n; return n; }
                catch (Exception e) when (e is IOException or HttpRequestException && tries < 5 && (e is not FileProblem f || f.Why == Why.DeviceGone)) { Close_(); Thread.Sleep(600 * (tries + 1)); }
                catch (IOException e) when (e is not FileProblem) { throw new FileProblem(Why.DeviceGone, "The Wi-Fi connection to the phone was lost.", e); }
            }
        }
        protected override void Dispose(bool d) { Close_(); base.Dispose(d); }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => _size; public override long Position { get => _at; set => throw new NotSupportedException(); } public override void Flush() { } public override long Seek(long o, SeekOrigin r) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    public override void Write(string path, Stream source, long size, DateTime modified, CancellationToken ct) { using var c = new StreamContent(source, 1 << 18); c.Headers.ContentLength = size; c.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream"); long m = modified.Year > 1980 ? new DateTimeOffset(modified).ToUnixTimeMilliseconds() : 0; using var a = Send(HttpMethod.Put, "write", path, $"&size={size}&modified={m}", c, 0, ct: ct); }
    private void Do(string what, string path, string more = "") { using var a = Send(HttpMethod.Post, what, path, more, seconds: 60); }
    public override void CreateFolder(string path) => Do("mkdir", path);
    public override void DeleteFile(string path) => Do("delete", path);
    public override void DeleteEmptyFolder(string path) => Do("rmdir", path);
    public override void Rename(string path, string newName) { if (NameRules.Problem(newName, path) is { } bad) throw new FileProblem(Why.Name, bad); Do("move", path, "&to=" + Uri.EscapeDataString(PathX.Rest(PathX.Join(PathX.Parent(path)!, newName)))); }
    public override bool SamePlace(string a, string b) => PathX.IsWifi(a) && PathX.IsWifi(b) && PathX.Root(a) == PathX.Root(b);
    public override void MoveWithin(string from, string to) => Do("move", from, "&to=" + Uri.EscapeDataString(PathX.Rest(to)));
    public override long? FreeSpace(string path) { try { using var a = Send(HttpMethod.Get, "space", path, seconds: 6); using var d = JsonDocument.Parse(Read(a)); return d.RootElement.GetProperty("free").GetInt64(); } catch { return null; } }
    public override bool IsAvailable(string path) { try { using var a = Send(HttpMethod.Get, "space", PathX.Root(path), seconds: 5); return true; } catch { return false; } }
    public override void SetModified(string path, DateTime when) { try { if (when.Year > 1980) Do("touch", path, "&modified=" + new DateTimeOffset(when).ToUnixTimeMilliseconds()); } catch { } }
    public override void Abort(string path) { if (_stop.TryRemove(PathX.Key(path), out var c)) c.Cancel(); }

    /// <summary>The phone works out the fingerprint itself, so the file isn't sent twice. It sends a line now and then to show it's still at it.</summary>
    public override byte[] Hash(string path, Tick tick, CancellationToken ct)
    {
        using var a = Send(HttpMethod.Get, "hash", path, seconds: 0, how: HttpCompletionOption.ResponseHeadersRead, ct: ct); using var s = new StreamReader(a.Content.ReadAsStream());
        try { while (s.ReadLine() is { } l) { ct.ThrowIfCancellationRequested(); tick(1); if (l.Length == 64) return Convert.FromHexString(l); } } catch (IOException e) when (e is not FileProblem) { throw new FileProblem(Why.DeviceGone, "The Wi-Fi connection to the phone was lost.", e); }
        throw new FileProblem(Why.Damaged, "The phone couldn't read the file to check it.");
    }
    public byte[]? Thumbnail(string path, int size) { try { using var a = Send(HttpMethod.Get, "thumb", path, "&size=" + size, seconds: 12); using var m = new MemoryStream(); a.Content.ReadAsStream().CopyTo(m); return m.Length > 0 ? m.ToArray() : null; } catch { return null; } }
}
