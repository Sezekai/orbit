using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Orbit.App.Platform;
using Orbit.Core;

namespace Orbit.App.UI;

/// <summary>The icons Orbit draws itself: folders, folders with a zip for archives, and pages for documents.</summary>
internal static class FileArt
{
    public const double FolderShape = 0.8, PageWide = 0.74, PageHigh = 0.94;
    private static readonly Dictionary<string, (string label, string letter, Color c)> Pages = new();
    static FileArt()
    {
        void A(string exts, string c, string letter, string? label = null) { foreach (var e in exts.Split(' ')) Pages[e] = (label ?? e.ToUpperInvariant(), letter, (Color)ColorConverter.ConvertFromString(c)); }
        A("doc docx docm dotx odt rtf", "#2F6FD0", "W"); A("xls xlsx xlsm ods csv", "#1E8E50", "X"); A("ppt pptx pptm ppsx odp", "#D2552B", "P"); A("pdf", "#D93A3A", "P"); A("txt md log", "#6B7688", "T"); A("json xml yml yaml ini cfg", "#7A5FD0", "{}"); A("html htm css js ts cs py bat ps1 cmd", "#0F8A98", "<>");
        A("epub mobi azw3", "#A8662A", "B"); A("cbz cbr cb7 cbt", "#B0439A", "C"); A("srt ass ssa vtt lrc", "#8A7A2A", "S"); A("ttf otf woff woff2", "#4A5A78", "A");
    }
    public static bool IsPage(Entry e) => !e.IsDir && (Pages.ContainsKey(e.Ext) || Kinds.Kind(e) is "document" or "other");
    public static bool IsZip(Entry e) => !e.IsDir && Kinds.Kind(e) == "archive" && !Pages.ContainsKey(e.Ext);
    /// <summary>How tall an icon is beside the size of its box.</summary>
    public static double High(Entry e) => e.IsDir || IsZip(e) ? FolderShape : IsPage(e) ? PageHigh : 0.84;
    public static Color FolderColour() => Themes.Current.WindowsFolders ? FolderArt.Yellow : ((SolidColorBrush)Application.Current.Resources["c.folder"]).Color;

