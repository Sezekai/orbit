using System.IO;
using System.Windows;
using Orbit.App.Phone;
using Orbit.App.Platform;
using Orbit.App.UI;
using Orbit.Core;
using Sezekai.Updates;

namespace Orbit.App;

public partial class App : Application
{
    public static bool SelfTest { get; private set; }
    /// <summary>Whether Orbit was closed properly last time.</summary>
    public static bool Crashed { get; private set; }
    public static LayoutSpec? StartLayout { get; set; }
    public static Action? InstallOnQuit { get; set; }
    public static PhoneServer Server { get; } = new();
    public static string Version { get; } = typeof(App).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "dev";
    private static string Flag => AppPaths.File_("running.flag");
    private static Mutex? _only; private static EventWaitHandle? _show, _quit;
    private static System.Windows.Forms.NotifyIcon? _tray; private static bool _hinted;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e); ShutdownMode = ShutdownMode.OnExplicitShutdown; var a = e.Args.ToHashSet();
        if (a.Contains("--selftest-update-done")) { Directory.CreateDirectory(AppPaths.Logs); File.WriteAllText(Path.Combine(AppPaths.Logs, "update-selftest.txt"), "UPDATED " + Version); Shutdown(0); return; }
        if (a.Contains("--selftest-update")) { UpdateTest(); return; }
        SelfTest = a.Contains("--selftest");
        if (!SelfTest && !Only(a.Contains("--quit"))) { Shutdown(0); return; }
        Log.Start(); Log.Info($"Orbit {Version}. Settings are in {AppPaths.Data}");
        DispatcherUnhandledException += (_, x) => { Log.Crash(x.Exception, "working in the window"); Log.Error("Something went wrong in Orbit: " + x.Exception.Message); x.Handled = true; if (SelfTest) { Console.Error.WriteLine(x.Exception); UI.SelfTest.Failed(x.Exception); } };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Crash(x.ExceptionObject as Exception, "working in the background"); TaskScheduler.UnobservedTaskException += (_, x) => x.SetObserved();
        Settings.Load(); Themes.Load(); Phones.Load(); if (!SelfTest) { Crashed = File.Exists(Flag); try { Directory.CreateDirectory(AppPaths.Data); File.WriteAllText(Flag, DateTime.Now.ToString("o")); } catch { } }
        Wire(); var w = new MainWindow(); MainWindow = w; w.Closed += (_, _) => { CleanUp(); Shutdown(0); };
        bool hidden = a.Contains("--background") && Settings.I.Background; if (hidden) { w.ShowActivated = false; w.WindowState = WindowState.Minimized; w.Show(); w.Hide(); w.WindowState = Settings.I.Maximised ? WindowState.Maximized : WindowState.Normal; } else w.Show();
        if (SelfTest) { _ = new SelfTest(w).Run(); return; }
        if (Settings.I.Background) Tray(true); if (Settings.I.PhoneOn) _ = Server.Start(Settings.I.PhonePort); Task.Run(History.Tidy);
    }

    private static void Wire()
    {
        Fs.Usb = new UsbFs(); Fs.Wifi = new WifiFs(); var en = Engine.I; en.Recycle = RecycleBin.Send; en.HasRecycleBin = RecycleBin.Has; Reasons.WhoHasItOpen = Locks.Who; en.KeepAwake = on => Awake.Set(on && Settings.I.KeepAwake);
        var known = Shell.KnownFolders().Select(k => k.path).Append(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).ToList(); en.Protected = p => known.Any(k => PathX.Same(k, p));
    }

    /// <summary>One Orbit at a time: starting it again brings the open one forward, and --quit asks it to close.</summary>
    private static bool Only(bool quit)
    {
        string id = "Local\\Orbit." + Environment.UserName.Replace('\\', '_'); _only = new Mutex(false, id); bool mine; try { mine = _only.WaitOne(0); } catch (AbandonedMutexException) { mine = true; }
        _show = new(false, EventResetMode.AutoReset, id + ".show"); _quit = new(false, EventResetMode.AutoReset, id + ".quit"); if (quit) { if (!mine) _quit.Set(); return false; } if (!mine) { _show.Set(); return false; }
        new Thread(() => { while (true) { int i = WaitHandle.WaitAny(new WaitHandle[] { _show, _quit }); Current?.Dispatcher.BeginInvoke(() => { if (Current.MainWindow is not MainWindow w) return; if (i == 0) Front(); else { w.Quitting = true; w.Close(); } }); } }) { IsBackground = true, Name = "Orbit: another start" }.Start(); return true;
    }
    public static void Front() { if (Current.MainWindow is not { } w) return; w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = Settings.I.Maximised ? WindowState.Maximized : WindowState.Normal; w.Activate(); w.Topmost = true; w.Topmost = false; }

    private static bool _cleaned;
    public static void CleanUp() { if (_cleaned || SelfTest) return; _cleaned = true; Settings.I.SaveNow(); Themes.SaveStore(); _ = Server.Stop(); if (_tray is { } t) { t.Visible = false; t.Dispose(); } try { File.Delete(Flag); } catch { } InstallOnTheWayOut(); }
    /// <summary>"When I quit": nobody is there to see a message any more, so an error goes in the log.</summary>
    public static void InstallOnTheWayOut() { try { InstallOnQuit?.Invoke(); } catch (Exception e) { Log.Error("The update couldn't be installed: " + e.Message); } }
    public static void Restart() { CleanUp(); try { _only?.ReleaseMutex(); } catch { } _only?.Dispose(); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose(); Current.Shutdown(0); }

    // ---- the icon beside the clock ----
    public static void Tray(bool on)
    {
        if (!on) { if (_tray is { } t) { t.Visible = false; t.Dispose(); _tray = null; } return; } if (_tray is not null) return;
        using var s = GetResourceStream(new Uri("pack://application:,,,/Assets/orbit.ico"))!.Stream; var m = new System.Windows.Forms.ContextMenuStrip(); m.Items.Add("Open Orbit", null, (_, _) => Front()); m.Items.Add("Quit", null, (_, _) => { Front(); (Current.MainWindow as MainWindow)?.Quit(); }); _tray = new() { Icon = new System.Drawing.Icon(s), Text = "Orbit", Visible = true, ContextMenuStrip = m }; _tray.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) Front(); };
    }
    public static void TrayHint() { Tray(true); if (_hinted) return; _hinted = true; Notify("Orbit is still running", "It's beside the clock. Right-click it to quit."); }
    public static void Notify(string title, string text) { bool temp = _tray is null; Tray(true); _tray!.ShowBalloonTip(5000, title, text, System.Windows.Forms.ToolTipIcon.None); if (temp && !Settings.I.Background) Task.Delay(8000).ContinueWith(_ => Current?.Dispatcher.BeginInvoke(() => { if (!Settings.I.Background) Tray(false); })); }

    /// <summary>The build's check that Orbit can really update itself.</summary>
    private async void UpdateTest()
    {
        Log.Start(); int code = 4; try { var u = new AppUpdater(new UpdateConfig("Orbit", "Sezekai/orbit", Environment.GetEnvironmentVariable("ORBIT_PRETEND_VERSION") ?? "0.0.1", Log.Info, "-windows.zip", Environment.GetEnvironmentVariable("ORBIT_UPDATE_API"))); code = 2; var r = await u.CheckAsync(); if (r.Newer) { code = 3; await u.DownloadAsync(r, null, default); code = 4; u.Install(true, "--selftest-update-done"); code = 0; } } catch (Exception e) { Log.Error(e.ToString()); } Shutdown(code);
    }
}
