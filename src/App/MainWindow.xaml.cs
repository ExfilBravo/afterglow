using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Afterglow.Core;
using Microsoft.Win32;
using Fx = Afterglow.Core.Effect;
using Forms = System.Windows.Forms;

namespace Afterglow;

public partial class MainWindow : Window
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly Settings _s;
    readonly Engine _engine;
    readonly bool _demo;
    readonly Forms.NotifyIcon? _tray;
    readonly DispatcherTimer _frame = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(600) };
    readonly DispatcherTimer _asus = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly List<(Fx Effect, WriteableBitmap Sample)> _samples = [];
    readonly ToggleButton[] _tabs;
    int _tick;
    internal static bool DemoAsus;
    double _hue, _sat;
    readonly DispatcherTimer _play = new() { Interval = TimeSpan.FromMilliseconds(250) };
    /// <summary>The ports being matched to parts, and which one is blinking. Null when the guide is closed.</summary>
    List<Zone>? _guide;
    int _guideAt;
    readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromSeconds(2.4) };
    readonly LookMaker _maker = new();
    CancellationTokenSource? _making;
    Zone? _testing;
    Button? _testButton;
    bool _loading, _quitting, _asusBusy, _second;

    public MainWindow(Settings settings, Engine engine, bool demo = false)
    {
        InitializeComponent();
        Height = Math.Clamp(SystemParameters.WorkArea.Height - 16, MinHeight, Height);
        (_s, _engine, _demo) = (settings, engine, demo);

        foreach (var (e, name) in new[] { (Fx.Solid, "Solid"), (Fx.Breathing, "Breathing"), (Fx.Rainbow, "Rainbow"), (Fx.Cycle, "Colour cycle"), (Fx.Comet, "Comet"), (Fx.Wave, "Wave"), (Fx.Chase, "Chase"), (Fx.Sparkle, "Sparkle"), (Fx.Fire, "Fire"), (Fx.Aurora, "Aurora"), (Fx.Meteors, "Meteors"), (Fx.Wash, "Wash") })
        {
            var sample = new WriteableBitmap(Samples, 1, 96, 96, PixelFormats.Bgr32, null);
            _samples.Add((e, sample));
            var face = new StackPanel();
            face.Children.Add(Bar(sample, 24));
            face.Children.Add(new TextBlock { Text = name, Margin = new(1, 5, 0, 0) });
            var b = new ToggleButton { Content = face, Tag = e, Style = (Style)FindResource("Tile") };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Click += (_, _) => Apply(_s.Scene with { Effect = e });
            Effects.Children.Add(b);
        }
        foreach (var hex in new[] { "FF0000", "FF5A14", "FFC800", "00FF50", "00DCFF", "1E3CFF", "A028FF", "FFFFFF" })
        {
            Rgb.TryParse(hex, out var c);
            var b = new Button { Padding = new(0), Height = 34, BorderThickness = new(0), Background = Brushes.Transparent, ToolTip = "#" + hex, Content = Spot(c, 18) };
            System.Windows.Automation.AutomationProperties.SetName(b, "Colour #" + hex);
            b.Click += (_, _) => SetColor(c);
            Swatches.Children.Add(b);
        }
        Field.MouseLeftButtonDown += (_, e) => { Field.CaptureMouse(); Pick(e.GetPosition(Field)); };
        Field.MouseMove += (_, e) => { if (Field.IsMouseCaptured) Pick(e.GetPosition(Field)); };
        Field.MouseLeftButtonUp += (_, _) => Field.ReleaseMouseCapture();
        Field.SizeChanged += (_, _) => PlaceDot();
        Hex.TextChanged += (_, _) => { if (!_loading && Rgb.TryParse(Hex.Text, out var c)) SetColor(c, keepHex: true); };
        Hex.LostFocus += (_, _) => Hex.Text = Current.ToString();
        Around.Click += (_, _) => Apply(_s.Scene with { Flow = Flow.Around });
        Through.Click += (_, _) => Apply(_s.Scene with { Flow = Flow.Through });
        First.Click += (_, _) => { _second = false; Apply(_s.Scene); };
        Second.Click += (_, _) => { _second = true; Apply(_s.Scene); };
        TestLed.ValueChanged += (_, _) => ShowTest();
        TestBack.Click += (_, _) => { _play.Stop(); TestLed.Value--; ShowTest(); };
        TestNext.Click += (_, _) => { _play.Stop(); TestLed.Value++; ShowTest(); };
        TestPlay.Click += (_, _) => { _play.IsEnabled = !_play.IsEnabled; ShowTest(); };
        TestLast.Click += (_, _) => { if (_testing != null) _s.For(_testing).Leds = (int)TestLed.Value; EndTest(); ShowLights(); Changed(); };
        TestDone.Click += (_, _) => EndTest();
        _play.Tick += (_, _) => TestLed.Value = TestLed.Value >= TestLed.Maximum ? 1 : TestLed.Value + 1;
        Bright.ValueChanged += (_, _) => { if (!_loading) Apply(_s.Scene with { Brightness = Bright.Value / 100 }); };
        Speed.ValueChanged += (_, _) => { if (!_loading) Apply(_s.Scene with { Speed = Speed.Value / 100 }); };
        SavePreset.Click += (_, _) => AddPreset();
        PresetName.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddPreset(); };
        PresetName.TextChanged += (_, _) => SavePreset.IsEnabled = PresetName.Text.Trim() != "";
        SavePreset.IsEnabled = false;
        Wish.TextChanged += (_, _) => ShowWish();
        Wish.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (WishMake.IsEnabled && _making == null) _ = MakeLook(false); } };
        WishMake.Click += (_, _) => { if (_making != null) _making.Cancel(); else _ = MakeLook(false); };
        WishChange.Click += (_, _) => _ = MakeLook(true);
        WishKeep.Click += (_, _) => { if (_s.Scene.Recipe is { } r) SaveLook(r.Name); };

        _loading = true;
        Keep.IsChecked = _s.KeepRunning;
        UseAi.IsEnabled = LookMaker.Installed;
        UseAi.IsChecked = UseAi.IsEnabled && _s.DescribeLooks;
        UseAiText.Text = UseAi.IsEnabled ? "Adds a box to the Look page. The AI runs only on this PC. Looks you've saved keep working with this off." : "The AI isn't installed. To add it, run Afterglow's setup again and tick Offline AI.";
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) Startup.IsChecked = !demo && k?.GetValue("Afterglow") != null;
        _loading = false;
        Keep.Click += (_, _) => { _s.KeepRunning = Keep.IsChecked == true; Changed(); };
        Startup.Click += (_, _) => SetStartup(Startup.IsChecked == true);
        UseAi.Click += (_, _) =>
        {
            _s.DescribeLooks = UseAi.IsChecked == true;
            if (!_s.DescribeLooks) { _making?.Cancel(); _maker.Rest(); }
            ShowWish();
            Changed();
        };
        Quit.Click += (_, _) => Exit();
        Ram.IsChecked = !demo && RamSticks.Enabled;
        Ram.IsEnabled = demo || SmBus.DriverInstalled;
        if (!Ram.IsEnabled) RamText.Text = "This needs the free PawnIO driver, which isn't installed.";
        Ram.Click += async (_, _) => await SwitchRam();
        AsusButton.Click += async (_, _) => await SwitchAsus();
        AsusTake.Click += async (_, _) => await SwitchAsus();
        Power.Click += (_, _) => Apply(_s.Scene with { Effect = Power.IsChecked == true ? _s.Before ?? Fx.Solid : Fx.Off });

        _tabs = [TabLook, TabLights, TabSensors, TabSettings];
        for (int i = 0; i < _tabs.Length; i++) { int at = i; _tabs[i].Click += (_, _) => OpenTab(at); }
        OpenTab(0);
        SetUpSensors();
        SetUpReport();
        SetUpUpdates();
        SetUpAway();
        foreach (var (choice, name) in new[] { (ThemeChoice.Windows, "Automatic"), (ThemeChoice.Light, "Light"), (ThemeChoice.Dark, "Dark") })
        {
            var b = new ToggleButton { Content = name, Tag = choice, Style = (Style)FindResource("Segment"), ToolTip = choice == ThemeChoice.Windows ? "Follows the light or dark setting in Windows" : null };
            b.Click += (_, _) => SetTheme(choice);
            Modes.Children.Add(b);
        }
        Mode.Click += (_, _) => SetTheme(Theme.Dark ? ThemeChoice.Light : ThemeChoice.Dark);
        Theme.Changed += ShowTheme;
        SourceInitialized += (_, _) => Theme.Frame(this);
        ShowTheme();

        Min.Click += (_, _) => WindowState = WindowState.Minimized;
        Max.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseIt.Click += (_, _) => Close();
        StateChanged += (_, _) =>
        {
            bool full = WindowState == WindowState.Maximized;
            Root.Margin = new(full ? 7 : 0); // Windows lets a maximised window hang over the screen edge
            Max.Content = full ? "\uE923" : "\uE922";
            Max.ToolTip = full ? "Restore" : "Maximise";
            System.Windows.Automation.AutomationProperties.SetName(Max, (string)Max.ToolTip);
        };
        (View.Engine, View.Setting, View.Fitted) = (_engine, _s.For, () => _s.Rig(_engine.Zones));
        void Choose<T>(Panel into, params (T Value, string Name)[] all)
        {
            foreach (var (value, name) in all)
            {
                var b = new ToggleButton { Content = name, Tag = value, Style = (Style)FindResource("Segment") };
                b.Click += (_, _) =>
                {
                    switch (value) { case CaseStyle c: _s.Case = c; break; case int n: _s.FrontFans = n; break; case bool wet: _s.LiquidCooler = wet; break; }
                    ShowRig(); View.Rebuild(); Changed();
                };
                into.Children.Add(b);
            }
        }
        Choose(Cases, (CaseStyle.Mesh, "Mesh front"), (CaseStyle.Glass, "Glass front"), (CaseStyle.Angled, "Angled"));
        Choose(FrontCount, (0, "0"), (1, "1"), (2, "2"), (3, "3"));
        Choose(Coolers, (false, "Air"), (true, "Liquid"));
        foreach (var (panel, what) in new[] { ((Panel)FrontCount, "front fans"), (Coolers, "cooler") }) foreach (ToggleButton b in panel.Children) System.Windows.Automation.AutomationProperties.SetName(b, $"{b.Content} {what}");
        RearFan.Click += (_, _) => { _s.RearFan = RearFan.IsChecked == true; ShowRig(); View.Rebuild(); Changed(); };
        UseOrgb.Click += (_, _) => { _s.OpenRgb = UseOrgb.IsChecked == true; if (!_s.OpenRgb) _engine.Drop("OpenRGB"); ShowOrgb(); ShowLights(); Changed(); };
        OrgbGet.Click += (_, _) => { if (!_demo) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://openrgb.org") { UseShellExecute = true })?.Dispose(); };
        FoundAll.Click += (_, _) => { foreach (var z in _engine.Zones.Where(z => z.OptIn)) _s.For(z).On = true; Changed(); View.Rebuild(); ShowLights(); };
        View.Picked += id =>
        {
            if (_guide != null) return; // the picture shows progress while the guide runs
            if (id != null) Pick(id); else StartGuide();
        };
        foreach (var part in Enum.GetValues<Part>())
        {
            var b = new ToggleButton { Content = Stage.NameOf(part), Tag = part, Style = (Style)FindResource("Choice") };
            b.Click += (_, _) => ShowGuideNext();
            GuideParts.Children.Add(b);
        }
        GuideStart.Click += (_, _) => StartGuide();
        GuideStop.Click += (_, _) => EndGuide();
        GuideBack.Click += (_, _) => { _guideAt--; ShowGuide(); };
        GuideNext.Click += (_, _) => GuideAnswer();
        _blink.Tick += (_, _) => Blink();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && _testing != null) { EndTest(); e.Handled = true; } };

        _frame.Tick += (_, _) => Preview();
        _save.Tick += (_, _) => { _save.Stop(); if (!_demo) _s.Save(); };
        _asus.Tick += (_, _) => { ShowAsus(); if (NoLights.IsVisible) ShowLights(); };
        IsVisibleChanged += (_, _) => { _frame.IsEnabled = _asus.IsEnabled = IsVisible; if (IsVisible) ShowAsus(); else { EndTest(); EndGuide(); } };
        _engine.DevicesChanged += () => Dispatcher.BeginInvoke(() => { ShowRig(); ShowOrgb(); ShowAway(); ShowLights(); View.Rebuild(); });

        if (!demo)
        {
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open Afterglow", null, (_, _) => Reveal());
            menu.Items.Add("Turn lights off", null, (_, _) => Apply(_s.Scene with { Effect = Fx.Off }));
            menu.Items.Add("Report a problem", null, (_, _) => { Reveal(); OpenReport(); });
            menu.Items.Add("Quit", null, (_, _) => Exit());
            _tray = new() { Text = "Afterglow", Visible = true, ContextMenuStrip = menu, Icon = MakeIcon() };
            _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Reveal(); };
        }
        Apply(_s.Scene);
        ShowPresets();
        ShowRig();
        ShowOrgb();
        ShowLights();
    }

    /// <summary>What the picture shows of the case, and which parts the guide can offer.</summary>
    void ShowRig()
    {
        var rig = _s.Rig(_engine.Zones);
        _engine.FrontFans = Math.Max(1, rig.FrontFans);
        foreach (ToggleButton b in Cases.Children) b.IsChecked = (CaseStyle)b.Tag == rig.Case;
        foreach (ToggleButton b in FrontCount.Children) b.IsChecked = (int)b.Tag == rig.FrontFans;
        foreach (ToggleButton b in Coolers.Children) b.IsChecked = (bool)b.Tag == rig.Liquid;
        RearFan.IsChecked = rig.RearFan;
        foreach (ToggleButton b in GuideParts.Children)
        {
            bool here = (Part)b.Tag switch { Part.Front => rig.FrontFans > 0, Part.Rear => rig.RearFan, Part.Cpu => !rig.Liquid, Part.Pump => rig.Liquid, Part.Top => rig.Liquid || rig.Case != CaseStyle.Angled, _ => true };
            b.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    void ShowOrgb()
    {
        UseOrgb.IsChecked = _s.OpenRgb;
        var it = _demo ? null : OpenRgb.Current;
        int found = _engine.Zones.Where(z => z.OptIn).Select(z => z.Device).Distinct().Count();
        bool here = it != null || found > 0;
        OrgbGet.Visibility = _s.OpenRgb && !here ? Visibility.Visible : Visibility.Collapsed;
        OrgbText.Text = !_s.OpenRgb ? "Afterglow only controls the devices it knows by itself."
            : !here ? "OpenRGB is a separate free program that knows hundreds of keyboards, mice, graphics cards and more. Read its warnings before you use it. Then open it, go to its SDK Server page and press Start Server. Afterglow finds it within a few seconds."
            : (found switch { 0 => "Connected. It has no lights to add.", 1 => "Connected. It adds 1 device; see the Lights page.", _ => $"Connected. It adds {found} devices; see the Lights page." })
              + (it is { CannotAnimate.Count: > 0 } ? $"\n\nLeft out, because they can't change colour smoothly: {string.Join(", ", it.CannotAnimate)}." : "");
    }

    void StartGuide()
    {
        var ports = _engine.Zones.Where(z => z.What == Thing.Port).OrderBy(z => z.Id, StringComparer.Ordinal).ToList();
        if (ports.Count == 0) return;
        View.Selected = null;
        OpenTab(1);
        (_guide, _guideAt) = (ports, 0);
        View.Guiding = true;
        View.Rebuild();
        ShowLights();
        _blink.Start();
        ShowGuide();
    }

    void Blink() { if (_guide != null) _engine.Flash(_guide[_guideAt].Id); }

    void ShowGuide()
    {
        var z = _guide![_guideAt];
        GuideTitle.Text = $"{z.Name} is blinking ({_guideAt + 1} of {_guide.Count})";
        foreach (ToggleButton b in GuideParts.Children) b.IsChecked = _s.For(z).Parts?.Contains((Part)b.Tag) == true;
        GuideBack.IsEnabled = _guideAt > 0;
        ShowGuideNext();
        Blink();
    }

    void ShowGuideNext() => GuideNext.Content = !GuideParts.Children.OfType<ToggleButton>().Any(b => b.IsChecked == true && b.Visibility == Visibility.Visible) ? "Nothing blinks" : _guideAt == _guide!.Count - 1 ? "Finish" : "Next";

    void GuideAnswer()
    {
        var z = _guide![_guideAt];
        var parts = GuideParts.Children.OfType<ToggleButton>().Where(b => b.IsChecked == true && b.Visibility == Visibility.Visible).Select(b => (Part)b.Tag).ToList();
        foreach (var other in _guide.Where(o => o.Id != z.Id)) if (_s.For(other).Parts is { } had) _s.For(other).Parts = [.. had.Except(parts)]; // one port each
        _s.For(z).Parts = parts;
        _s.For(z).On = parts.Count > 0; // nothing plugged in, so nothing to send
        Changed();
        View.Rebuild();
        if (++_guideAt >= _guide.Count) EndGuide(); else ShowGuide();
    }

    void EndGuide()
    {
        if (_guide == null) return;
        _guide = null;
        _blink.Stop();
        _engine.Flash("");
        View.Guiding = false;
        View.Rebuild();
        ShowLights();
    }

    static SolidColorBrush Brush(Rgb c) { var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)); b.Freeze(); return b; }

    static System.Drawing.Icon MakeIcon()
    {
        using var file = Application.GetResourceStream(new Uri("Afterglow.ico", UriKind.Relative)).Stream;
        return new(file, Forms.SystemInformation.SmallIconSize);
    }

    const int Samples = Scene.DefaultRing; // one lap, so samples run at the speed of the real thing

    /// <summary>A rounded strip showing one row of colours.</summary>
    static Border Bar(ImageSource row, double height, double width = double.NaN)
    {
        var b = new Border { Height = height, Width = width, CornerRadius = new(Math.Min(5, height / 2)), Background = new ImageBrush(row) { Stretch = Stretch.Fill } };
        RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.Linear);
        return b;
    }

    static void Paint(WriteableBitmap row, Scene scene, double seconds)
    {
        var unlit = Theme.Get("Unlit");
        row.WritePixels(new(0, 0, Samples, 1), (scene.Effect == Fx.Custom ? scene.RenderRecipe(seconds, Recipe.Row(Samples)) : scene.Render(seconds, Samples, ring: Samples)).Select(l => Stage.See(l, unlit).Seen).Select(c => c.R << 16 | c.G << 8 | c.B).ToArray(), Samples * 4, 0);
    }

    /// <summary>A dot of colour with an outline, so white shows on white.</summary>
    static Ellipse Spot(Rgb c, double size)
    {
        var e = new Ellipse { Width = size, Height = size, Fill = Brush(c), StrokeThickness = 1 };
        e.SetResourceReference(Shape.StrokeProperty, "Edge");
        return e;
    }

    internal void OpenTab(int at)
    {
        var pages = new[] { PageLook, PageLights, PageSensors, PageSettings };
        for (int i = 0; i < _tabs.Length; i++)
        {
            _tabs[i].IsChecked = i == at;
            pages[i].Visibility = i == at ? Visibility.Visible : Visibility.Collapsed;
        }
        if (at != 1) { EndTest(); EndGuide(); View.Selected = null; }
        Scroll.ScrollToTop();
    }

    /// <summary>Opens one light's settings.</summary>
    internal void Pick(string id)
    {
        if (_testing != null && _testing.Id != id) EndTest();
        OpenTab(1);
        View.Selected = id;
        ShowLights();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Lights.Children.OfType<FrameworkElement>().FirstOrDefault(r => r.Tag as string == id)?.BringIntoView());
    }

    void SetTheme(ThemeChoice choice) { _s.Theme = choice; Theme.Use(choice); Changed(); }

    void ShowTheme()
    {
        foreach (ToggleButton b in Modes.Children) b.IsChecked = (ThemeChoice)b.Tag == _s.Theme;
        Mode.Content = Theme.Dark ? "\uE706" : "\uE708";
        Mode.ToolTip = Theme.Dark ? "Light mode" : "Dark mode";
        System.Windows.Automation.AutomationProperties.SetName(Mode, (string)Mode.ToolTip);
        Theme.Frame(this);
        View.Rebuild();
        ShowPresets();
    }

    /// <summary>Has the offline AI design a look from the words in the box, or change the one showing.</summary>
    async Task MakeLook(bool change)
    {
        string wish = Wish.Text.Trim();
        if (wish == "" || _making != null) return;
        using var stop = _making = new CancellationTokenSource();
        ShowWish(change ? "Changing it…" : "Designing it. The first one takes a little longer.");
        string? problem = null;
        Recipe? made = null;
        try { var now = change ? _s.Scene.Recipe : null; made = await Task.Run(() => _maker.Make(wish, now, stop.Token)); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { problem = e.Message; }
        _making = null;
        if (made != null && !stop.IsCancellationRequested)
        {
            Wish.Clear();
            // A new look starts at its own pace; a changed one keeps the slider where the user put it.
            Apply(_s.Scene with { Effect = Fx.Custom, Recipe = made, Speed = change ? _s.Scene.Speed : Scene.MadeAt });
        }
        ShowWish(problem);
    }

    void ShowWish(string? say = null)
    {
        WishPart.Visibility = _s.DescribeLooks && LookMaker.Installed ? Visibility.Visible : Visibility.Collapsed;
        bool busy = _making != null, showing = _s.Scene is { Effect: Fx.Custom, Recipe: not null };
        Wish.IsEnabled = !busy && LookMaker.Installed;
        WishMake.Content = busy ? "Stop" : "Create";
        WishMake.IsEnabled = busy || Wish.IsEnabled && Wish.Text.Trim() != "";
        WishChange.Visibility = showing && !busy ? Visibility.Visible : Visibility.Collapsed;
        WishChange.IsEnabled = WishMake.IsEnabled;
        WishKeep.Visibility = WishChange.Visibility;
        WishKeep.IsEnabled = showing && _s.Presets.All(p => p.Scene.Recipe != _s.Scene.Recipe);
        WishText.Text = say ?? (showing ? $"Showing \u201c{_s.Scene.Recipe!.Name}\u201d. To adjust it, type something like \u201cslower, with more blue\u201d and press Change this look."
            : "An AI on this PC designs it. Nothing goes online.");
    }

    void Changed() { _save.Stop(); _save.Start(); ShowAway(); }

    Rgb Current => _second ? _s.Scene.Color2 : _s.Scene.Color;
    void SetColor(Rgb c, bool keepHex = false) => Apply(_second ? _s.Scene with { Color2 = c } : _s.Scene with { Color = c }, keepHex);

    void StartTest(Zone z)
    {
        EndTest();
        if (View.Selected != z.Id) Pick(z.Id);
        _testing = z;
        TestLed.Maximum = z.MaxLeds;
        TestLed.Value = 1;
        TestLast.Visibility = z.Fixed ? Visibility.Collapsed : Visibility.Visible;
        TestCard.Visibility = Visibility.Visible;
        ShowLights(); // puts the controls inside this light
        _play.Start();
        ShowTest();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => TestCard.BringIntoView());
    }

    void ShowTest()
    {
        if (_testing == null) return;
        int n = (int)TestLed.Value;
        _engine.Single = (_testing.Id, n - 1);
        TestTitle.Text = $"{_testing.Name}: LED {n}{(_testing.Fixed ? $" of {_testing.MaxLeds}" : "")}";
        TestText.Text = _testing.CanDim
            ? "LEDs light up in turn: white is the newest, blue are the ones before it. When nothing new lights up, press Pause, go Back to the last one that did, and mark it.\n\nIf nothing lights up at all, nothing is plugged in here."
            : "One key should be red and the rest white. Play runs through every key in turn.";
        TestLast.IsEnabled = n > 1; // pressed at the start, it would leave a port with one LED
        TestPlay.Content = _play.IsEnabled ? "Pause" : "Play";
    }

    void EndTest()
    {
        if (_testing == null) return;
        _play.Stop();
        _testing = null;
        if (_testButton != null) _testButton.Content = "Test";
        _engine.Single = null;
        TestCard.Visibility = Visibility.Collapsed;
    }

    void Apply(Scene scene, bool keepHex = false)
    {
        EndTest(); // changing the look means the user wants to see it
        if (scene.Effect == Fx.Off && _s.Scene.Effect != Fx.Off) _s.Before = _s.Scene.Effect;
        _s.Scene = _engine.Scene = scene;
        Power.IsChecked = scene.Effect != Fx.Off;
        bool two = scene.Effect is Fx.Comet or Fx.Wave or Fx.Chase or Fx.Sparkle or Fx.Meteors;
        if (!two) _second = false;
        WhichColor.Visibility = two ? Visibility.Visible : Visibility.Collapsed;
        if (scene.Effect == Fx.Meteors) _second = true; // its comets pick their own colours
        First.Visibility = scene.Effect == Fx.Meteors ? Visibility.Collapsed : Visibility.Visible;
        bool patterned = scene.Effect is not (Fx.Solid or Fx.Breathing or Fx.Off or Fx.Custom);
        FlowPart.Visibility = patterned ? Visibility.Visible : Visibility.Collapsed;
        Around.IsChecked = scene.Flow == Flow.Around;
        Through.IsChecked = scene.Flow == Flow.Through;
        First.IsChecked = !_second;
        Second.IsChecked = _second;
        First.Content = ColorLabel(scene.Color, "First");
        Second.Content = ColorLabel(scene.Color2, scene.Effect is Fx.Comet or Fx.Meteors ? "Keyboard back" : "Second");
        var (h, s, _) = Current.ToHsv();
        if (s > 0) _hue = h; // white has no hue: leave the dot where it was
        _sat = s;
        _loading = true;
        foreach (ToggleButton b in Effects.Children) b.IsChecked = (Fx)b.Tag == scene.Effect;
        bool colour = two || scene.Effect is Fx.Solid or Fx.Breathing;
        ColorPart.Visibility = colour ? Visibility.Visible : Visibility.Collapsed;
        bool moves = scene.Effect is not (Fx.Solid or Fx.Off);
        Speed.IsEnabled = moves;
        SpeedLabel.Opacity = SpeedText.Opacity = moves ? 1 : 0.35;
        Bright.IsEnabled = scene.Effect != Fx.Off;
        Bright.Value = scene.Brightness * 100;
        Speed.Value = scene.Speed * 100;
        BrightText.Text = $"{Bright.Value:0}%";
        SpeedText.Text = $"{Speed.Value:0}%";
        if (!keepHex) Hex.Text = Current.ToString();
        _loading = false;
        PlaceDot();
        ShowWish();
        Changed();
    }

    static StackPanel ColorLabel(Rgb c, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var dot = Spot(c, 12);
        dot.Margin = new(0, 1, 7, 0);
        row.Children.Add(dot);
        row.Children.Add(new TextBlock { Text = text });
        return row;
    }

    void Pick(Point p)
    {
        _hue = Math.Clamp(p.X / Field.ActualWidth, 0, 0.9999);
        SetColor(Rgb.FromHsv(_hue, 1 - Math.Clamp(p.Y / Field.ActualHeight, 0, 1), 1));
    }

    void PlaceDot()
    {
        Canvas.SetLeft(Dot, _hue * Field.ActualWidth - 11);
        Canvas.SetTop(Dot, (1 - _sat) * Field.ActualHeight - 11);
        Canvas.SetLeft(DotEdge, _hue * Field.ActualWidth - 12);
        Canvas.SetTop(DotEdge, (1 - _sat) * Field.ActualHeight - 12);
        Dot.Fill = Brush(Current);
    }

    void Preview()
    {
        if (WindowState == WindowState.Minimized) return;
        View.Draw();
        if (_tick++ % 2 == 0) foreach (var (effect, sample) in _samples) Paint(sample, _s.Scene with { Effect = effect, Brightness = 1, Flow = Flow.Around }, _engine.Seconds);
    }

    void ShowPresets()
    {
        Presets.Children.Clear();
        foreach (var p in _s.Presets)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var sample = new WriteableBitmap(Samples, 1, 96, 96, PixelFormats.Bgr32, null);
            Paint(sample, p.Scene with { Effect = p.Scene.Effect == Fx.Breathing ? Fx.Solid : p.Scene.Effect, Brightness = Math.Max(0.35, p.Scene.Brightness), Flow = Flow.Around }, 1.2);
            var bar = Bar(sample, 12, 22);
            bar.Margin = new(0, 1, 8, 0);
            row.Children.Add(bar);
            row.Children.Add(new TextBlock { Text = p.Name });
            var del = new MenuItem { Header = "Delete this look" };
            del.Click += (_, _) => { _s.Presets.Remove(p); ShowPresets(); ShowWish(); Changed(); };
            var b = new Button { Content = row, Margin = new(0, 0, 6, 6), Padding = new(10, 6, 11, 7), ToolTip = "Right-click to delete", ContextMenu = new ContextMenu { Items = { del } } };
            b.Click += (_, _) => Apply(p.Scene);
            Presets.Children.Add(b);
        }
    }

    void AddPreset()
    {
        if (PresetName.Text.Trim() is { Length: > 0 } name) SaveLook(name);
        PresetName.Clear();
    }

    void SaveLook(string name)
    {
        int at = _s.Presets.FindIndex(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        if (at >= 0) _s.Presets[at] = new(name, _s.Scene); else _s.Presets.Add(new(name, _s.Scene));
        ShowPresets();
        ShowWish();
        Changed();
    }

    void ShowLights()
    {
        (TestCard.Parent as Panel)?.Children.Remove(TestCard);
        Lights.Children.Clear();
        var zones = _engine.Zones;
        if (_testing != null && zones.All(z => z.Id != _testing.Id)) EndTest();
        NoLights.Text = _engine.Seconds < 6 ? "Looking for lights…" : _s.OpenRgb ? "No lights found yet. Afterglow controls some devices by itself and hundreds more through the free OpenRGB program. See More devices in Settings." : "No lights found. Turn on OpenRGB in Settings to look for more devices.";
        NoLights.Visibility = zones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_guide != null && _guide.Any(g => zones.All(z => z.Id != g.Id))) { EndGuide(); return; } // a port went away; this comes back here
        bool guide = _guide != null, matched = zones.Where(z => z.What == Thing.Port).All(z => _s.For(z).Parts != null);
        GuideCard.Visibility = guide ? Visibility.Visible : Visibility.Collapsed;
        var added = zones.Where(z => z.OptIn).ToList();
        FoundCard.Visibility = !guide && added.Count > 0 && added.All(z => !_s.For(z).On) ? Visibility.Visible : Visibility.Collapsed;
        FoundTitle.Text = added.Count == 1 ? "1 light found through OpenRGB" : $"{added.Count} lights found through OpenRGB";
        GuideStart.Visibility = guide || zones.All(z => z.What != Thing.Port) ? Visibility.Collapsed : Visibility.Visible;
        GuideStart.Content = matched ? "Match ports to fans again" : "Match ports to your fans";
        Lights.Visibility = guide ? Visibility.Collapsed : Visibility.Visible;
        LightsReport.Visibility = guide ? Visibility.Collapsed : Visibility.Visible;
        LightsHelp.Visibility = guide || zones.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var z in zones)
        {
            var set = _s.For(z);
            bool open = z.Id == View.Selected;
            var row = new StackPanel();
            var top = new DockPanel();
            var on = new CheckBox { IsChecked = set.On, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(on, $"{z.Name} on");
            on.Click += (_, _) => { set.On = on.IsChecked == true; if (z.OptIn) { View.Rebuild(); if ((FoundCard.Visibility == Visibility.Visible) == zones.Any(o => o.OptIn && _s.For(o).On)) ShowLights(); } else View.Selected = View.Selected; Changed(); };
            DockPanel.SetDock(on, Dock.Right);
            top.Children.Add(on);
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = z.Name, FontWeight = open ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis });
            words.Children.Add(new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Text = set.Parts == null ? z.Detail : (z.OptIn ? z.DeviceName + ": " : "") + (set.Parts.Count == 0 ? "Nothing plugged in" : string.Join(", ", set.Parts.Select((p, i) => i == 0 ? Stage.NameOf(p) : Stage.NameOf(p).Replace("Front", "front").Replace("Rear", "rear").Replace("Light", "light")))), Style = (Style)FindResource("Quiet") });
            var pick = new Button { Content = words, HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, BorderThickness = new(0), Padding = new(8, 5, 8, 6), Margin = new(-8, 0, 8, 0) };
            System.Windows.Automation.AutomationProperties.SetName(pick, $"Set up {z.Name}");
            pick.Click += (_, _) => { if (open) { EndTest(); View.Selected = null; ShowLights(); } else Pick(z.Id); };
            top.Children.Add(pick);
            row.Children.Add(top);
            if (open) row.Children.Add(Details(z, set, zones));
            var line = new Border { Child = row, Tag = z.Id, BorderThickness = new(0, 1, 0, 0), Padding = new(0, 5, 0, 5) };
            line.SetResourceReference(Border.BorderBrushProperty, "Line");
            Lights.Children.Add(line);
        }
    }

    StackPanel Details(Zone z, ZoneSetting set, IReadOnlyList<Zone> zones)
    {
        var all = new StackPanel { Margin = new(0, 6, 0, 10) };
        if (!z.Fixed)
        {
            all.Children.Add(Field2("LEDs on this port", Number($"LED count for {z.Name}", "The arrow keys change it by one", 1, z.MaxLeds, () => set.Leds, v => { set.Leds = v; View.Rebuild(); })));
            if (set.Parts?.Any(p => p != Part.Strip) == true) all.Children.Add(Field2("LEDs in each fan (picture only)", Number($"LEDs in each fan for {z.Name}", "Makes the picture match your fans. It doesn't change the lights", 1, 60, () => set.FanLeds, v => set.FanLeds = v)));
            all.Children.Add(Field2("LEDs in one lap", Number($"LEDs per fan for {z.Name}", "The arrow keys change it by one", 2, z.MaxLeds, () => set.Ring, v => set.Ring = v)));
        }
        var acts = new WrapPanel { Margin = new(0, 4, 0, 0) };
        Button Act(string text, string tip, Action go, string? name = null)
        {
            var b = new Button { Content = text, ToolTip = tip, Margin = new(0, 0, 6, 6), Padding = new(10, 6, 10, 7) };
            System.Windows.Automation.AutomationProperties.SetName(b, name ?? $"{text} {z.Name}");
            b.Click += (_, _) => go();
            acts.Children.Add(b);
            return b;
        }
        Act("Flash", "Blinks it white so you can see which one it is", () => { EndTest(); _engine.Flash(z.Id); });
        _testButton = Act(_testing?.Id == z.Id ? "Stop test" : "Test", "Lights the LEDs one by one, to count them", () => { if (_testing?.Id == z.Id) EndTest(); else StartTest(z); }, $"Test {z.Name} one LED at a time");
        int at = zones.ToList().FindIndex(o => o.Id == z.Id);
        Act("Move up", "Patterns that run through everything reach it sooner", () => Move(z.Id, -1)).IsEnabled = at > 0;
        Act("Move down", "Patterns that run through everything reach it later", () => Move(z.Id, 1)).IsEnabled = at < zones.Count - 1;
        all.Children.Add(acts);
        if (_testing?.Id == z.Id) all.Children.Add(TestCard);
        return all;
    }

    static DockPanel Field2(string label, TextBox box)
    {
        var d = new DockPanel { Margin = new(0, 0, 0, 8) };
        DockPanel.SetDock(box, Dock.Right);
        d.Children.Add(box);
        d.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        return d;
    }

    TextBox Number(string name, string tip, int min, int max, Func<int> get, Action<int> set)
    {
        var n = new TextBox { Style = (Style)FindResource("Number"), Text = get().ToString(), MaxLength = 3, ToolTip = tip };
        System.Windows.Automation.AutomationProperties.SetName(n, name);
        n.TextChanged += (_, _) => { if (int.TryParse(n.Text, out int v) && v >= min && v <= max) { set(v); Changed(); } };
        n.LostFocus += (_, _) => n.Text = get().ToString();
        // Select the old number, so typing replaces it.
        n.GotKeyboardFocus += (_, _) => n.SelectAll();
        n.PreviewMouseLeftButtonDown += (_, e) => { if (!n.IsKeyboardFocusWithin) { n.Focus(); e.Handled = true; } };
        n.PreviewKeyDown += (_, e) =>
        {
            int by = e.Key == Key.Up ? 1 : e.Key == Key.Down ? -1 : 0;
            if (by == 0) return;
            n.Text = Math.Clamp(get() + by, min, max).ToString();
            n.CaretIndex = n.Text.Length;
            e.Handled = true;
        };
        return n;
    }

    void Move(string id, int by)
    {
        var order = _engine.Zones.ToList();
        int i = order.FindIndex(z => z.Id == id), j = i + by;
        if (i < 0 || j < 0 || j >= order.Count) return;
        (order[i], order[j]) = (order[j], order[i]);
        for (int n = 0; n < order.Count; n++) _s.For(order[n]).Order = n;
        ShowLights();
        Changed();
    }

    void ShowAsus()
    {
        if (_asusBusy) return;
        bool on = _demo ? DemoAsus : AsusLighting.Running || AsusLighting.Enabled;
        bool here = _demo || AsusLighting.Installed;
        AsusCard.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        AsusBar.Visibility = here && on ? Visibility.Visible : Visibility.Collapsed;
        AsusText.Text = on
            ? "It is controlling your lights too, so the two will fight over the colours."
            : "Afterglow has control. Only Armoury Crate's lighting service is off; its other features still work.";
        AsusButton.Content = on ? "Let Afterglow take over" : "Give control back";
    }

    async Task SwitchAsus()
    {
        if (_demo || _asusBusy) return;
        bool turnOn = !(AsusLighting.Running || AsusLighting.Enabled);
        _asusBusy = true;
        AsusButton.IsEnabled = AsusTake.IsEnabled = false;
        AsusButton.Content = "Waiting for Windows…";
        bool ok = await AsusLighting.Set(turnOn);
        AsusButton.IsEnabled = AsusTake.IsEnabled = true;
        _asusBusy = false;
        ShowAsus();
        if (!ok) OpenTab(3);
        if (!ok) AsusText.Text = "That didn't go through, so nothing may have changed. Try again and choose Yes when Windows asks.";
    }

    async Task SwitchRam()
    {
        if (_demo) return;
        bool on = Ram.IsChecked == true;
        await SwitchHelper(on, SensorFeed.Enabled);
        _s.RamLights = RamSticks.Enabled; // a declined prompt counts as no, so it isn't asked at every start
        Changed();
    }

    void SetStartup(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue("Afterglow", $"\"{Environment.ProcessPath}\" --tray"); else k.DeleteValue("Afterglow", false);
    }

    /// <summary>For pictures: puts the cursor in the first fan size box and enters a number.</summary>
    internal void DemoNumber(string text)
    {
        Pick(_engine.Zones.First(z => !z.Fixed).Id);
        UpdateLayout();
        static IEnumerable<DependencyObject> All(DependencyObject d) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(d)).Select(i => VisualTreeHelper.GetChild(d, i)).SelectMany(c => All(c).Prepend(c));
        var n = All(this).OfType<TextBox>().First(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("LEDs per fan"));
        Activate();
        n.Focus();
        n.Text = text;
    }

    /// <summary>Clicks through the controls with made-up devices and says what went wrong.</summary>
    internal List<string> SelfCheck()
    {
        List<string> bad = [];
        void Must(string what, bool ok) { if (!ok) bad.Add(what); }
        void Click(ButtonBase b) { if (b is ToggleButton t) t.IsChecked = t.IsChecked != true; b.RaiseEvent(new(ButtonBase.ClickEvent)); UpdateLayout(); View.Draw(); }
        foreach (ToggleButton b in Effects.Children)
        {
            Click(b);
            Must($"effect {b.Tag}", _s.Scene.Effect == (Fx)b.Tag && _engine.Scene == _s.Scene && Effects.Children.OfType<ToggleButton>().Count(o => o.IsChecked == true) == 1);
        }
        Click(Power);
        Must("lights off", _s.Scene.Effect == Fx.Off && Power.IsChecked == false);
        Click(Power);
        Must("lights back on", _s.Scene.Effect == Fx.Wash && Power.IsChecked == true);
        Click(Through); Must("through", _s.Scene.Flow == Flow.Through && Around.IsChecked == false);
        Click(Around); Must("around", _s.Scene.Flow == Flow.Around && Through.IsChecked == false);
        for (int i = 0; i < _tabs.Length; i++) { Click(_tabs[i]); Must($"tab {i}", _tabs.Count(t => t.IsChecked == true) == 1 && _tabs[i].IsChecked == true); }
        foreach (ToggleButton b in Modes.Children) { Click(b); Must($"theme {b.Tag}", _s.Theme == (ThemeChoice)b.Tag && b.IsChecked == true && (_s.Theme == ThemeChoice.Windows || Theme.Dark == (_s.Theme == ThemeChoice.Dark))); }
        foreach (var z in _engine.Zones) { Pick(z.Id); UpdateLayout(); Must($"pick {z.Name}", View.Selected == z.Id && TabLights.IsChecked == true); StartTest(z); Settle(); Must($"test {z.Name}", _engine.Single?.Zone == z.Id); Must($"stop button in view for {z.Name}", TestInView()); View.Draw(); Click(TestDone); Must($"stop {z.Name}", _engine.Single == null && !TestCard.IsVisible); StartTest(z); Click(_testButton!); Must($"stop {z.Name} from its button", _engine.Single == null); StartTest(z); Apply(_s.Scene with { Speed = 0.5 }); Must("a new look stops the test", _engine.Single == null); }
        StartGuide();
        var ports = _guide!.ToList();
        Must("guide opens", GuideCard.IsVisible && !Lights.IsVisible);
        for (int i = 0; i < ports.Count; i++)
        {
            Must($"guide asks about port {i}", _guideAt == i && GuideTitle.Text.StartsWith(ports[i].Name));
            foreach (ToggleButton b in GuideParts.Children) if ((int)(Part)b.Tag == i && b.IsVisible) Click(b);
            Click(GuideNext);
        }
        Must("guide ends", _guide == null && Lights.IsVisible);
        if (ports.Count >= 4 && !_engine.Zones.Any(z => z.OptIn)) Must("guide saves", ports.Take(4).Select((z, i) => _s.For(z).Parts is [var p] && (int)p == i && _s.For(z).On).All(ok => ok) && ports.Skip(4).All(z => _s.For(z) is { On: false, Parts.Count: 0 }));
        StartGuide(); Click(GuideStop); Must("guide stops", _guide == null && _s.For(ports[0]).Parts!.Count == 1);
        var first = _engine.Zones[0]; Move(first.Id, 1); Must("move down", _engine.Zones[1].Id == first.Id);
        int looks = _s.Presets.Count; PresetName.Text = "Check"; Click(SavePreset); Must("save look", _s.Presets.Count == looks + 1 && Presets.Children.Count == looks + 1);
        Click((Button)Presets.Children[0]); Must("use look", _s.Scene == _s.Presets[0].Scene);
        Must("no look yet", !WishChange.IsVisible && !WishMake.IsEnabled);
        Click(_tabs[0]); Wish.Text = "x"; Must("words allow Create", WishMake.IsEnabled == LookMaker.Installed); Wish.Clear();
        var snow = LookMaker.Read(Snow)!;
        Apply(_s.Scene with { Effect = Fx.Custom, Recipe = snow }); UpdateLayout(); View.Draw();
        Must("described look shows", WishChange.IsVisible == LookMaker.Installed && WishKeep.IsEnabled && !FlowPart.IsVisible && Effects.Children.OfType<ToggleButton>().All(o => o.IsChecked == false));
        Click(Power); Click(Power); Must("described look comes back on", _s.Scene.Effect == Fx.Custom && _s.Scene.Recipe == snow);
        looks = _s.Presets.Count; Click(WishKeep); Must("described look saves", _s.Presets.Count == looks + 1 && !WishKeep.IsEnabled);
        Click((ToggleButton)Effects.Children[0]); Must("normal effect after a described one", !WishChange.IsVisible);
        Click((Button)Presets.Children[looks]); Must("saved described look", _s.Scene.Recipe == snow && _s.Scene.Effect == Fx.Custom);
        if (LookMaker.Installed)
        {
            Click(UseAi); Must("AI off hides the box", !_s.DescribeLooks && !WishPart.IsVisible && _s.Scene.Recipe == snow);
            Click((ToggleButton)Effects.Children[1]); Click((Button)Presets.Children[looks]); Must("saved look works with AI off", _s.Scene is { Effect: Fx.Custom } && !WishPart.IsVisible);
            Click(UseAi); Must("AI on shows the box", _s.DescribeLooks && WishPart.IsVisible);
        }
        else Must("no AI, no box", !WishPart.IsVisible && !UseAi.IsEnabled);
        Click((ToggleButton)Effects.Children[0]);
        Click(TabSensors); DemoReadings(); UpdateLayout();
        Must("sensors show", SensorsLive.IsVisible && !SensorsOff.IsVisible && Temps.Children.Count == 3 && Fans.Children.Count == 3);
        Must("empty fan header hidden", !_rows.ContainsKey("f3") && _rows["/gpu/fan/1"].Figure.Text == "Stopped");
        string warm = _rows["t3"].Figure.Text; Click(Fahrenheit); Must("Fahrenheit", _s.Fahrenheit && Celsius.IsChecked == false && _rows["t3"].Figure.Text != warm && _rows["t3"].Unit.Text == "°F");
        Click(Celsius); Must("Celsius", !_s.Fahrenheit && _rows["t3"].Figure.Text == warm);
        ShowReadings([new("t1", "CPU", false, 40), new("f3", "Chassis fan 3", true, 900), new("f1", "CPU fan", true, 700)], 121); Must("readings come and go", Temps.Children.Count == 1 && Fans.Children.Count == 2);
        Sense.IsChecked = false; _demoSensors = false; ShowSensors(); UpdateLayout(); Must("sensors off", SensorsOff.IsVisible && !SensorsLive.IsVisible);
        Click(SensorsAdd); Must("sensors back on", SensorsLive.IsVisible && Sense.IsChecked == true);
        Click(TabSettings);
        foreach (ToggleButton b in Cases.Children) { Click(b); Must($"case {b.Content}", _s.Case == (CaseStyle)b.Tag && b.IsChecked == true); }
        foreach (ToggleButton b in FrontCount.Children) { Click(b); Must($"{b.Content} front fans", _s.FrontFans == (int)b.Tag && b.IsChecked == true); }
        Click((ToggleButton)Coolers.Children[1]); Must("liquid cooler", _s.LiquidCooler == true && GuideParts.Children.OfType<ToggleButton>().Single(b => (Part)b.Tag == Part.Pump).Visibility == Visibility.Visible);
        Click((ToggleButton)Coolers.Children[0]); Must("air cooler", _s.LiquidCooler == false);
        Click(RearFan); Must("no rear fan", !_s.RearFan); Click(RearFan);
        Click(UseOrgb); Must("OpenRGB off", !_s.OpenRgb && !OrgbGet.IsVisible); Click(UseOrgb); Must("OpenRGB on", _s.OpenRgb);
        if (_engine.Zones.Any(z => z.OptIn))
        {
            foreach (var z in _engine.Zones) if (z.OptIn) _s.For(z).On = false;
            ShowLights(); Click(TabLights); Must("notice shows", FoundCard.IsVisible);
            Click(FoundAll); Must("all switched on", !FoundCard.IsVisible && _engine.Zones.All(z => !z.OptIn || _s.For(z).On));
        }
        Click(TabSettings);
        Must("no notice without news", !UpdateNotice.IsVisible);
        _s.NewestVersion = Version; ShowUpdate(); UpdateLayout(); Must("no notice for this version", !UpdateNotice.IsVisible);
        _s.NewestVersion = "99.0.0-beta.3"; ShowUpdate(); UpdateLayout(); Must("notice for a newer one", UpdateNotice.IsVisible && (string)UpdateNotice.Content == "Version 99.0.0 beta 3 is out");
        if (_engine.Zones.Any(z => z.Id == "keychron"))
        {
            Click(UseAway); Must("wireless look on", _s.Away.On && AwayText.Text.StartsWith("On wireless", StringComparison.Ordinal)); Click(UseAway); Must("wireless look off", !_s.Away.On);
        }
        else Must("no wireless look without the keyboard", !AwayCard.IsVisible);
        Click(UpdateCheck); Must("notice off", !_s.CheckUpdates && !UpdateNotice.IsVisible); Click(UpdateCheck); Must("notice on", _s.CheckUpdates && UpdateNotice.IsVisible);
        Click(TabLights); Click(LightsReport); Settle();
        Must("report opens", TabSettings.IsChecked == true && ReportForm.IsVisible && !ReportOpen.IsVisible && !ReportGo.IsEnabled && _engine.Zones.All(z => ReportDetails.Text.Contains(z.Name)));
        ReportWords.Text = "The left fan stays dark"; Click(ReportGo);
        Must("report link", _opened!.StartsWith("https://github.com/ExfilBravo/afterglow/issues/new?title=The%20left%20fan%20stays%20dark&body=") && ReportNote.Text.StartsWith("Opened"));
        Click(ReportCancel); Must("report closes", !ReportForm.IsVisible && ReportOpen.IsVisible);
        Click(_tabs[0]);
        Hex.Text = "#00FF50"; Must("colour code", _s.Scene.Color == new Rgb(0, 255, 80));
        Bright.Value = 35; Must("brightness", Math.Abs(_s.Scene.Brightness - 0.35) < 0.001);
        return bad;
    }

    const string Snow = """{"name":"Falling snow","background":["#020824","#061040"],"layers":[{"kind":"particles","direction":"down","colors":["#ffffff","#c8e4ff"],"amount":50,"speed":22,"size":18,"trail":0,"sway":50}],"keyboard":"#0030ff"}""";
    /// <summary>For pictures: a ready-made look, or a real request to the offline AI.</summary>
    internal void DemoLook(string json) => Apply(_s.Scene with { Effect = Fx.Custom, Recipe = LookMaker.Read(json), Speed = Scene.MadeAt });
    internal async Task DemoAsk(string wish, string? then) { Wish.Text = wish; await MakeLook(false); if (then != null) { Wish.Text = then; await MakeLook(true); } }

    void Settle() => Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    bool TestInView()
    {
        if (!TestCard.IsVisible || !Scroll.IsAncestorOf(TestDone)) return false;
        double y = TestDone.TransformToAncestor(Scroll).Transform(new(0, 0)).Y;
        return y >= 0 && y + TestDone.ActualHeight <= Scroll.ViewportHeight + 1;
    }

    internal void DemoGuide(bool done)
    {
        StartGuide();
        if (!done) { ((ToggleButton)GuideParts.Children[0]).IsChecked = true; ShowGuideNext(); return; }
        for (int i = 0; _guide != null; i++) { foreach (ToggleButton b in GuideParts.Children) b.IsChecked = (int)(Part)b.Tag == i % 6; GuideAnswer(); }
        Pick(_engine.Zones.First(z => _s.For(z).Parts?.Count > 0).Id);
    }

    internal void DemoTest() { StartTest(_engine.Zones[^3]); TestLed.Value = 12; _play.Stop(); ShowTest(); }

    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (!_demo && RamSticks.ShouldSetUp(_s.RamLights, SmBus.DriverInstalled, RamSticks.Enabled))
        {
            _s.RamLights = true;
            Ram.IsChecked = true;
            // Once the window is drawn, so it's clear who is asking.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () => await SwitchRam());
        }
    }

    internal void Exit()
    {
        _quitting = true;
        if (!_demo) _s.Save();
        _tray?.Dispose();
        _making?.Cancel();
        _maker.Dispose();
        _feed.Dispose();
        _engine.Dispose();
        Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_quitting || _demo) return;
        e.Cancel = true;
        if (_s.KeepRunning) Hide(); else Dispatcher.BeginInvoke(Exit);
    }
}
