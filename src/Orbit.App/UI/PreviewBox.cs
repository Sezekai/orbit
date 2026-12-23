using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Orbit.App.Platform;
using Orbit.Core;

namespace Orbit.App.UI;

/// <summary>Shows what's in a file: a picture, a video, the start of a text, or its icon and details.</summary>
public sealed class PreviewBox : Grid
{
    private readonly Image _img = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; private readonly TextBox _text = new() { IsReadOnly = true, Height = double.NaN, VerticalContentAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap, BorderThickness = new(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(10) };
    private readonly StackPanel _none; private readonly TextBlock _glyph = Ui.Glyph("", 56), _note = Ui.Text("", "faint", small: true, wrap: true); private MediaElement? _video; private Button? _play; private int _n;
    public PreviewBox() { _text.FontFamily = Themes.Mono; _note.TextAlignment = TextAlignment.Center; _none = Ui.Col(_glyph, _note.M(0, 10)); _none.VerticalAlignment = VerticalAlignment.Center; _none.HorizontalAlignment = HorizontalAlignment.Center; _none.MaxWidth = 260; Children.Add(_img); Children.Add(_text); Children.Add(_none); RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality); Unloaded += (_, _) => Stop(); }
    public void Stop() { _n++; if (_video is { } v) { try { v.Stop(); v.Close(); } catch { } Children.Remove(v); _video = null; } if (_play is { } p) { Children.Remove(p); _play = null; } }
    private void Only(UIElement? e) { foreach (var x in new UIElement[] { _img, _text, _none }) x.Visibility = x == e ? Visibility.Visible : Visibility.Collapsed; }

    public async void Show(Entry? e, int max, bool play)
    {
        Stop(); int n = _n; _img.Source = null; if (e is null) { Only(null); return; }
        string kind = Kinds.Kind(e); _glyph.Text = Kinds.GlyphOf(e); _glyph.Res(TextBlock.ForegroundProperty, "c." + kind); _note.Text = ""; Only(_none);
        try
        {
            if (kind == "picture")
            {
                if (PathX.IsUsb(e.Path) && Engine.I.Busy) { _note.Text = "The phone is busy with a transfer."; return; }
                if (e.Size > 150 << 20) { _note.Text = "This picture is too big to preview."; return; }
                var b = await Task.Run(() => { if (PathX.IsLocal(e.Path)) return Load(File.ReadAllBytes(e.Path), max) ?? Thumbs.FromWindows(e.Path, Math.Min(max, 1024)); using var s = Fs.For(e.Path).OpenRead(e.Path); using var m = new MemoryStream(); s.CopyTo(m); return Load(m.ToArray(), max); });
                if (n != _n) return; if (b is null) { _note.Text = "This picture can't be shown. It may be damaged, or Windows may not know the format."; return; } _img.Source = b; Only(_img);
            }
            else if (kind == "video" || kind == "audio")
            {
                if (PathX.IsUsb(e.Path)) { _note.Text = "Copy it to the PC to play it."; return; }
                if (kind == "video" && PathX.IsLocal(e.Path)) { var t = await Task.Run(() => Thumbs.FromWindows(e.Path, 512)); if (n != _n) return; if (t is not null) { _img.Source = t; Only(_img); } }
                if (play) Play(e); else { _play = Ui.Icon("\uE768", () => Play(e), "Play"); _play.Width = _play.Height = 44; _play.Style = null; _play.Res(Control.FontFamilyProperty, "f.icon"); _play.FontSize = 18; _play.HorizontalAlignment = HorizontalAlignment.Center; _play.VerticalAlignment = kind == "audio" ? VerticalAlignment.Bottom : VerticalAlignment.Center; Children.Add(_play); }
            }
            else if (!e.IsDir && e.Size is > 0 and < 5 << 20 && "txt md json xml yml yaml ini cfg log csv html htm css js ts cs py bat ps1 cmd srt ass lrc".Split(' ').Contains(e.Ext))
            {
                string t = await Task.Run(() => { using var s = Fs.For(e.Path).OpenRead(e.Path); var b = new byte[100_000]; int k = s.ReadAtLeast(b, b.Length, false); return new StreamReader(new MemoryStream(b, 0, k)).ReadToEnd(); }); if (n != _n) return; _text.Text = t; Only(_text);
            }
        }
        catch (Exception x) { if (n == _n) { Only(_none); _note.Text = Reasons.Explain(x, e.Path).Text; } }
    }
    private static BitmapSource? Load(byte[] d, int max)
    {
        try
        {
            using var m = new MemoryStream(d); var dec = BitmapDecoder.Create(m, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None); var f = dec.Frames[0]; int w = f.PixelWidth, h = f.PixelHeight, turn = 0;
            try { if (f.Metadata is BitmapMetadata md && md.GetQuery("System.Photo.Orientation") is ushort o) turn = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 }; } catch { }
            m.Position = 0; var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; if (Math.Max(w, h) > max) { if (w >= h) b.DecodePixelWidth = max; else b.DecodePixelHeight = max; } b.StreamSource = m; b.EndInit(); b.Freeze();
            if (turn == 0) return b; var t = new TransformedBitmap(b, new RotateTransform(turn)); t.Freeze(); return t;
        }
        catch { return null; }
    }
    private void Play(Entry e)
    {
        if (_play is { } p) { Children.Remove(p); _play = null; }
        var v = _video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Source = PathX.IsWifi(e.Path) ? new Uri(((Phone.WifiFs)Fs.Wifi!).Url(e.Path)) : new Uri(e.Path), Volume = 0.6 }; bool on = true;
        v.MediaFailed += (_, x) => { if (_video != v) return; Stop(); Only(_none); _note.Text = "Windows can't play this kind of video here. Press Enter to open it in your player."; }; v.MediaOpened += (_, _) => { if (v.HasVideo) Only(null); }; v.MediaEnded += (_, _) => { v.Position = TimeSpan.Zero; v.Pause(); on = false; };
        v.MouseLeftButtonUp += (_, _) => { if (on) v.Pause(); else v.Play(); on = !on; }; Children.Add(v); v.Play();
    }
}
