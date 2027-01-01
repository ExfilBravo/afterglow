using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow;

public partial class App : Application
{
    Mutex? _single;
    EventWaitHandle? _show, _quit;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // --quit: closes a running copy properly, so the keyboard gets its own lighting back.
        if (e.Args.Contains("--quit"))
        {
            if (EventWaitHandle.TryOpenExisting(@"Local\Afterglow.Quit", out var q)) using (q) q.Set();
            Shutdown();
            return;
        }
        // --shot <file>: draws the window to a picture with made-up devices, without touching lights or settings.
        int shot = Array.IndexOf(e.Args, "--shot");
        if (shot >= 0) { Shoot(e.Args[shot + 1], e.Args, shot); return; }

        _show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Afterglow.Show");
        _single = new Mutex(true, @"Local\Afterglow.Single", out bool first);
        if (!first) { _show.Set(); Shutdown(); return; }

        AppDomain.CurrentDomain.UnhandledException += (_, x) => { if (x.ExceptionObject is Exception why) global::Afterglow.MainWindow.NoteCrash(why); };
        var settings = Settings.Load();
        Theme.Use(settings.Theme);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (settings.Theme == ThemeChoice.Windows) Theme.Use(settings.Theme); });
        KeychronBoard.Memory = settings.Away;
        var engine = new Engine(settings.For, Engine.Hardware(() => settings.OpenRgb));
        var w = new MainWindow(settings, engine);
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(w.Reveal), null, -1, false);
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Afterglow.Quit");
        ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => Dispatcher.BeginInvoke(w.Exit), null, -1, true);
        if (!e.Args.Contains("--tray")) w.Reveal();
    }

    void Shoot(string file, string[] e, int shot)
    {
        Theme.Use(e.Contains("--light") ? ThemeChoice.Light : ThemeChoice.Dark);
        global::Afterglow.MainWindow.DemoAsus = e.Contains("--asus");
        var s = new Settings { Scene = Scene.Default with { Effect = Enum.Parse<Effect>(e.ElementAtOrDefault(shot + 2) ?? "Rainbow") } };
        // --rig <file> --only <names>: devices described in one of the tests' OpenRGB files. --on: switched on.
        string? After(string name) => Array.IndexOf(e, name) is >= 0 and var at ? e.ElementAtOrDefault(at + 1) : null;
        if (After("--case") is { } look0) s.Case = Enum.Parse<CaseStyle>(look0);
        if (After("--fans") is { } count0) s.FrontFans = int.Parse(count0);
        s.NewestVersion = After("--newest");
        s.Away.On = e.Contains("--away");
        if (e.Contains("--liquid")) s.LiquidCooler = true;
        if (e.Contains("--on") && After("--rig") is { } rig0) foreach (var z in OpenRgb.Saved(File.ReadAllBytes(rig0), 5)) s.For(z).On = true;
        var w = new MainWindow(s, new Engine(s.For, ("demo", () => new Demo(After("--rig"), After("--only")))), demo: true)
        { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
        if (e.Contains("--cpu"))
        {
            // How much of one core the open window takes with this effect, over 8 seconds.
            w.Show();
            if (Array.IndexOf(e, "--look") is >= 0 and var l) w.DemoLook(e[l + 1]);
            var begin = TimeSpan.Zero;
            var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            clock.Tick += (_, _) =>
            {
                var used = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
                if (begin == TimeSpan.Zero) { begin = used; clock.Interval = TimeSpan.FromSeconds(8); return; }
                clock.Stop(); File.WriteAllText(file, $"{(used - begin).TotalSeconds / 8:P0}"); Shutdown();
            };
            clock.Start();
            return;
        }
        if (e.Contains("--check"))
        {
            w.Show();
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            wait.Tick += (_, _) => { wait.Stop(); var bad = w.SelfCheck(); File.WriteAllLines(file, bad.Count == 0 ? ["all passed"] : bad); Shutdown(bad.Count); };
            wait.Start();
            return;
        }
        if (e.Contains("--small")) (w.Width, w.Height) = (w.MinWidth, w.MinHeight);
        w.Show();
        if (After("--look") is { } look) w.DemoLook(look);
        var asked = After("--ask") is { } ask ? w.DemoAsk(ask, After("--then")) : Task.CompletedTask;
        if (e.Contains("--lights")) { if (After("--rig") != null) w.OpenTab(1); else w.Pick("aura-1"); }
        if (e.Contains("--guide")) w.DemoGuide(false);
        if (e.Contains("--matched")) w.DemoGuide(true);
        if (e.Contains("--settings")) w.OpenTab(3);
        if (e.Contains("--away")) w.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => w.AwayCard.BringIntoView());
        if (After("--report") is { } said) w.DemoReport(said);
        if (e.Contains("--sensors")) { w.OpenTab(2); w.DemoReadings(); }
        if (e.Contains("--sensors-off")) { w.OpenTab(2); w.DemoSensorsOff(); }
        if (e.Contains("--test-card")) { var c = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(0.7) }; c.Tick += (_, _) => { c.Stop(); w.DemoTest(); }; c.Start(); }
        if (e.Contains("--number")) { var c = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(0.7) }; c.Tick += (_, _) => { c.Stop(); w.DemoNumber("60"); }; c.Start(); }
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        t.Tick += (_, _) =>
        {
            if (!asked.IsCompleted) return;
            var root = (FrameworkElement)w.Content;
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            var bg = new DrawingVisual();
            using (var dc = bg.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Theme.Get("Ground")), null, new Rect(root.RenderSize));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(root.RenderSize));
            }
            bmp.Render(bg);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
            using (var f = File.Create(file)) png.Save(f);
            Shutdown();
        };
        t.Start();
    }

    sealed class Demo(string? file, string? only) : ILightDevice
    {
        public IReadOnlyList<Zone> Zones { get; } = file != null ? [.. OpenRgb.Saved(File.ReadAllBytes(file), 5).Where(z => only == null || only.Split(',').Any(o => z.DeviceName!.Contains(o)))] :
        [
            .. Enumerable.Range(1, 3).Select(i => new Zone($"aura-{i}", $"Board header {i}", "Motherboard", 60, 120)),
            .. Enumerable.Range(1, 3).Select(i => new Zone($"ibp-{i}", $"Hub port {i}", "iBUYPOWER hub", 60, 200)),
            new Zone("keychron", "Keychron keyboard", "97 keys, on its cable", 97, 97) { Fixed = true, CanDim = false, What = Thing.Keyboard, Caps = KeyLayout.Keys, Points = [.. KeyLayout.Keys.Select(k => ((k.X + k.W / 2) / KeyLayout.Width, (k.Y + k.H / 2) / KeyLayout.Height))] },
            .. Enumerable.Range(1, 2).Select(i => new Zone($"ram-{i}", $"RAM stick {i}", "Memory", 8, 8) { Fixed = true, What = Thing.Ram }),
        ];
        public int MinFrameMs => 50;
        public void Send(Zone z, Rgb[] l) { }
        public void Dispose() { }
    }
}
