using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Orbit.App.Platform;
using Orbit.App.UI;
using Orbit.Core;

namespace Orbit.App.Phone;

/// <summary>
/// Answers the Orbit app on the phone: browsing the PC, transfers, history, the shelf. HTTP on port 47851, and a UDP "ORBIT?"
/// on 47850 so the phone finds the PC by itself. Only home-network addresses are answered, and only paired phones get
/// anything beyond "hello".
/// </summary>
public sealed class PhoneServer
{
    public const int Discovery = 47850;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private WebApplication? _app; private UdpClient? _udp; private int _gen;
    public bool Running => _app is not null; public string? Error { get; private set; } public int Port { get; private set; }
    private static string? _id;
    private static string Id { get { if (_id is not null) return _id; string f = AppPaths.File_("pc-id.txt"); try { if (File.Exists(f)) return _id = File.ReadAllText(f).Trim(); } catch { } _id = Guid.NewGuid().ToString("N")[..12]; try { AppPaths.WriteSafely(f, _id); } catch { } return _id; } }
    private object Hello => new { app = "orbit", id = Id, name = Environment.MachineName, version = App.Version, port = Port, pairing = Phones.Pairing };

    public PhoneServer() { Engine.I.Touched += _ => Interlocked.Increment(ref _gen); Engine.I.Finished += _ => Interlocked.Increment(ref _gen); }

