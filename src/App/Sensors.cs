using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Afterglow.Core;
using Microsoft.Win32;

namespace Afterglow;

/// <summary>The Sensors page: temperatures and fan speeds. It only reads; fans stay under the motherboard's control.</summary>
public partial class MainWindow
{
    sealed record Row(FrameworkElement Box, TextBlock Name, TextBlock Figure, TextBlock Unit, Trace Trace);

    readonly SensorFeed _feed = new();
    readonly Dictionary<string, Row> _rows = [];
    readonly Stopwatch _since = Stopwatch.StartNew();
    IReadOnlyList<Reading> _readings = [];
    int _misses;
    bool SensorsOn => _demo ? _demoSensors : SensorFeed.Enabled;
    bool _demoSensors = true;

    static string Board()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        return $"{k?.GetValue("BaseBoardManufacturer")} {k?.GetValue("BaseBoardProduct")}";
    }

    void SetUpSensors()
    {
        string board = Board();
        _feed.Arrived += all => Dispatcher.BeginInvoke(() =>
        {
            if (!PageSensors.IsVisible) return;
            _misses = all == null ? _misses + 1 : 0;
            if (all != null) ShowReadings(SensorFeed.Pick(all, board), _since.Elapsed.TotalSeconds);
            ShowSensors();
        });
        PageSensors.IsVisibleChanged += (_, _) => ShowSensors();
        SensorsAdd.Click += async (_, _) => await SwitchSensors(true);
        Sense.Click += async (_, _) => await SwitchSensors(Sense.IsChecked == true);
        Celsius.Click += (_, _) => SetUnit(false);
        Fahrenheit.Click += (_, _) => SetUnit(true);
        Theme.Changed += () => { foreach (var r in _rows.Values) r.Trace.InvalidateVisual(); };
        SetUnit(_s.Fahrenheit);
        ShowSensors();
    }

    void SetUnit(bool fahrenheit)
    {
        (Celsius.IsChecked, Fahrenheit.IsChecked) = (!fahrenheit, fahrenheit);
        if (_s.Fahrenheit != fahrenheit) { _s.Fahrenheit = fahrenheit; Changed(); }
        foreach (var r in _readings) ShowFigure(r);
    }

    /// <summary>Shows the right part of the page, and reads only while it is open.</summary>
    void ShowSensors()
    {
        bool on = SensorsOn;
        Sense.IsChecked = on;
        SensorsOff.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        SensorsLive.Visibility = on && _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        string note = !on ? "" : _misses > 1 ? "The helper that reads the sensors isn't answering. Switch it off and on again in Settings."
            : _rows.Count == 0 ? "Reading the sensors…"
            : !_demo && !SmBus.DriverInstalled ? "CPU, motherboard and case fans also need the free PawnIO driver, from pawnio.eu." : "";
        SensorsNote.Text = note;
        SensorsNote.Visibility = note == "" ? Visibility.Collapsed : Visibility.Visible;
        if (_demo) return;
        if (on && PageSensors.IsVisible) _feed.Start(); else _feed.Stop();
    }

    void ShowReadings(IReadOnlyList<Reading> all, double at)
    {
        // Keep a fan once it has been seen turning, so one that stops doesn't vanish.
        _readings = [.. all.Where(r => _rows.ContainsKey(r.Id) || !SensorFeed.MayBeEmpty(r))];
        foreach (var gone in _rows.Keys.Except(_readings.Select(r => r.Id)).ToList())
        {
            ((Panel)_rows[gone].Box.Parent).Children.Remove(_rows[gone].Box);
            _rows.Remove(gone);
        }
        foreach (var r in _readings)
        {
            if (!_rows.ContainsKey(r.Id)) AddRow(r);
            _rows[r.Id].Trace.Add(at, r.Value);
            ShowFigure(r);
        }
        TempsPart.Visibility = Temps.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FansPart.Visibility = Fans.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void AddRow(Reading r)
    {
        var name = new TextBlock { Text = r.Name, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis };
        var figure = new TextBlock { Style = (Style)FindResource("Figure"), FontSize = 24, VerticalAlignment = VerticalAlignment.Bottom };
        var unit = new TextBlock { Style = (Style)FindResource("Quiet"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new(4, 0, 0, 3) };
        var value = new StackPanel { Orientation = Orientation.Horizontal, Children = { figure, unit } };
        DockPanel.SetDock(value, Dock.Right);
        var trace = new Trace(r.Fan ? 400 : 12);
        var box = new StackPanel { Margin = new(0, 0, 0, 16), Children = { new DockPanel { Children = { value, name } }, trace } };
        _rows[r.Id] = new(box, name, figure, unit, trace);
        var list = r.Fan ? Fans : Temps;
        // Same order as the readings, even when a fan starts later.
        int before = _readings.TakeWhile(o => o.Id != r.Id).Count(o => o.Fan == r.Fan && _rows.ContainsKey(o.Id));
        list.Children.Insert(before, box);
    }

    void ShowFigure(Reading r)
    {
        if (!_rows.TryGetValue(r.Id, out var row)) return;
        (row.Figure.Text, row.Unit.Text) = !r.Fan ? ($"{(_s.Fahrenheit ? r.Value * 1.8 + 32 : r.Value):0}", _s.Fahrenheit ? "°F" : "°C")
            : r.Value == 0 ? ("Stopped", "") : ($"{r.Value:N0}", "rpm");
        bool words = row.Unit.Text == "";
        (row.Figure.FontSize, row.Figure.Margin) = words ? (15, new Thickness(0, 0, 0, 3)) : (24, new Thickness());
        row.Unit.Visibility = words ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(row.Box, $"{r.Name}: {row.Figure.Text} {row.Unit.Text}");
    }

    async Task SwitchSensors(bool on)
    {
        if (_demo) { _demoSensors = on; ShowSensors(); return; }
        SensorsAdd.IsEnabled = false;
        await SwitchHelper(RamSticks.Enabled, on);
        SensorsAdd.IsEnabled = true;
        _misses = 0;
        ShowSensors();
    }

    /// <summary>Sets up the parts of the administrator helper that are wanted. Windows asks for permission.</summary>
    async Task SwitchHelper(bool ram, bool sensors)
    {
        Ram.IsEnabled = Sense.IsEnabled = false;
        _feed.Stop();
        try
        {
            string exe = System.IO.Path.Combine(AppContext.BaseDirectory, "ram", "Afterglow.RamHelper.exe");
            string what = !ram && !sensors ? "--uninstall" : "--install" + (ram ? " ram" : "") + (sensors ? " sensors" : "");
            using var p = Process.Start(new ProcessStartInfo(exe, what) { UseShellExecute = true, Verb = "runas" });
            await p!.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception) { } // permission declined
        RamSticks.RetryNow();
        Ram.IsChecked = RamSticks.Enabled;
        Ram.IsEnabled = SmBus.DriverInstalled;
        Sense.IsEnabled = true;
        ShowSensors();
    }

    internal void DemoSensorsOff() { _demoSensors = false; ShowSensors(); }

    /// <summary>For pictures and checks: two minutes of made-up readings.</summary>
    internal void DemoReadings()
    {
        for (int t = 0; t <= 120; t++)
        {
            double busy = 1 / (1 + Math.Exp((55 - t) / 6.0)) - 0.6 / (1 + Math.Exp((95 - t) / 6.0)), n = Math.Sin(t * 1.7) + Math.Sin(t * 0.61);
            ShowReadings([new("t1", "CPU", false, 38 + busy * 29 + n), new("t2", "Graphics card", false, 44 + busy * 12 + n * 0.3), new("t3", "Motherboard", false, 34 + busy),
                new("f1", "CPU fan", true, 752 + busy * 640 + n * 6), new("f2", "Chassis fan 2", true, 1115 + busy * 180 + n * 5), new("f3", "Chassis fan 3", true, 0), new("/gpu/fan/1", "Graphics card fans", true, 0)], t);
        }
        ShowSensors();
    }
}
