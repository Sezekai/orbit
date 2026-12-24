using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Orbit.Core;
using SharpCompress.Archives;

namespace Orbit.App.Platform;

/// <summary>
/// The first page of documents, and the covers of comics and books, for files Windows has no thumbnail of. Office files are
/// drawn from what's in them: close enough to recognise, without Office being there.
/// </summary>
public static class Papers
{
    private static readonly HashSet<string> Covers = new("cbz cbr cb7 cbt epub".Split(' ')), Office = new("docx docm dotx xlsx xlsm pptx pptm ppsx odt ods odp doc xls ppt".Split(' ')), Plain = new("txt md log csv json xml yml yaml ini cfg srt ass html htm css js ts cs py bat ps1 cmd".Split(' '));
    public static bool IsCover(string ext) => Covers.Contains(ext);
    /// <summary>A page is only worth drawing when it's big enough to tell from another; in lists, documents keep their icon.</summary>
    public static bool Has(string ext, int px) => Covers.Contains(ext) || px > 64 && (ext == "pdf" || Office.Contains(ext) || Plain.Contains(ext));
    public static bool Previews(string ext) => ext == "pdf" || Covers.Contains(ext) || Office.Contains(ext);

    /// <summary>The page or cover, its longest side <paramref name="max"/> pixels at most. Null when there's nothing to show.</summary>
    public static BitmapSource? Make(string path, string ext, int max)
    {
        try
        {
            if (ext == "pdf") return Pdf.Page(path, max);
            if (Covers.Contains(ext)) return ext == "epub" ? BookCover(path, max) : ComicCover(path, max);
            var b = ext switch { "docx" or "docm" or "dotx" => Word(path, max), "xlsx" or "xlsm" => Sheet(path, max), "pptx" or "pptm" or "ppsx" => Slide(path, max), "odt" or "ods" or "odp" => Inside(path, max, "Thumbnails/thumbnail.png"), _ => Plain.Contains(ext) ? Written(path, max) : null };
            return b ?? (Office.Contains(ext) ? Thumbs.FromWindows(path, max) : null);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    // ---- pictures inside other files ----
    private const long Most = 80 << 20;
    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    private static byte[] All(Stream s) { using (s) { using var m = new MemoryStream(); var b = new byte[81920]; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (m.Length > Most) throw new InvalidDataException("too big"); } return m.ToArray(); } }
    public static BitmapSource? Decode(byte[] d, int max)
    {
        using var m = new MemoryStream(d); var f = BitmapDecoder.Create(m, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]; int w = f.PixelWidth, h = f.PixelHeight; m.Position = 0;
        var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; if (Math.Max(w, h) > max) { if (w >= h) b.DecodePixelWidth = max; else b.DecodePixelHeight = max; } b.StreamSource = m; b.EndInit(); b.Freeze(); return b;
    }
    private static bool IsPage(string? n) => n is not null && !n.Contains("__MACOSX") && !Path.GetFileName(n.Replace('\\', '/')).StartsWith('.') && Path.GetExtension(n).TrimStart('.').ToLowerInvariant() is "jpg" or "jpeg" or "png" or "webp" or "gif" or "bmp" or "avif" or "jxl";
    /// <summary>The first page by name. The kind of archive is read from the file, as many .cbr files are really ZIPs.</summary>
    private static BitmapSource? ComicCover(string path, int max)
    {
        using var s = Open(path); int a = s.ReadByte(), b = s.ReadByte(); s.Position = 0;
        if (a == 'P' && b == 'K') { using var z = new ZipArchive(s, ZipArchiveMode.Read); var e = z.Entries.Where(e => IsPage(e.FullName)).OrderBy(e => e.FullName, NaturalComparer.I).FirstOrDefault(); return e is null ? null : Decode(All(e.Open()), max); }
        using var r = ArchiveFactory.Open(s); var p = r.Entries.Where(e => !e.IsDirectory && !e.IsEncrypted && IsPage(e.Key)).OrderBy(e => e.Key!, NaturalComparer.I).FirstOrDefault(); return p is null ? null : Decode(All(p.OpenEntryStream()), max);
    }
    private static BitmapSource? Inside(string path, int max, string name) { using var s = Open(path); using var z = new ZipArchive(s, ZipArchiveMode.Read); return z.GetEntry(name) is { } e ? Decode(All(e.Open()), max) : null; }
    private static BitmapSource? BookCover(string path, int max)
    {
        using var s = Open(path); using var z = new ZipArchive(s, ZipArchiveMode.Read);
        string? root = Xml(z, "META-INF/container.xml")?.Descendants().FirstOrDefault(x => x.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value; var opf = root is null ? null : Xml(z, root); string? at = null;
        if (opf is not null)
        {
            var items = opf.Descendants().Where(x => x.Name.LocalName == "item").ToList(); string? id = opf.Descendants().FirstOrDefault(x => x.Name.LocalName == "meta" && x.Attribute("name")?.Value == "cover")?.Attribute("content")?.Value; bool Pic(XElement x) => x.Attribute("media-type")?.Value.StartsWith("image/") == true;
            var c = items.FirstOrDefault(x => x.Attribute("properties")?.Value.Split(' ').Contains("cover-image") == true) ?? items.FirstOrDefault(x => id is not null && x.Attribute("id")?.Value == id && Pic(x)) ?? items.FirstOrDefault(x => Pic(x) && ((x.Attribute("id")?.Value + x.Attribute("href")?.Value).Contains("cover", StringComparison.OrdinalIgnoreCase)));
            if (c?.Attribute("href")?.Value is { } h) at = Join(root!, Uri.UnescapeDataString(h));
        }
        var e = (at is null ? null : z.GetEntry(at)) ?? z.Entries.Where(e => IsPage(e.FullName)).OrderByDescending(e => e.FullName.Contains("cover", StringComparison.OrdinalIgnoreCase)).ThenByDescending(e => e.Length).FirstOrDefault(); return e is null ? null : Decode(All(e.Open()), max);
    }

    // ---- Office ----
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main", X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", A = "http://schemas.openxmlformats.org/drawingml/2006/main", P = "http://schemas.openxmlformats.org/presentationml/2006/main", R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static XDocument? Xml(ZipArchive z, string name) { if (z.GetEntry(name.TrimStart('/')) is not { } e || e.Length > 40 << 20) return null; using var s = e.Open(); using var r = System.Xml.XmlReader.Create(s, new() { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null }); return XDocument.Load(r); }
    private static string Join(string from, string to) { if (to.StartsWith('/')) return to[1..]; var l = from.Split('/').SkipLast(1).ToList(); foreach (var p in to.Split('/')) if (p == "..") { if (l.Count > 0) l.RemoveAt(l.Count - 1); } else if (p != ".") l.Add(p); return string.Join('/', l); }
    /// <summary>What the parts of a document point at: other parts and pictures.</summary>
    private static Dictionary<string, (string type, string at)> Links(ZipArchive z, string part)
    {
        int k = part.LastIndexOf('/'); var d = new Dictionary<string, (string, string)>(); if (Xml(z, $"{part[..(k + 1)]}_rels/{part[(k + 1)..]}.rels") is not { } x) return d;
        foreach (var r in x.Root!.Elements()) if (r.Attribute("TargetMode")?.Value != "External" && r.Attribute("Id")?.Value is { } id && r.Attribute("Target")?.Value is { } t) d[id] = ((r.Attribute("Type")?.Value ?? "").Split('/')[^1], Join(part, t)); return d;
    }
    private static double N(string? s, double or = 0) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : or;
    private static Color? Hex(string? s) => s is { Length: 6 } && int.TryParse(s, NumberStyles.HexNumber, null, out int v) ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v) : null;
    private static Brush Ink(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static readonly Color Black = Color.FromRgb(0x1C, 0x1C, 0x1E);
    private static Typeface Face(string font, bool bold = false, bool italic = false) => new(new FontFamily(font + ", Segoe UI"), italic ? FontStyles.Italic : FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
    private static FormattedText Line(string s, double size, Brush b, double wide, bool bold = false, string font = "Segoe UI") => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face(font, bold), Math.Max(1, size), b, 1) { MaxTextWidth = Math.Max(1, wide) };

    /// <summary>Drawing needs a thread that keeps running, so all pages are drawn on one of their own.</summary>
    private static readonly Lazy<System.Windows.Threading.Dispatcher> Press = new(() => { System.Windows.Threading.Dispatcher? d = null; using var on = new ManualResetEventSlim(); var t = new Thread(() => { d = System.Windows.Threading.Dispatcher.CurrentDispatcher; on.Set(); System.Windows.Threading.Dispatcher.Run(); }) { IsBackground = true, Name = "Orbit: pages" }; t.SetApartmentState(ApartmentState.STA); t.Start(); on.Wait(); return d!; });
    private static BitmapSource Drawn(double w, double h, int max, Action<DrawingContext> draw, Color? paper = null) => Press.Value.Invoke(() =>
    {
        double k = max / Math.Max(w, h); var v = new DrawingVisual(); using (var d = v.RenderOpen()) { d.PushClip(new RectangleGeometry(new Rect(0, 0, w * k, h * k))); d.PushTransform(new ScaleTransform(k, k)); d.DrawRectangle(Ink(paper ?? Colors.White), null, new Rect(0, 0, w, h)); draw(d); }
        var b = new RenderTargetBitmap(Math.Max(1, (int)Math.Round(w * k)), Math.Max(1, (int)Math.Round(h * k)), 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return (BitmapSource)b;
    });

    private sealed record Look(double Size, bool Bold, bool Italic, Color Ink, string Font, string Side, double Before, double After);
    private static BitmapSource? Word(string path, int max)
    {
        using var s = Open(path); using var z = new ZipArchive(s, ZipArchiveMode.Read); if (Xml(z, "word/document.xml")?.Root?.Element(W + "body") is not { } body) return null; var links = Links(z, "word/document.xml"); var styles = Xml(z, "word/styles.xml")?.Root;
        // sizes in the file are twentieths of a point; a page here is measured in 96ths of an inch
        double T(XAttribute? a, double or) => N(a?.Value, or) / 15; var sec = body.Descendants(W + "sectPr").FirstOrDefault(); var sz = sec?.Element(W + "pgSz"); var mar = sec?.Element(W + "pgMar"); double w = T(sz?.Attribute(W + "w"), 11906), h = T(sz?.Attribute(W + "h"), 16838), l = T(mar?.Attribute(W + "left"), 1440), r = T(mar?.Attribute(W + "right"), 1440), top = Math.Abs(T(mar?.Attribute(W + "top"), 1440));
        if (w < 50 || h < 50) return null; var byId = styles?.Elements(W + "style").Where(x => x.Attribute(W + "styleId") is not null).GroupBy(x => x.Attribute(W + "styleId")!.Value).ToDictionary(g => g.Key, g => g.First()) ?? new(); var usual = styles?.Elements(W + "style").FirstOrDefault(x => x.Attribute(W + "type")?.Value == "paragraph" && x.Attribute(W + "default")?.Value is "1" or "true");
        static bool On(XElement? e, bool or) => e is null ? or : e.Attribute(W + "val")?.Value is not ("0" or "false" or "none");
        Look Run(Look k, XElement? p) => p is null ? k : k with { Size = p.Element(W + "sz") is { } q ? N(q.Attribute(W + "val")?.Value, 22) / 2 * 96 / 72 : k.Size, Bold = On(p.Element(W + "b"), k.Bold), Italic = On(p.Element(W + "i"), k.Italic), Ink = Hex(p.Element(W + "color")?.Attribute(W + "val")?.Value) ?? k.Ink, Font = p.Element(W + "rFonts")?.Attribute(W + "ascii")?.Value ?? k.Font };
        Look Par(Look k, XElement? p) => p is null ? k : k with { Side = p.Element(W + "jc")?.Attribute(W + "val")?.Value ?? k.Side, Before = p.Element(W + "spacing")?.Attribute(W + "before") is { } b ? T(b, 0) : k.Before, After = p.Element(W + "spacing")?.Attribute(W + "after") is { } a ? T(a, 0) : k.After };
        Look Style(Look k, XElement? st, int deep = 0) { if (st is null || deep > 12) return k; if (st.Element(W + "basedOn")?.Attribute(W + "val")?.Value is { } b) k = Style(k, byId.GetValueOrDefault(b), deep + 1); return Run(Par(k, st.Element(W + "pPr")), st.Element(W + "rPr")); }
        var def = styles?.Element(W + "docDefaults"); var plain = Style(Par(Run(new(13.3, false, false, Black, "Calibri", "left", 0, 0), def?.Element(W + "rPrDefault")?.Element(W + "rPr")), def?.Element(W + "pPrDefault")?.Element(W + "pPr")), usual); BitmapSource? Pic(XElement x) { try { return x.Descendants(A + "blip").FirstOrDefault()?.Attribute(R + "embed")?.Value is { } id && links.TryGetValue(id, out var to) && z.GetEntry(to.at) is { } e ? Decode(All(e.Open()), 900) : null; } catch { return null; } }
        return Drawn(w, h, max, d =>
        {
            double Paragraph(XElement p, double x, double y, double wide)
            {
                var pp = p.Element(W + "pPr"); string? sid = pp?.Element(W + "pStyle")?.Attribute(W + "val")?.Value; var k = Par(sid is null ? plain : Style(plain, byId.GetValueOrDefault(sid)), pp); var text = new System.Text.StringBuilder(); var parts = new List<(int from, int n, Look k)>(); y += k.Before; double inset = T(pp?.Element(W + "ind")?.Attribute(W + "left") ?? pp?.Element(W + "ind")?.Attribute(W + "start"), 0); bool dot = pp?.Element(W + "numPr") is not null || sid is not null && byId.GetValueOrDefault(sid)?.Element(W + "pPr")?.Element(W + "numPr") is not null; if (dot && inset == 0) inset = 24; x += inset; wide -= inset;
                foreach (var run in p.Descendants(W + "r"))
                {
                    var rk = Run(k, run.Element(W + "rPr")); int from = text.Length;
                    foreach (var c in run.Elements()) switch (c.Name.LocalName)
                        {
                            case "t": text.Append(c.Value); break; case "tab": text.Append("    "); break; case "br": case "cr": if (c.Attribute(W + "type")?.Value == "page") { Flush(); return h + 1; } text.Append('\n'); break;
                            case "drawing": if (c.Descendants().FirstOrDefault(q => q.Name.LocalName == "extent") is { } ex && Pic(c) is { } img) { Flush(); double pw = N(ex.Attribute("cx")?.Value) / 9525, ph = N(ex.Attribute("cy")?.Value) / 9525, f = pw > wide && pw > 0 ? wide / pw : 1; pw *= f; ph *= f; d.DrawImage(img, new Rect(k.Side == "center" ? x + (wide - pw) / 2 : x, y, Math.Max(1, pw), Math.Max(1, ph))); y += ph; from = 0; } break;
                        }
                    if (text.Length > from) parts.Add((from, text.Length - from, rk)); if (text.Length > 6000) break;
                }
                void Flush() { if (text.Length == 0) return; y = Put(y); text.Clear(); parts.Clear(); }
                double Put(double at) { var f = new FormattedText(text.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face(k.Font, k.Bold, k.Italic), Math.Clamp(k.Size, 1, 400), Ink(k.Ink), 1) { MaxTextWidth = Math.Max(10, wide), TextAlignment = k.Side switch { "center" => TextAlignment.Center, "right" or "end" => TextAlignment.Right, "both" => TextAlignment.Justify, _ => TextAlignment.Left } }; foreach (var (a, n, q) in parts) { f.SetFontSize(Math.Clamp(q.Size, 1, 400), a, n); f.SetFontTypeface(Face(q.Font, q.Bold, q.Italic), a, n); f.SetForegroundBrush(Ink(q.Ink), a, n); } if (dot) d.DrawEllipse(Ink(k.Ink), null, new Point(x - 11, at + k.Size * 0.72), 2, 2); d.DrawText(f, new Point(x, at)); return at + f.Height; }
                if (text.Length > 0) y = Put(y); else if (!p.Descendants(W + "drawing").Any()) y += k.Size * 1.25; return y + k.After;
            }
            double Block(XElement e, double x, double y, double wide)
            {
                if (e.Name == W + "p") return Paragraph(e, x, y, wide); if (e.Name == W + "sdt") { foreach (var c in e.Element(W + "sdtContent")?.Elements() ?? Enumerable.Empty<XElement>()) y = Block(c, x, y, wide); return y; } if (e.Name != W + "tbl") return y;
                var grid = e.Element(W + "tblGrid")?.Elements(W + "gridCol").Select(g => T(g.Attribute(W + "w"), 1440)).ToArray() ?? Array.Empty<double>(); double sum = grid.Sum(), f = sum > wide ? wide / sum : 1; var pen = new Pen(Ink(Color.FromRgb(0xA8, 0xAC, 0xB4)), 0.8);
                foreach (var row in e.Elements(W + "tr"))
                {
                    if (y > h) break; double at = x, low = y + 10; int g = 0; var cells = new List<(double x, double w)>(); foreach (var tc in row.Elements(W + "tc")) { int span = (int)N(tc.Element(W + "tcPr")?.Element(W + "gridSpan")?.Attribute(W + "val")?.Value, 1); double cw = grid.Length > g ? grid.Skip(g).Take(span).Sum() * f : 90; g += span; double cy = y + 2; foreach (var c in tc.Elements()) cy = Block(c, at + 6, cy, cw - 12); low = Math.Max(low, cy + 2); cells.Add((at, cw)); at += cw; }
                    foreach (var (cx, cw) in cells) d.DrawRectangle(null, pen, new Rect(cx, y, Math.Max(1, cw), Math.Max(1, low - y))); y = low;
                }
                return y;
            }
            double y0 = top; foreach (var e in body.Elements()) { if (y0 > h) break; y0 = Block(e, l, y0, Math.Max(20, w - l - r)); }
        });
    }

    private static BitmapSource? Sheet(string path, int max)
    {
        using var s = Open(path); using var z = new ZipArchive(s, ZipArchiveMode.Read); var book = Xml(z, "xl/workbook.xml"); var links = Links(z, "xl/workbook.xml"); string? id = book?.Descendants(X + "sheet").FirstOrDefault(x => x.Attribute("state")?.Value is null or "visible")?.Attribute(R + "id")?.Value; if (id is null || !links.TryGetValue(id, out var at) || z.GetEntry(at.at) is not { } entry) return null;
        var shared = Xml(z, "xl/sharedStrings.xml")?.Root?.Elements(X + "si").Select(x => string.Concat(x.Descendants(X + "t").Where(t => t.Parent?.Name != X + "rPh").Select(t => t.Value))).ToArray() ?? Array.Empty<string>();
        var st = Xml(z, "xl/styles.xml")?.Root; var fonts = st?.Element(X + "fonts")?.Elements().ToArray() ?? Array.Empty<XElement>(); var fills = st?.Element(X + "fills")?.Elements().ToArray() ?? Array.Empty<XElement>(); var own = st?.Element(X + "numFmts")?.Elements().ToDictionary(f => (int)N(f.Attribute("numFmtId")?.Value), f => f.Attribute("formatCode")?.Value ?? "") ?? new(); var xf = st?.Element(X + "cellXfs")?.Elements().ToArray() ?? Array.Empty<XElement>();
        Color? Rgb(XElement? c) => c?.Attribute("rgb")?.Value is { Length: 8 } v ? Hex(v[2..]) : null; (bool bold, Color? ink, Color? fill, bool date, bool pct) Of(int i) { if (i < 0 || i >= xf.Length) return default; var x = xf[i]; int f = (int)N(x.Attribute("fontId")?.Value), l = (int)N(x.Attribute("fillId")?.Value), n = (int)N(x.Attribute("numFmtId")?.Value); string code = own.GetValueOrDefault(n, ""); var fo = f < fonts.Length ? fonts[f] : null; var fi = l < fills.Length ? fills[l].Element(X + "patternFill") : null; return (fo?.Element(X + "b") is not null, Rgb(fo?.Element(X + "color")), fi?.Attribute("patternType")?.Value == "solid" ? Rgb(fi.Element(X + "fgColor")) : null, n is >= 14 and <= 17 or 22 || code.Contains("yy") || code.Contains("dd"), n is 9 or 10 || code.Contains('%')); }
        // only the top of the sheet is read, however long it is
        const int Cols = 9, Rows = 30; var widths = Enumerable.Repeat(68.0, Cols).ToArray(); var cells = new Dictionary<(int r, int c), (string text, bool num, int style)>(); int used = 0;
        using (var es = entry.Open()) using (var r = System.Xml.XmlReader.Create(es, new() { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null }))
        {
            int row = 0; bool go = r.Read(); while (go)
            {
                if (r.NodeType != System.Xml.XmlNodeType.Element) { go = r.Read(); continue; }
                if (r.LocalName == "col") { int a = (int)N(r.GetAttribute("min")), b = (int)N(r.GetAttribute("max")); double cw = N(r.GetAttribute("width"), 9) * 7 + 5; if (r.GetAttribute("hidden") == "1") cw = 0; for (int c = a; c <= Math.Min(b, Cols); c++) if (c > 0) widths[c - 1] = Math.Min(cw, 320); }
                else if (r.LocalName == "row") { row = (int)N(r.GetAttribute("r"), row + 1); if (row > Rows) break; }
                else if (r.LocalName == "c")
                {
                    string rf = r.GetAttribute("r") ?? ""; int c = 0; foreach (char ch in rf) { if (!char.IsLetter(ch)) break; c = c * 26 + (char.ToUpperInvariant(ch) - 'A' + 1); } string type = r.GetAttribute("t") ?? "n"; int style = (int)N(r.GetAttribute("s")); var e = (XElement)XNode.ReadFrom(r); if (c is < 1 or > Cols) continue; string v = e.Element(X + "v")?.Value ?? ""; bool num = type == "n" && v.Length > 0;
                    if (type == "s") v = (int)N(v, -1) is var k && k >= 0 && k < shared.Length ? shared[k] : ""; else if (type == "inlineStr") v = string.Concat(e.Descendants(X + "t").Select(t => t.Value)); else if (type == "b") v = v == "1" ? "TRUE" : "FALSE"; else if (num) { var o = Of(style); double q = N(v); v = o.date && q is > 1 and < 200000 ? DateTime.FromOADate(q).ToString("yyyy-MM-dd") : o.pct ? q.ToString("0.##%", CultureInfo.InvariantCulture) : Math.Round(q, 2).ToString(CultureInfo.InvariantCulture); }
                    cells[(row, c)] = (v, num, style); used = Math.Max(used, row); continue; // ReadFrom has moved on already
                }
                go = r.Read();
            }
        }
        const double H = 21, Side = 30; double w = Side + widths.Sum(), h = Math.Clamp(w * 0.78, 240, H * (Rows + 1)); return Drawn(w, h, max, d =>
        {
            var line = Ink(Color.FromRgb(0xD9, 0xDC, 0xE1)); var head = Ink(Color.FromRgb(0xEE, 0xF1, 0xF4)); var grey = Ink(Color.FromRgb(0x5E, 0x65, 0x70)); d.DrawRectangle(head, null, new Rect(0, 0, w, H)); d.DrawRectangle(head, null, new Rect(0, 0, Side, h)); double x = Side;
            for (int c = 1; c <= Cols; c++) { double cw = widths[c - 1]; for (int r = 1; r * H < h; r++) if (cells.TryGetValue((r, c), out var v)) { var o = Of(v.style); double y = r * H; if (o.fill is { } fill) d.DrawRectangle(Ink(fill), null, new Rect(x, y, cw, H)); if (v.text.Length == 0 || cw < 8) continue; var t = Line(v.text.Length > 200 ? v.text[..200] : v.text, 12.5, Ink(o.ink ?? Black), cw - 6, o.bold, "Calibri"); t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis; if (v.num) t.TextAlignment = TextAlignment.Right; d.DrawText(t, new Point(x + 3, y + 2.5)); } var n = Line(((char)('A' + c - 1)).ToString(), 11, grey, Math.Max(8, cw)); n.TextAlignment = TextAlignment.Center; if (cw > 8) d.DrawText(n, new Point(x, 3)); d.DrawRectangle(line, null, new Rect(x, 0, 1, h)); x += cw; }
            for (int r = 1; r * H < h; r++) { d.DrawRectangle(line, null, new Rect(0, r * H, w, 1)); var n = Line(r.ToString(), 11, grey, Side - 4); n.TextAlignment = TextAlignment.Center; d.DrawText(n, new Point(2, r * H + 3)); }
        });
    }

    private static BitmapSource? Slide(string path, int max)
    {
        using var s = Open(path); using var z = new ZipArchive(s, ZipArchiveMode.Read);
        // PowerPoint can keep a small picture of the first slide; it's the real thing, so it's used while it's sharp enough
        if (z.GetEntry("docProps/thumbnail.jpeg") is { } own) try { if (Decode(All(own.Open()), max) is { } b && (b.PixelWidth >= max * 0.6 || max <= 256)) return b; } catch { }
        var pres = Xml(z, "ppt/presentation.xml"); var pl = Links(z, "ppt/presentation.xml"); string? id = pres?.Descendants(P + "sldId").FirstOrDefault()?.Attribute(R + "id")?.Value; if (id is null || !pl.TryGetValue(id, out var first)) return null; const double Emu = 9525; var size = pres!.Descendants(P + "sldSz").FirstOrDefault(); double w = N(size?.Attribute("cx")?.Value, 12192000) / Emu, h = N(size?.Attribute("cy")?.Value, 6858000) / Emu;
        string? Next(string part, string type) => Links(z, part).Values.FirstOrDefault(v => v.type == type).at; string? layout = Next(first.at, "slideLayout"), master = layout is null ? null : Next(layout, "slideMaster"), theme = master is null ? null : Next(master, "theme"); var parts = new[] { master, layout, first.at }.Where(p => p is not null).Select(p => (at: p!, x: Xml(z, p!), links: Links(z, p!))).Where(p => p.x is not null).ToList(); if (parts.Count == 0) return null;
        var pal = new Dictionary<string, Color>(); foreach (var c in (theme is null ? null : Xml(z, theme))?.Descendants(A + "clrScheme").FirstOrDefault()?.Elements() ?? Enumerable.Empty<XElement>()) if ((Hex(c.Element(A + "srgbClr")?.Attribute("val")?.Value) ?? Hex(c.Element(A + "sysClr")?.Attribute("lastClr")?.Value)) is { } v) pal[c.Name.LocalName] = v; var map = master is null ? null : parts[0].x!.Descendants(P + "clrMap").FirstOrDefault();
        Color? Paint(XElement? fill) { if (fill is null) return null; if (Hex(fill.Element(A + "srgbClr")?.Attribute("val")?.Value) is { } c) return c; if (fill.Element(A + "schemeClr") is not { } sc || sc.Attribute("val")?.Value is not { } n) return null; n = map?.Attribute(n)?.Value ?? n switch { "bg1" => "lt1", "tx1" => "dk1", "bg2" => "lt2", "tx2" => "dk2", _ => n }; if (!pal.TryGetValue(n, out var k)) return null; double mod = N(sc.Element(A + "lumMod")?.Attribute("val")?.Value, 100000) / 1e5, off = N(sc.Element(A + "lumOff")?.Attribute("val")?.Value) / 1e5; byte M(byte b) => (byte)Math.Clamp(b * mod + 255 * off, 0, 255); return Color.FromRgb(M(k.R), M(k.G), M(k.B)); }
        BitmapSource? Pic(XElement? e, Dictionary<string, (string type, string at)> links) { try { return e?.Descendants(A + "blip").FirstOrDefault()?.Attribute(R + "embed")?.Value is { } i && links.TryGetValue(i, out var to) && z.GetEntry(to.at) is { } f ? Decode(All(f.Open()), 1200) : null; } catch { return null; } }
        Color paper = Colors.White; (BitmapSource pic, bool _)? back = null; foreach (var p in parts) if (p.x!.Descendants(P + "bg").FirstOrDefault() is { } bg) { if ((Paint(bg.Element(P + "bgPr")?.Element(A + "solidFill")) ?? Paint(bg.Element(P + "bgRef"))) is { } c) { paper = c; back = null; } if (Pic(bg.Element(P + "bgPr")?.Element(A + "blipFill"), p.links) is { } bp) back = (bp, true); }
        // a title or text box without a place of its own takes it from the layout, or from the master
        static (string type, string idx) Ph(XElement sp) => sp.Descendants(P + "ph").FirstOrDefault() is { } p ? (p.Attribute("type")?.Value ?? "body", p.Attribute("idx")?.Value ?? "") : ("", ""); static string Kin(string t) => t switch { "ctrTitle" => "title", "subTitle" or "obj" => "body", _ => t }; IEnumerable<XElement> Same(XElement sp) { var (t, i) = Ph(sp); if (t.Length == 0) yield break; for (int n = parts.Count - 2; n >= 0; n--) { var all = parts[n].x!.Descendants(P + "sp").ToList(); var hit = all.FirstOrDefault(x => Ph(x) is var q && q.type.Length > 0 && (i.Length > 0 && q.idx == i)) ?? all.FirstOrDefault(x => Ph(x) is var q && q.type.Length > 0 && Kin(q.type) == Kin(t)); if (hit is not null) yield return hit; } }
        Rect? Where(XElement? pr) { var x = pr?.Element(A + "xfrm"); if (x?.Element(A + "off") is not { } o || x.Element(A + "ext") is not { } e) return null; return new Rect(N(o.Attribute("x")?.Value) / Emu, N(o.Attribute("y")?.Value) / Emu, Math.Max(1, N(e.Attribute("cx")?.Value) / Emu), Math.Max(1, N(e.Attribute("cy")?.Value) / Emu)); }
        var ink = Paint(new XElement("f", new XElement(A + "schemeClr", new XAttribute("val", "tx1")))) ?? Black; var titles = parts[0].x!.Descendants(P + "titleStyle").FirstOrDefault()?.Element(A + "lvl1pPr"); var bodies = parts[0].x!.Descendants(P + "bodyStyle").FirstOrDefault()?.Element(A + "lvl1pPr");
        return Drawn(w, h, max, d =>
        {
            if (back is { } b) d.DrawImage(b.pic, new Rect(0, 0, w, h));
            foreach (var part in parts) foreach (var e in part.x!.Descendants(P + "spTree").FirstOrDefault()?.Descendants().Where(e => e.Name == P + "sp" || e.Name == P + "pic") ?? Enumerable.Empty<XElement>())
                {
                    bool ph = Ph(e).type.Length > 0; if (ph && part.at != first.at) continue; var pr = e.Element(P + "spPr"); var kin = Same(e).ToList(); if ((Where(pr) ?? kin.Select(k => Where(k.Element(P + "spPr"))).FirstOrDefault(r => r is not null)) is not { } box) continue;
                    if (e.Name == P + "pic") { if (Pic(e, part.links) is { } img) d.DrawImage(img, box); continue; }
                    if (Paint(pr?.Element(A + "solidFill")) is { } fill) { if (pr!.Element(A + "prstGeom")?.Attribute("prst")?.Value == "ellipse") d.DrawEllipse(Ink(fill), null, new Point(box.X + box.Width / 2, box.Y + box.Height / 2), box.Width / 2, box.Height / 2); else d.DrawRectangle(Ink(fill), null, box); }
                    if (e.Element(P + "txBody") is not { } body) continue; string type = Kin(Ph(e).type); var st = type == "title" ? titles : type == "body" ? bodies : null; var def = new[] { st }.Concat(Enumerable.Reverse(kin).Select(k => k.Element(P + "txBody")?.Element(A + "lstStyle")?.Element(A + "lvl1pPr"))).Append(body.Element(A + "lstStyle")?.Element(A + "lvl1pPr")).Where(x => x is not null).ToList(); double usual = 18; Color colour = ink; string side = "l", anchor = "t"; bool heavy = false;
                    foreach (var q in def) { side = q!.Attribute("algn")?.Value ?? side; var rp = q.Element(A + "defRPr"); usual = rp?.Attribute("sz") is { } a ? N(a.Value) / 100 : usual; heavy = rp?.Attribute("b") is { } hv ? hv.Value == "1" : heavy; colour = Paint(rp?.Element(A + "solidFill")) ?? colour; } foreach (var q in Enumerable.Reverse(kin).Append(e)) anchor = q.Element(P + "txBody")?.Element(A + "bodyPr")?.Attribute("anchor")?.Value ?? anchor;
                    var lines = new List<FormattedText>(); foreach (var p in body.Elements(A + "p"))
                    {
                        string text = string.Concat(p.Descendants().Where(t => t.Name == A + "t" || t.Name == A + "br").Select(t => t.Name == A + "br" ? "\n" : t.Value)); var rp = p.Elements(A + "r").FirstOrDefault()?.Element(A + "rPr"); double pt = rp?.Attribute("sz") is { } a ? N(a.Value) / 100 : usual; var t = Line(text.Length == 0 ? " " : text, pt * 96 / 72, Ink(Paint(rp?.Element(A + "solidFill")) ?? colour), box.Width - 18, rp?.Attribute("b")?.Value is { } bo ? bo == "1" : heavy); t.TextAlignment = (p.Element(A + "pPr")?.Attribute("algn")?.Value ?? side) switch { "ctr" => TextAlignment.Center, "r" => TextAlignment.Right, _ => TextAlignment.Left }; lines.Add(t);
                    }
                    double high = lines.Sum(t => t.Height), y = anchor switch { "ctr" => box.Y + (box.Height - high) / 2, "b" => box.Bottom - high - 5, _ => box.Y + 5 }; foreach (var t in lines) { d.DrawText(t, new Point(box.X + 9, y)); y += t.Height; }
                }
        }, paper);
    }

    private static BitmapSource? Written(string path, int max)
    {
        var b = new byte[6000]; int n; using (var s = Open(path)) n = s.ReadAtLeast(b, b.Length, false); if (n == 0) return null; string t; using (var r = new StreamReader(new MemoryStream(b, 0, n), true)) t = r.ReadToEnd(); if (t.Take(500).Count(c => c == '\0' || c == '\uFFFD') > 20) return null;
        return Drawn(420, 560, max, d => { var f = Line(t.Replace("\t", "    ").TrimEnd('\uFFFD'), 13, Ink(Black), 372, font: "Consolas"); f.MaxTextHeight = 512; f.Trimming = TextTrimming.None; d.DrawText(f, new Point(24, 24)); });
    }
}

/// <summary>PDF pages, drawn by PDFium (the part of Chrome that shows PDFs).</summary>
internal static unsafe class Pdf
{
    [StructLayout(LayoutKind.Sequential)] private struct Access { public uint Length; public delegate* unmanaged[Cdecl]<IntPtr, uint, byte*, uint, int> Read; public IntPtr Param; }
    private const string Dll = "pdfium"; private const CallingConvention C = CallingConvention.Cdecl;
    [DllImport(Dll, CallingConvention = C)] private static extern void FPDF_InitLibrary();
    [DllImport(Dll, CallingConvention = C)] private static extern IntPtr FPDF_LoadCustomDocument(Access* a, byte* password);
    [DllImport(Dll, CallingConvention = C)] private static extern void FPDF_CloseDocument(IntPtr d);
    [DllImport(Dll, CallingConvention = C)] private static extern IntPtr FPDF_LoadPage(IntPtr d, int i);
    [DllImport(Dll, CallingConvention = C)] private static extern void FPDF_ClosePage(IntPtr p);
    [DllImport(Dll, CallingConvention = C)] private static extern float FPDF_GetPageWidthF(IntPtr p);
    [DllImport(Dll, CallingConvention = C)] private static extern float FPDF_GetPageHeightF(IntPtr p);
    [DllImport(Dll, CallingConvention = C)] private static extern IntPtr FPDFBitmap_CreateEx(int w, int h, int format, byte* bits, int stride);
    [DllImport(Dll, CallingConvention = C)] private static extern int FPDFBitmap_FillRect(IntPtr b, int x, int y, int w, int h, uint colour);
    [DllImport(Dll, CallingConvention = C)] private static extern void FPDFBitmap_Destroy(IntPtr b);
    [DllImport(Dll, CallingConvention = C)] private static extern void FPDF_RenderPageBitmap(IntPtr b, IntPtr p, int x, int y, int w, int h, int turn, int flags);
    private static readonly object One = new(); private static bool _on; // PDFium does one thing at a time
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    private static int Read(IntPtr p, uint at, byte* to, uint n) { try { var s = (FileStream)GCHandle.FromIntPtr(p).Target!; s.Position = at; s.ReadExactly(new Span<byte>(to, (int)n)); return 1; } catch { return 0; } }

    public static BitmapSource? Page(string path, int max)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (s.Length is 0 or > uint.MaxValue) return null; var h = GCHandle.Alloc(s); IntPtr doc = IntPtr.Zero, page = IntPtr.Zero;
        lock (One) try
            {
                if (!_on) { FPDF_InitLibrary(); _on = true; } var a = new Access { Length = (uint)s.Length, Read = &Read, Param = GCHandle.ToIntPtr(h) }; doc = FPDF_LoadCustomDocument(&a, null); if (doc == IntPtr.Zero || (page = FPDF_LoadPage(doc, 0)) == IntPtr.Zero) return null;
                double w = FPDF_GetPageWidthF(page), t = FPDF_GetPageHeightF(page); if (w < 1 || t < 1) return null; double k = max / Math.Max(w, t); int pw = Math.Max(1, (int)Math.Round(w * k)), ph = Math.Max(1, (int)Math.Round(t * k)); var px = new byte[pw * ph * 4];
                fixed (byte* b = px) { var m = FPDFBitmap_CreateEx(pw, ph, 3, b, pw * 4); if (m == IntPtr.Zero) return null; FPDFBitmap_FillRect(m, 0, 0, pw, ph, 0xFFFFFFFF); FPDF_RenderPageBitmap(m, page, 0, 0, pw, ph, 0, 1); FPDFBitmap_Destroy(m); }
                var o = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Bgr32, null, px, pw * 4); o.Freeze(); return o;
            }
            finally { if (page != IntPtr.Zero) FPDF_ClosePage(page); if (doc != IntPtr.Zero) FPDF_CloseDocument(doc); h.Free(); }
    }
}