    /// <summary>Draws it in the middle of a box, or standing on the box's bottom. False when this kind of file has a plain symbol instead.</summary>
    public static bool Draw(DrawingContext d, Entry e, Rect a, bool bottom, bool full = true)
    {
        double s = Math.Min(a.Width, a.Height / High(e)), cx = a.X + a.Width / 2, h = s * High(e), y = bottom ? a.Bottom - h : a.Y + (a.Height - h) / 2;
        if (e.IsDir) { FolderArt.Draw(d, new Rect(cx - s / 2, y, s, h), full, FolderColour()); return true; }
        if (IsZip(e)) { FolderArt.Draw(d, new Rect(cx - s / 2, y, s, h), false, FolderColour(), true); return true; }
        if (!IsPage(e)) return false; Page(d, new Rect(cx - s * PageWide / 2, y, s * PageWide, h), e.Ext); return true;
    }
    private static readonly Geometry Sheet = G("M6,0 L52,0 L74,22 L74,88 C74,91 71,94 68,94 L6,94 C3,94 0,91 0,88 L0,6 C0,3 3,0 6,0 Z"), Fold = G("M52,0 L74,22 L56,22 C54,22 52,20 52,18 Z");
    private static Geometry G(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }
    private static Brush B(Color c) { if (Brushes_.TryGetValue(c, out var b)) return b; b = new SolidColorBrush(c); b.Freeze(); return Brushes_[c] = b; }
    private static readonly Dictionary<Color, Brush> Brushes_ = new(); private static readonly Dictionary<string, Geometry> Words = new(); private static readonly Color Paper = Color.FromRgb(0xF1, 0xF4, 0xF8), Shade = Color.FromRgb(0xC3, 0xCB, 0xD7), Row = Color.FromRgb(0xCF, 0xD6, 0xE0);
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static void Page(DrawingContext d, Rect r, string ext)
    {
        bool known = Pages.TryGetValue(ext, out var p); if (!known) p = (ext.Length is > 0 and < 6 ? ext.ToUpperInvariant() : "", "", Color.FromRgb(0x7C, 0x87, 0x99));
        d.PushTransform(new MatrixTransform(r.Width / 74, 0, 0, r.Height / 94, r.X, r.Y));
        if (r.Height < 40) // in a list there's only room for a letter
        {
            d.DrawGeometry(B(known ? p.c : Paper), null, Sheet); d.DrawGeometry(B(known ? Themes.Mix(p.c, Colors.White, 0.55) : Shade), null, Fold); if (p.letter.Length > 0) Word(d, p.letter, new Rect(12, 32, 50, 46), Colors.White); else foreach (int y in new[] { 40, 56, 72 }) d.DrawRectangle(B(Shade), null, new Rect(14, y, 46, 7));
        }
        else
        {
            d.DrawGeometry(B(Paper), null, Sheet); d.DrawGeometry(B(Shade), null, Fold); int i = 0; foreach (int y in new[] { 16, 25, 34, 43, 52 }) d.DrawRoundedRectangle(B(Row), null, new Rect(10, y, i++ switch { 0 => 32, 1 => 34, 2 => 54, 3 => 48, _ => 54 }, 3.4), 1.7, 1.7);
            if (p.label.Length > 0) { d.DrawRoundedRectangle(B(p.c), null, new Rect(0, 62, 74, 21), 0, 0); Word(d, p.label, new Rect(9, 65.5, 56, 14), Colors.White); }
        }
        d.Pop();
    }
    private static void Word(DrawingContext d, string s, Rect r, Color c)
    {
        if (!Words.TryGetValue(s, out var g)) { if (Words.Count > 300) Words.Clear(); g = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Bold, 100, Brushes.White, 1).BuildGeometry(new Point(0, 0)); g.Freeze(); Words[s] = g; }
        var b = g.Bounds; if (b.IsEmpty) return; double k = Math.Min(r.Width / b.Width, r.Height / b.Height); d.PushTransform(new MatrixTransform(k, 0, 0, k, r.X + (r.Width - b.Width * k) / 2 - b.X * k, r.Y + (r.Height - b.Height * k) / 2 - b.Y * k)); d.DrawGeometry(B(c), null, g); d.Pop();
    }
    /// <summary>The kind of comic or book, in the corner of its cover, so it isn't taken for a picture.</summary>
    public static void Tag(DrawingContext d, string ext, Rect a, double size)
    {
        double h = Math.Clamp(size * 0.13, 12, 22), w = h * (ext.Length > 3 ? 2.5 : 2.1); var r = new Rect(a.Right - w - 4, a.Bottom - h - 4, w, h); d.DrawRoundedRectangle(B(Pages.TryGetValue(ext, out var p) ? p.c : Colors.Black), null, r, 3, 3); Word(d, ext.ToUpperInvariant(), new Rect(r.X + 4, r.Y + h * 0.24, w - 8, h * 0.52), Colors.White);
    }
}

/// <summary>A file's icon on its own, for the preview and the lists in windows.</summary>
internal sealed class FileMark : FrameworkElement
{
    private Entry? _e; public Entry? Of { get => _e; set { _e = value; InvalidateVisual(); } }
    public FileMark(Entry? e, double size) { _e = e; Width = Height = size; VerticalAlignment = VerticalAlignment.Center; HorizontalAlignment = HorizontalAlignment.Center; }
    private static readonly Typeface Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    protected override void OnRender(DrawingContext d)
    {
        if (_e is null || FileArt.Draw(d, _e, new Rect(0, 0, ActualWidth, ActualHeight), false)) return;
        var f = new FormattedText(Kinds.GlyphOf(_e), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Icons, ActualWidth * 0.8, (Brush)Application.Current.Resources["c." + Kinds.Kind(_e)], VisualTreeHelper.GetDpi(this).PixelsPerDip); d.DrawText(f, new Point((ActualWidth - f.Width) / 2, (ActualHeight - f.Height) / 2));
    }
}
