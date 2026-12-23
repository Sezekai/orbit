using Orbit.Core;

/// <summary>A pretend phone kept in a folder, that can be told to break in the ways real ones do.</summary>
sealed class FakePhone(string root) : Fs
{
    public HashSet<string> Damaged = new(), CutShort = new(), Hangs = new(), KillsLink = new(), WontDelete = new();
    public volatile bool Connected = true;
    public int Aborts;
    private readonly ManualResetEventSlim _abort = new(false);
    private string Real(string p) => Path.Combine(root, PathX.Rest(p).Replace('/', Path.DirectorySeparatorChar));
    /// <summary>Disconnects for a moment at one exact step: "delete", "rename" or "write", before it happens or just after (the answer is lost).</summary>
    public string? DropAt; public bool DropAfter;
    private void Step(string what, Action a) { bool hit = DropAt == what; if (hit) DropAt = null; if (!hit) { a(); return; } if (DropAfter) a(); Connected = false; Task.Delay(500).ContinueWith(_ => Connected = true); throw new FileProblem(Why.DeviceGone, "gone"); }
    private void Check() { if (!Connected) throw new FileProblem(Why.DeviceGone, "gone"); }
    public override IEnumerable<Entry> List(string f) { Check(); return Fs.Local.List(Real(f)).Select(e => e with { Path = PathX.Join(f, e.Name) }).ToList(); }
    public override Entry? Stat(string p) { Check(); return Fs.Local.Stat(Real(p)) is { } e ? e with { Path = p } : null; }
    public override Stream OpenRead(string p)
    {
        Check(); string n = PathX.Name(p);
        if (Hangs.Contains(n)) { _abort.Reset(); _abort.Wait(20000); throw new IOException("aborted"); }
        if (KillsLink.Contains(n)) { Connected = false; Task.Delay(300).ContinueWith(_ => Connected = true); throw new IOException("link"); }
        if (Damaged.Contains(n)) throw new IOException("bad", unchecked((int)0x80070017));
        var s = Fs.Local.OpenRead(Real(p));
        if (CutShort.Contains(n)) { var b = new byte[s.Length / 2]; s.ReadExactly(b); s.Dispose(); return new MemoryStream(b); }
        return s;
    }
    public override void Abort(string p) { Aborts++; _abort.Set(); }
    public override void Write(string p, Stream s, long size, DateTime m, CancellationToken ct) { Check(); if (NameRules.Problem(PathX.Name(p), "usb://x") is { } bad) throw new FileProblem(Why.Name, bad); Step("write", () => Fs.Local.Write(Real(p), s, size, m, ct)); }
    public override void CreateFolder(string p) => Directory.CreateDirectory(Real(p));
    public override void DeleteFile(string p) { Check(); if (WontDelete.Contains(PathX.Name(p))) throw new UnauthorizedAccessException(); Step("delete", () => Fs.Local.DeleteFile(Real(p))); }
    public override void DeleteEmptyFolder(string p) => Fs.Local.DeleteEmptyFolder(Real(p));
    public override void Rename(string p, string n) { Check(); Step("rename", () => Fs.Local.Rename(Real(p), n)); }
    public override long? FreeSpace(string p) => 1L << 40;
    public override bool IsAvailable(string p) => Connected;
}
