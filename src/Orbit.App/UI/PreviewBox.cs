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
    private Image _img = Layer(), _old = Layer(); private static Image Layer() { var i = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i; }
    private readonly TextBox _text = new() { IsReadOnly = true, Height = double.NaN, VerticalContentAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap, BorderThickness = new(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(10) };
    private readonly FileMark _mark = new(null, 96); private readonly StackPanel _none; private readonly TextBlock _note = Ui.Text("", "faint", small: true, wrap: true); private MediaElement? _video; private Button? _play; private int _n;
    /// <summary>The box is made to fit what's in it, so pictures fill it.</summary>
    public bool Fill { set => _img.StretchDirection = _old.StretchDirection = value ? StretchDirection.Both : StretchDirection.DownOnly; }
    /// <summary>How much room what's shown would like.</summary>
    public event Action<double, double>? Sized; public event Action<int, int>? Resolution;
    private void Say(int w, int h) { double k = 1 / VisualTreeHelper.GetDpi(this).PixelsPerDip; Sized?.Invoke(w * k, h * k); Resolution?.Invoke(w, h); }
    public PreviewBox() { _text.FontFamily = Themes.Mono; _note.TextAlignment = TextAlignment.Center; _none = Ui.Col(_mark, _note.M(0, 10)); _none.VerticalAlignment = VerticalAlignment.Center; _none.HorizontalAlignment = HorizontalAlignment.Center; _none.MaxWidth = 260; Children.Add(_old); Children.Add(_img); Children.Add(_text); Children.Add(_none); Unloaded += (_, _) => Stop(); }
    public void Stop() { _n++; if (_video is { } v) { try { v.Stop(); v.Close(); } catch { } Children.Remove(v); _video = null; } if (_play is { } p) { Children.Remove(p); _play = null; } }
    private void Only(UIElement? e) { foreach (var x in new UIElement[] { _img, _text, _none }) x.Visibility = x == e ? Visibility.Visible : Visibility.Collapsed; if (e != _img) { _shown = null; _img.Source = null; Gone(_old); } }

    // ---- one picture fading into the next ----
    public static readonly Duration Fade = new(TimeSpan.FromMilliseconds(150)); public static readonly System.Windows.Media.Animation.IEasingFunction Ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
    /// <summary>Off when Windows is set to show no animations.</summary>
    public static bool Moves => SystemParameters.ClientAreaAnimation;
    private string? _shown;
    private static void Gone(Image i) { i.BeginAnimation(OpacityProperty, null); i.Source = null; i.Visibility = Visibility.Collapsed; }
    /// <summary>The one before stays until this one can be seen, then fades out under it. A sharper copy of the same file just takes its place.</summary>
    private void Picture(string path, ImageSource s)
    {
        if (_shown == path && _img.Source is not null) { _img.Source = s; Only(_img); return; }
        bool from = _shown is not null && _img.Visibility == Visibility.Visible && _img.Source is not null; Gone(_old); if (from) { (_img, _old) = (_old, _img); SetZIndex(_old, 0); SetZIndex(_img, 1); }
        _img.BeginAnimation(OpacityProperty, null); _img.Opacity = 1; _img.Source = s; _shown = path; Only(_img); if (!from || !Moves) { Gone(_old); return; }
        var o = _old; o.Visibility = Visibility.Visible; var leaving = o.Source; _img.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Fade) { EasingFunction = Ease }); var a = new System.Windows.Media.Animation.DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(190))) { BeginTime = TimeSpan.FromMilliseconds(40) }; a.Completed += (_, _) => { if (ReferenceEquals(o, _old) && ReferenceEquals(o.Source, leaving)) Gone(o); }; o.BeginAnimation(OpacityProperty, a);
    }

    // ---- the ones beside it are read ahead, so going to them is instant ----
    private sealed record Ready(BitmapSource? Pic, int W, int H); private readonly Dictionary<string, (Task<Ready> task, long turn)> _ready = new(); private long _turn; private static readonly SemaphoreSlim Two = new(2);
    private static string Key(Entry e, int max) => $"{e.Path}|{e.Modified.Ticks}|{e.Size}|{max}";
    private static bool Shows(Entry e) => !e.IsDir && (Kinds.Kind(e) == "picture" || PathX.IsLocal(e.Path) && Papers.Previews(e.Ext));
    private Task<Ready> Read(Entry e, int max)
    {
        string k = Key(e, max); if (_ready.TryGetValue(k, out var had) && !had.task.IsFaulted) { _ready[k] = (had.task, ++_turn); return had.task; }
        var t = Task.Run(async () => { await Two.WaitAsync(); try { return Load(e, max); } finally { Two.Release(); } }); _ready[k] = (t, ++_turn); while (_ready.Count > 7) _ready.Remove(_ready.MinBy(x => x.Value.turn).Key); return t;
    }
    private static Ready Load(Entry e, int max)
    {
        if (Kinds.Kind(e) != "picture") { var p = Papers.Make(e.Path, e.Ext, Math.Min(max, 1800)); return new(p, p?.PixelWidth ?? 0, p?.PixelHeight ?? 0); }
        if (PathX.IsLocal(e.Path)) { var (w, h) = Dims(e.Path); var b = Load(File.ReadAllBytes(e.Path), max) ?? Thumbs.FromWindows(e.Path, Math.Min(max, 1024)); return new(b, w > 0 ? w : b?.PixelWidth ?? 0, h > 0 ? h : b?.PixelHeight ?? 0); }
        using var s = Fs.For(e.Path).OpenRead(e.Path); using var m = new MemoryStream(); s.CopyTo(m); var r = Load(m.ToArray(), max); return new(r, r?.PixelWidth ?? 0, r?.PixelHeight ?? 0);
    }
    /// <summary>Reads these in the background once the one being shown is there. Only files on this PC.</summary>
    public async void Soon(IEnumerable<Entry?> next, int max)
    {
        int n = _n; var l = next.Where(e => e is not null && PathX.IsLocal(e.Path) && Shows(e) && e.Size < 60 << 20).Select(e => e!).Distinct().ToList(); await Task.Delay(120); if (n != _n) return; foreach (var e in l) { try { await Read(e, max); } catch { } if (n != _n) return; }
    }

    public async void Show(Entry? e, int max, bool play)
    {
        Stop(); int n = _n; if (e is null) { Only(null); return; }
        string kind = Kinds.Kind(e); _mark.Of = e; _note.Text = ""; bool video = kind == "video", pic = Shows(e); if (!pic && !video) { Only(_none); bool text = !e.IsDir && Texts.Contains(e.Ext) && e.Size > 0; Sized?.Invoke(text ? 700 : 420, text ? 460 : 220); }
        // the thumbnail stands in until the real picture is read; without one, the picture before stays until then
        (Task<Ready> task, long turn) had = default; bool ready = pic && _ready.TryGetValue(Key(e, max), out had) && had.task.IsCompletedSuccessfully && had.task.Result.Pic is not null; if (pic || video) { var small = ready ? null : Thumbs.Peek(e, 512, out _); if (small is not null) { double k = 1600 / Math.Max(small.Width, small.Height); if (kind != "picture" && !video && small.Width >= 90 && Thumbs.ShapeOf(e) is { Most: int.MaxValue }) Sized?.Invoke(small.Width * k, small.Height * k); Picture(e.Path, small); } else if (!ready && _shown is null) Only(_none); }
        try
        {
            if (pic)
            {
                if (PathX.IsUsb(e.Path) && Engine.I.Busy) { Only(_none); _note.Text = "The phone is busy with a transfer."; return; }
                if (kind == "picture" && e.Size > 150 << 20) { Only(_none); _note.Text = "This picture is too big to preview."; return; }
                if (!ready && kind == "picture" && PathX.IsLocal(e.Path)) { var (pw, ph) = await Task.Run(() => Dims(e.Path)); if (n != _n) return; if (pw > 0) Say(pw, ph); }
                if (!ready) { await Task.Delay(45); if (n != _n) return; } // holding an arrow key goes past files without reading each one
                var b = ready ? had.task!.Result : await Read(e, max); if (n != _n) return;
                if (b.Pic is null) { Only(_none); Sized?.Invoke(420, 220); if (kind == "picture") _note.Text = "This picture can't be shown. It may be damaged, or Windows may not know the format."; return; }
                if (kind == "picture") Say(b.W, b.H); else Sized?.Invoke(b.W, b.H); Picture(e.Path, b.Pic);
            }
            else if (kind == "video" || kind == "audio")
            {
                if (PathX.IsUsb(e.Path)) { _note.Text = "Copy it to the PC to play it."; return; }
                if (kind == "video" && !PathX.IsLocal(e.Path) && _shown != e.Path) Only(_none); if (kind == "video" && PathX.IsLocal(e.Path)) { var t = await Task.Run(() => Thumbs.FromWindows(e.Path, 512)); if (n != _n) return; if (t is null && _shown != e.Path) Only(_none); if (t is not null) { Picture(e.Path, t); double k = 1280.0 / Math.Max(t.PixelWidth, t.PixelHeight); Sized?.Invoke(t.PixelWidth * k, t.PixelHeight * k); } }
                if (play) Play(e); else { _play = Ui.Icon("\uE768", () => Play(e), "Play"); _play.Width = _play.Height = 44; _play.Style = null; _play.Res(Control.FontFamilyProperty, "f.icon"); _play.FontSize = 18; _play.HorizontalAlignment = HorizontalAlignment.Center; _play.VerticalAlignment = kind == "audio" ? VerticalAlignment.Bottom : VerticalAlignment.Center; Children.Add(_play); }
            }
            else if (!e.IsDir && e.Size is > 0 and < 5 << 20 && Texts.Contains(e.Ext))
            {
                string t = await Task.Run(() => { using var s = Fs.For(e.Path).OpenRead(e.Path); var b = new byte[100_000]; int k = s.ReadAtLeast(b, b.Length, false); return new StreamReader(new MemoryStream(b, 0, k)).ReadToEnd(); }); if (n != _n) return; _text.Text = t; Only(_text);
            }
        }
        catch (Exception x) { if (n == _n) { Only(_none); _note.Text = Reasons.Explain(x, e.Path).Text; } }
    }
    private static readonly HashSet<string> Texts = new("txt md json xml yml yaml ini cfg log csv html htm css js ts cs py bat ps1 cmd srt ass lrc".Split(' '));
    private static int Turned(BitmapFrame f) { try { if (f.Metadata is BitmapMetadata md && md.GetQuery("System.Photo.Orientation") is ushort o) return o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 }; } catch { } return 0; }
    /// <summary>Only the start of the file is read, so this is quick even for a huge picture.</summary>
    private static (int w, int h) Dims(string path) { try { using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]; return Turned(f) is 90 or 270 ? (f.PixelHeight, f.PixelWidth) : (f.PixelWidth, f.PixelHeight); } catch { return (0, 0); } }
    private static BitmapSource? Load(byte[] d, int max)
    {
        try
        {
            using var m = new MemoryStream(d); var dec = BitmapDecoder.Create(m, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None); var f = dec.Frames[0]; int w = f.PixelWidth, h = f.PixelHeight, turn = Turned(f);
            m.Position = 0; var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; if (Math.Max(w, h) > max) { if (w >= h) b.DecodePixelWidth = max; else b.DecodePixelHeight = max; } b.StreamSource = m; b.EndInit(); b.Freeze();
            if (turn == 0) return b; var t = new TransformedBitmap(b, new RotateTransform(turn)); t.Freeze(); return t;
        }
        catch { return null; }
    }
    private void Play(Entry e)
    {
        if (_play is { } p) { Children.Remove(p); _play = null; }
        var v = _video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Source = PathX.IsWifi(e.Path) ? new Uri(((Phone.WifiFs)Fs.Wifi!).Url(e.Path)) : new Uri(e.Path), Volume = 0.6 }; bool on = true;
        v.MediaFailed += (_, x) => { if (_video != v) return; Stop(); Only(_none); _note.Text = "Windows can't play this kind of video here. Press Enter to open it in your player."; }; v.MediaOpened += (_, _) => { if (v.HasVideo) { _none.Visibility = Visibility.Collapsed; Say(v.NaturalVideoWidth, v.NaturalVideoHeight); } }; v.MediaEnded += (_, _) => { v.Position = TimeSpan.Zero; v.Pause(); on = false; };
        v.MouseLeftButtonUp += (_, _) => { if (on) v.Pause(); else v.Play(); on = !on; }; SetZIndex(v, 2); Children.Add(v); v.Play();
    }
}
