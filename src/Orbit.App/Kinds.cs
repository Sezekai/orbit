using System.Windows.Media;
using Orbit.Core;

namespace Orbit.App;

/// <summary>What sort of file something is: its name for the Type column, its icon and its colour.</summary>
public static class Kinds
{
    private static readonly Dictionary<string, string> Of = new();
    private static readonly Dictionary<string, string> Named = new()
    {
        ["jpg"] = "JPEG picture", ["jpeg"] = "JPEG picture", ["png"] = "PNG picture", ["gif"] = "GIF", ["webp"] = "WebP picture", ["mp4"] = "MP4 video", ["mkv"] = "MKV video", ["webm"] = "WebM video", ["mov"] = "MOV video",
        ["mp3"] = "MP3 music", ["flac"] = "FLAC music", ["pdf"] = "PDF", ["txt"] = "Text", ["zip"] = "ZIP archive", ["rar"] = "RAR archive", ["7z"] = "7-Zip archive", ["cbz"] = "Comic (CBZ)", ["cbr"] = "Comic (CBR)", ["epub"] = "E-book", ["exe"] = "Program", ["lnk"] = "Shortcut",
        ["docx"] = "Word document", ["xlsx"] = "Excel workbook", ["pptx"] = "PowerPoint", ["cb7"] = "Comic (CB7)", ["rtf"] = "Rich text", ["md"] = "Markdown", ["csv"] = "CSV table", ["doc"] = "Word document", ["xls"] = "Excel workbook", ["ppt"] = "PowerPoint", ["psd"] = "Photoshop picture",
    };
    static Kinds()
    {
        void A(string kind, string exts) { foreach (var e in exts.Split(' ')) Of[e] = kind; }
        A("picture", "jpg jpeg jfif png gif bmp webp avif heic heif tif tiff ico svg psd jxl dng cr2 nef arw kra clip xcf"); A("video", "mp4 m4v mkv webm mov avi wmv flv mpg mpeg 3gp m2ts");
        A("audio", "mp3 flac wav ogg opus m4a aac wma aiff mid"); A("document", "txt md pdf doc docx xls xlsx ppt pptx odt ods csv rtf epub docm dotx xlsm pptm ppsx odp srt ass json xml yml yaml html htm log ini cfg");
        A("archive", "zip rar 7z tar gz xz bz2 cbz cbr cb7 cbt iso"); A("program", "exe msi bat cmd ps1 apk dll sys lnk url jar");
    }
    public static string Kind(Entry e) => e.IsDir ? "folder" : Of.TryGetValue(e.Ext, out var k) ? k : "other";
    public static string Type(Entry e) => e.IsDir ? "Folder" : Named.TryGetValue(e.Ext, out var n) ? n : e.Ext.Length == 0 ? "File" : e.Ext.ToUpperInvariant() + " file";
    public static string Glyph(string kind) => kind switch { "folder" => "\uE8B7", "picture" => "\uE91B", "video" => "\uE714", "audio" => "\uE8D6", "document" => "\uE8A5", "archive" => "\uF012", "program" => "\uECAA", "drive" => "\uEDA2", "phone" => "\uE8EA", _ => "\uE7C3" };
    public static string GlyphOf(Entry e) => PathX.Parent(e.Path) == PathX.ThisPc ? Glyph(PathX.IsRemote(e.Path) ? "phone" : "drive") : e.IsDir ? "\uE8D5" : Glyph(Kind(e));
}