    public async Task Start(int port)
    {
        if (Running) return; Error = null; Port = port;
        try
        {
            var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory }); b.Logging.ClearProviders(); b.WebHost.ConfigureKestrel(o => { o.ListenAnyIP(port); o.Limits.MaxRequestBodySize = 32 << 20; o.AddServerHeader = false; });
            var a = b.Build(); Routes(a); await a.StartAsync(); _app = a; Log.Info($"Paired phones can connect (port {port}).");
        }
        catch (Exception e) { Error = e is IOException or SocketException || e.InnerException is SocketException ? $"Port {port} is in use by another program, so phones can't connect." : "Phones can't connect: " + e.Message; Log.Warn(Error); return; }
        try { var u = _udp = new UdpClient(AddressFamily.InterNetwork); u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); u.Client.Bind(new IPEndPoint(IPAddress.Any, Discovery)); _ = Task.Run(async () => { while (_udp == u) try { var r = await u.ReceiveAsync(); if (Encoding.UTF8.GetString(r.Buffer).Trim() == "ORBIT?" && Home(r.RemoteEndPoint.Address)) { var x = JsonSerializer.SerializeToUtf8Bytes(Hello, Json); await u.SendAsync(x, x.Length, r.RemoteEndPoint); } } catch (ObjectDisposedException) { return; } catch { await Task.Delay(500); } }); }
        catch (Exception e) { Log.Warn($"Phones won't find this PC by themselves ({e.Message}), but can connect by its address."); }
    }
    public async Task Stop() { var u = _udp; _udp = null; u?.Dispose(); if (_app is { } a) { _app = null; try { using var c = new CancellationTokenSource(1500); await a.StopAsync(c.Token); await a.DisposeAsync(); } catch { } } }

    /// <summary>Addresses that only exist on a home network.</summary>
    private static bool Home(IPAddress? a) { if (a is null) return false; if (IPAddress.IsLoopback(a)) return true; if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4(); if (a.AddressFamily == AddressFamily.InterNetworkV6) return a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal; var b = a.GetAddressBytes(); return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 169 && b[1] == 254; }
    public static List<string> Addresses()
    {
        var l = new List<string>(); try { foreach (var n in NetworkInterface.GetAllNetworkInterfaces()) { string d = (n.Description + n.Name).ToLowerInvariant(); if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel || d.Contains("virtual") || d.Contains("vethernet") || d.Contains("vpn") || d.Contains("wireguard") || d.Contains("hyper-v")) continue; foreach (var a in n.GetIPProperties().UnicastAddresses) if (a.Address.AddressFamily == AddressFamily.InterNetwork && Home(a.Address)) l.Add(a.Address.ToString()); } } catch { } return l.Distinct().ToList();
    }

    private static Task Send(HttpContext c, object? v, int status = 200) { c.Response.StatusCode = status; c.Response.ContentType = "application/json; charset=utf-8"; c.Response.Headers.CacheControl = "no-store"; return JsonSerializer.SerializeAsync(c.Response.Body, v, Json, c.RequestAborted); }
    private static Task Fail(HttpContext c, string error, int status = 400) => Send(c, new { error }, status);
    private static string Q(HttpContext c, string k) => c.Request.Query[k].ToString();
    private static object Dto(Entry e) => Dto(e, true);
    /// <summary>f: whether a folder has something in it, so the phone can draw it with paper or empty.</summary>
    private static object Dto(Entry e, bool full) => new { p = e.Path, n = e.Name, d = e.IsDir, s = e.Size, m = e.Modified.Year < 1980 ? 0 : new DateTimeOffset(e.Modified).ToUnixTimeMilliseconds(), h = e.Hidden, f = full };

    // what the phone sends
    private sealed record PairIn(string? Code, string? Device, string? Key, int Port);
    private sealed record ListIn(string? Path, bool Flat);
    private sealed record OpIn(string? Kind, List<string>? Sources, string? Dest);
    private sealed record PathsIn(List<string>? Paths, string? Name, string? Path);
    private sealed record AnswerIn(string? Id, Dictionary<int, Choice>? Each, Choice Rest, bool Stop);
    private sealed record RenameIn(List<string>? Paths, RenameRules? Rules, bool Go);
    private sealed record SetIn(bool? FullCheck, bool? CleanFolders, bool? LimitOn, double? LimitMb, string? Pin, string? Unpin);
    private static readonly JsonSerializerOptions In = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private static async Task<T?> Body<T>(HttpContext c) where T : class { try { return await JsonSerializer.DeserializeAsync<T>(c.Request.Body, In, c.RequestAborted); } catch { return null; } }
    private static T Ui<T>(Func<T> f) => System.Windows.Application.Current.Dispatcher.Invoke(f);

    private void Routes(WebApplication app)
    {
        app.Use(async (c, next) =>
        {
            if (!Home(c.Connection.RemoteIpAddress)) { c.Response.StatusCode = 403; return; } string path = c.Request.Path.Value ?? "";
            if (path is not ("/api/hello" or "/api/pair"))
            {
                string auth = c.Request.Headers.Authorization.ToString(), t = auth.StartsWith("Bearer ") ? auth[7..] : Q(c, "t"); int.TryParse(c.Request.Headers["X-Orbit-Port"].ToString(), out int port); var ph = Phones.Find(t, c.Connection.RemoteIpAddress!.MapToIPv4().ToString(), port);
                if (ph is null) { await Fail(c, "This phone isn't paired with this PC any more. Pair it again.", 401); return; } c.Items["phone"] = ph;
            }
            try { await next(); } catch (OperationCanceledException) { } catch (Exception e) { if (!c.Response.HasStarted) await Send(c, new { error = Reasons.Explain(e).Text }, 400); }
        });
        app.MapGet("/api/hello", (HttpContext c) => Send(c, Hello));
        app.MapPost("/api/pair", async (HttpContext c) => { var r = await Body<PairIn>(c); if (r?.Key is not { Length: >= 32 }) { await Fail(c, "Update Orbit on the phone and try again."); return; } var (p, token, error) = Phones.Pair((r.Code ?? "").Replace(" ", ""), r.Device ?? "", r.Key, c.Connection.RemoteIpAddress!.MapToIPv4().ToString(), r.Port); if (p is null) { await Fail(c, error, 403); return; } await Send(c, new { token, phoneId = p.Id, id = Id, name = Environment.MachineName, version = App.Version }); });
        app.MapPost("/api/forget-me", (HttpContext c) => { Phones.Forget(((PairedPhone)c.Items["phone"]!).Id); return Send(c, new { ok = true }); });

        app.MapGet("/api/state", (HttpContext c) => Send(c, State(((PairedPhone)c.Items["phone"]!).Id)));
        app.MapGet("/api/places", async (HttpContext c) => await Send(c, await Task.Run(Places)));
        app.MapPost("/api/list", async (HttpContext c) =>
        {
            var r = await Body<ListIn>(c); if (r?.Path is not { } p) { await Fail(c, "Which folder?"); return; } var list = await Task.Run(() => { var l = new List<Entry>(); var todo = new Stack<string>(); todo.Push(p); while (todo.TryPop(out var f) && l.Count < 200_000) { c.RequestAborted.ThrowIfCancellationRequested(); try { if (f == PathX.ThisPc) { foreach (var d in DriveInfo.GetDrives()) try { if (d.IsReady) l.Add(new(d.Name, Tab.DriveName(d.Name), true, d.AvailableFreeSpace, default)); } catch { } continue; } foreach (var e in Fs.For(f).List(f)) { if (e.Name.StartsWith("~orbit-")) continue; if (r.Flat && e.IsDir) { if (!e.IsLink && !e.Hidden) todo.Push(e.Path); } else l.Add(e); } } catch when (f != p) { } } return l; });
            long? free = await Task.Run(() => { try { return PathX.IsUsb(p) || p == PathX.ThisPc ? null : Fs.For(p).FreeSpace(PathX.IsLocal(p) ? PathX.Root(p) : p); } catch { return null; } }); await Send(c, new { path = p, parent = PathX.Parent(p), name = PathX.Parent(p) == PathX.ThisPc ? Tab.DriveName(p) : PathX.Name(p), free, items = await Task.Run(() => { var t = System.Diagnostics.Stopwatch.StartNew(); return list.Select(e => Dto(e, !e.IsDir || !PathX.IsLocal(e.Path) || t.ElapsedMilliseconds > 400 || !Folders.IsEmpty(e.Path))).ToList(); }) });
        });
        app.MapGet("/api/thumb", async (HttpContext c) => { string p = Q(c, "path"); int.TryParse(Q(c, "size"), out int size); size = Math.Clamp(size, 32, 1024); await Few.WaitAsync(c.RequestAborted); byte[]? j; try { j = await Task.Run(() => Thumb(p, size)); } finally { Few.Release(); } if (j is null) { c.Response.StatusCode = 404; return; } c.Response.ContentType = j[0] == 0x89 ? "image/png" : "image/jpeg"; c.Response.Headers.CacheControl = "private, max-age=86400"; await c.Response.Body.WriteAsync(j, c.RequestAborted); });
        app.MapGet("/api/raw", Raw);
        app.MapPost("/api/op", async (HttpContext c) =>
        {
            var r = await Body<OpIn>(c); if (r?.Sources is not { Count: > 0 } || r.Kind is not ("copy" or "move" or "delete") || r.Kind != "delete" && string.IsNullOrEmpty(r.Dest)) { await Fail(c, "Which files, and where to?"); return; } var s = Settings.I;
            var j = Engine.I.Add(new JobSpec { Kind = r.Kind switch { "copy" => JobKind.Copy, "move" => JobKind.Move, _ => JobKind.Delete }, Sources = r.Sources, Dest = r.Kind == "delete" ? null : r.Dest, FullCheck = s.FullCheck, CleanFolders = s.CleanFolders, By = ((PairedPhone)c.Items["phone"]!).Name }); await Send(c, new { ok = true, id = j.Id });
        });
        app.MapPost("/api/job/{what}", (HttpContext c) => { var j = Engine.I.Current; switch (c.Request.RouteValues["what"]?.ToString()) { case "pause": j?.Pause(); break; case "resume": j?.Resume(); break; case "stop": if (j is not null) Engine.I.Remove(j); break; case "stop-all": Engine.I.StopAll(); break; } return Send(c, new { ok = true }); });
        app.MapPost("/api/answer", async (HttpContext c) => { var r = await Body<AnswerIn>(c); var q = Engine.I.Pending; if (r is null || q is null || q.Id != r.Id) { await Fail(c, "That question has already been answered."); return; } if (r.Stop) q.Stop(); else q.Reply(r.Each, r.Rest); await Send(c, new { ok = true }); });
        app.MapPost("/api/mkdir", async (HttpContext c) => { var r = await Body<PathsIn>(c); await Do(c, () => { string n = (r?.Name ?? "").Trim(), at = r?.Path ?? ""; if (NameRules.Problem(n, at) is { } bad) throw new FileProblem(Why.Name, bad); string p = PathX.Join(at, n); if (Fs.For(p).Stat(p) is not null) throw new FileProblem(Why.Name, "There's already something with that name there."); Fs.For(p).CreateFolder(p); }); });
        app.MapPost("/api/rename", async (HttpContext c) => { var r = await Body<PathsIn>(c); await Do(c, () => { string p = r?.Path ?? "", n = (r?.Name ?? "").Trim(), to = PathX.Join(PathX.Parent(p)!, n); if (NameRules.Problem(n, p) is { } bad) throw new FileProblem(Why.Name, bad); if (!PathX.Same(p, to) && Fs.For(to).Stat(to) is not null) throw new FileProblem(Why.Name, $"There's already something called {n} there."); Fs.For(p).Rename(p, n); History.Note(JobKind.Rename, new() { new(p, to) }); }); });
        app.MapPost("/api/bulk-rename", async (HttpContext c) => { var r = await Body<RenameIn>(c); if (r?.Paths is not { Count: > 0 } || r.Rules is null) { await Fail(c, "Which files?"); return; } await Send(c, await Task.Run<object>(() => { var es = r.Paths.Select(p => Fs.For(p).Stat(p)).OfType<Entry>().ToList(); var mine = es.Select(e => e.Path).ToHashSet(); var others = Fs.For(es[0].Path).List(PathX.Parent(es[0].Path)!).Where(e => !mine.Contains(e.Path)).Select(e => e.Name); var plan = r.Rules.Preview(es, others); if (!r.Go) return new { items = plan.Select(x => new { old = x.entry.Name, name = x.name, problem = x.problem }) }; var (done, failed) = RenameRules.Run(plan); Interlocked.Increment(ref _gen); return new { done = done.Count, failed = failed.Select(f => new { name = f.Item1, why = f.Item2 }) }; })); });

        app.MapGet("/api/history", (HttpContext c) => Send(c, History.All().Take(200).Select(Rec)));
        app.MapGet("/api/history/{id}", (HttpContext c) => { string id = c.Request.RouteValues["id"]!.ToString()!; var r = History.Get(id); return r is null ? Fail(c, "That isn't in the history any more.", 404) : Send(c, new { record = Rec(r), undo = History.Undo(r).why, items = History.Items(id, 5000).OrderByDescending(i => i.Outcome is Outcome.Failed or Outcome.CopiedOnly).Take(2000).Select(i => new { from = i.From, to = i.To, size = i.Size, outcome = i.Outcome.ToString(), reason = i.Reason, fix = i.Fix }) }); });
        app.MapPost("/api/history/{id}/{what}", (HttpContext c) =>
        {
            var r = History.Get(c.Request.RouteValues["id"]!.ToString()!); if (r is null) return Fail(c, "That isn't in the history any more.", 404); string w = c.Request.RouteValues["what"]!.ToString()!; if (w == "resume" && r.Unfinished && Engine.I.Current?.Id != r.Id) { Engine.I.Resume(r); return Send(c, new { ok = true }); }
            JobSpec? s; string why = "There's nothing to try again."; if (w == "undo") (s, why) = History.Undo(r); else s = Engine.Retry(r, History.Items(r.Id), w == "fix"); if (s is null) return Fail(c, why); s.By = ((PairedPhone)c.Items["phone"]!).Name; Engine.I.Add(s); return Send(c, new { ok = true });
        });
        app.MapGet("/api/log", (HttpContext c) => Send(c, Log.Tail(400).AsEnumerable().Reverse().Select(l => new { at = l.At.ToString("HH:mm:ss"), kind = l.Kind.ToString().ToLowerInvariant(), text = l.Text })));
        app.MapPost("/api/settings", async (HttpContext c) => { var r = await Body<SetIn>(c); if (r is null) { await Fail(c, "Nothing was sent."); return; } Ui(() => { var s = Settings.I; if (r.FullCheck is { } a) s.FullCheck = a; if (r.CleanFolders is { } b) s.CleanFolders = b; if (r.LimitOn is { } l) s.LimitOn = l; if (r.LimitMb is { } m) s.LimitMb = m; if (r.Pin is { } p) (System.Windows.Application.Current.MainWindow as MainWindow)?.Pin(p, true); if (r.Unpin is { } u) (System.Windows.Application.Current.MainWindow as MainWindow)?.Pin(u, false); s.Save(); return 0; }); await Send(c, new { ok = true }); });
        app.MapPost("/api/open", async (HttpContext c) => { var r = await Body<PathsIn>(c); string p = r?.Path ?? ""; string ext = PathX.Ext(p); if (!PathX.IsLocal(p) || !File.Exists(p) && !Directory.Exists(p)) { await Fail(c, "It isn't on the PC."); return; } if (Kinds.Kind(new Entry(p, PathX.Name(p), Directory.Exists(p), 0, default)) == "program") { await Fail(c, "Programs can't be started from the phone. Tether does that."); return; } string? bad = Shell.Open(p); if (bad is null) await Send(c, new { ok = true }); else await Fail(c, bad); });
    }
    private async Task Do(HttpContext c, Action a) { await Task.Run(a); Interlocked.Increment(ref _gen); await Send(c, new { ok = true }); }
    private static object Rec(JobRecord r) => new { id = r.Id, what = r.What, kind = r.Spec.Kind.ToString().ToLowerInvariant(), started = new DateTimeOffset(r.Started).ToUnixTimeMilliseconds(), seconds = r.Seconds, bytes = r.Bytes, done = r.Done, skipped = r.Skipped, failed = r.Failed, unfinished = r.Unfinished, undone = r.Undone is not null, dest = r.Spec.Dest, by = r.Spec.By };

    private object State(string phone)
    {
        var j = Engine.I.Current; var q = Engine.I.Pending; object? job = null; if (j is not null) { var (b, left) = j.Rate(); job = new { id = j.Id, title = j.Title, state = j.PauseAsked ? "Paused" : j.State.ToString(), current = j.Current, note = j.Note, files = j.FilesTotal, filesDone = j.FilesDone, bytes = j.BytesTotal, bytesDone = j.BytesDone, fraction = j.Fraction, speed = b, elapsed = j.Elapsed.TotalSeconds, left = left?.TotalSeconds, quiet = j.Quiet.TotalSeconds, problems = j.FailedCount }; }
        return new { version = App.Version, name = Environment.MachineName, phoneId = phone, gen = _gen, queued = Engine.I.Queue.Count, job, question = q is null ? null : new { id = q.Id, kind = q.Kind, text = q.Text, move = q.Job.Spec.Kind != JobKind.Copy, count = q.Conflicts.Count, conflicts = q.Conflicts.Take(300).Select(x => new { i = x.Index, from = Dto(x.From), to = Dto(x.To) }) }, settings = new { fullCheck = Settings.I.FullCheck, cleanFolders = Settings.I.CleanFolders, limitOn = Settings.I.LimitOn, limitMb = Settings.I.LimitMb } };
    }
    private static object Places()
    {
        var pins = Ui(() => Settings.I.Pinned.ToList()); var drives = new List<object>(); foreach (var d in DriveInfo.GetDrives()) try { if (d.IsReady) drives.Add(new { path = d.Name, name = Tab.DriveName(d.Name), free = d.AvailableFreeSpace, total = d.TotalSize }); } catch { }
        return new { pinned = pins.Select(p => new { path = p, name = PathX.Parent(p) == PathX.ThisPc ? Tab.DriveName(p) : PathX.Name(p) }), folders = Shell.KnownFolders().Select(k => new { path = k.path, name = k.name }), drives, phones = ((Fs.Usb as UsbFs)?.Known() ?? new()).Select(p => new { path = "usb://" + p.key, name = p.name + " (cable)" }) };
    }
    /// <summary>So a screenful of thumbnails doesn't start dozens at once.</summary>
    private static readonly SemaphoreSlim Few = new(5);
    /// <summary>Whether any of it can be seen through; that needs a PNG, as JPEG would make it black.</summary>
    private static bool Clear(BitmapSource b) { if (b.Format != System.Windows.Media.PixelFormats.Bgra32 && b.Format != System.Windows.Media.PixelFormats.Pbgra32) return false; int w = b.PixelWidth; var px = new byte[w * b.PixelHeight * 4]; b.CopyPixels(px, w * 4, 0); for (int i = 3; i < px.Length; i += 4) if (px[i] < 250) return true; return false; }
    private static byte[]? Thumb(string path, int size)
    {
        try { if (PathX.IsUsb(path)) return (Fs.Usb as UsbFs)?.Thumbnail(path); if (!PathX.IsLocal(path)) return null; BitmapSource? b = null; var t = new Thread(() => { try { string ext = PathX.Ext(path); b = Papers.Has(ext, 256) ? Papers.Make(path, ext, size) : Thumbs.FromWindows(path, size); } catch { } }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start(); if (!t.Join(8000) || b is null) return null; BitmapEncoder e = Clear(b) ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 90 }; e.Frames.Add(BitmapFrame.Create(b)); using var m = new MemoryStream(); e.Save(m); return m.ToArray(); } catch { return null; }
    }
    private static async Task Raw(HttpContext c)
    {
        string p = Q(c, "path"); string mime = PathX.Ext(p) switch { "jpg" or "jpeg" => "image/jpeg", "png" => "image/png", "gif" => "image/gif", "webp" => "image/webp", "mp4" or "m4v" => "video/mp4", "webm" => "video/webm", "mkv" => "video/x-matroska", "mov" => "video/quicktime", "mp3" => "audio/mpeg", "txt" or "log" or "md" => "text/plain; charset=utf-8", _ => "application/octet-stream" };
        if (PathX.IsLocal(p)) { if (!File.Exists(p)) { await Fail(c, "It isn't there any more.", 404); return; } await Results.File(p, mime, enableRangeProcessing: true).ExecuteAsync(c); return; } c.Response.ContentType = mime; await using var s = await Task.Run(() => Fs.For(p).OpenRead(p)); if (s.Length >= 0) c.Response.ContentLength = s.Length; var buf = new byte[1 << 18]; while (true) { int n = await Task.Run(() => s.Read(buf, 0, buf.Length)); if (n == 0) break; await c.Response.Body.WriteAsync(buf.AsMemory(0, n), c.RequestAborted); }
    }
}
