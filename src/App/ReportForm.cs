using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Afterglow.Core;
using Microsoft.Win32;

namespace Afterglow;

/// <summary>The "Report a problem" form in Settings.</summary>
public partial class MainWindow
{
    internal static readonly string CrashFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Afterglow", "crash.txt");
    static string Version => typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    string? _crash;
    string _details = "";
    string? _opened; // the last link, for the self-check

    /// <summary>Kept on this PC, and offered in a report at the next start.</summary>
    internal static void NoteCrash(Exception e)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashFile)!);
            File.WriteAllText(CrashFile, Report.Clean($"{Version}: {e}"));
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    void SetUpReport()
    {
        AboutText.Text = $"Afterglow {Updates.Say(Version)}";
        ReportOpen.Click += (_, _) => { if (ReportForm.IsVisible) CloseReport(); else OpenReport(); };
        LightsReport.Click += (_, _) => OpenReport();
        ReportWords.TextChanged += (_, _) => ReportGo.IsEnabled = ReportWords.Text.Trim() != "";
        ReportCancel.Click += (_, _) => CloseReport();
        ReportGo.Click += (_, _) => SendReport();
        ReportCopy.Click += (_, _) => ReportNote.Text = Copy(Report.Text(ReportWords.Text, _details)) ? "Copied." : "Another program is using the clipboard. Try again.";
        CloseReport();
        if (_demo || !File.Exists(CrashFile)) return;
        try { _crash = File.ReadAllText(CrashFile); File.Delete(CrashFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, OpenReport);
    }

    internal void OpenReport()
    {
        OpenTab(3);
        _details = Describe();
        ReportDetails.Text = _details;
        ReportForm.Visibility = Visibility.Visible;
        ReportOpen.Visibility = Visibility.Collapsed;
        ReportGo.IsEnabled = ReportWords.Text.Trim() != "";
        ReportNote.Text = _crash != null ? "Afterglow closed unexpectedly last time. Say what you were doing, if you remember. What it noted is in the details." : "";
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            ReportWords.Focus();
            UpdateLayout();
            // The whole form, not just the box being typed in.
            Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset + ReportHead.TransformToAncestor(Scroll).Transform(new(0, 0)).Y - 20);
        });
    }

    void CloseReport()
    {
        ReportForm.Visibility = Visibility.Collapsed;
        ReportOpen.Visibility = Visibility.Visible;
    }

    /// <summary>What helps to find the problem. No names, folders or serial numbers; described looks stay private too.</summary>
    string Describe()
    {
        var b = new StringBuilder();
        b.Append($"- Afterglow {Version}, Windows {Environment.OSVersion.Version}\n");
        if (!_demo)
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
                b.Append($"- Motherboard: {k?.GetValue("BaseBoardManufacturer")} {k?.GetValue("BaseBoardProduct")}\n");
        var rig = _s.Rig(_engine.Zones);
        b.Append($"- Effect: {_s.Scene.Effect}, brightness {_s.Scene.Brightness:P0}, speed {_s.Scene.Speed:P0}, {_s.Scene.Flow}\n");
        b.Append($"- Picture: {rig.Case} case, {rig.FrontFans} front fans, {(rig.Liquid ? "liquid" : "air")} cooler\n");
        var it = _demo ? null : OpenRgb.Current;
        if (_s.Away.On) b.Append($"- Keyboard on wireless: saved {_s.Away.Saved}, came back with {_s.Away.Found}\n");
        b.Append($"- OpenRGB: {(!_s.OpenRgb ? "switched off" : it != null ? "connected" : "not found")}\n");
        if (it is { CannotAnimate.Count: > 0 }) b.Append($"- Left out: {string.Join(", ", it.CannotAnimate)}\n");
        if (!_demo && (AsusLighting.Running || AsusLighting.Enabled)) b.Append("- Armoury Crate's lighting service is on\n");
        b.Append("\nLights:\n").Append(Report.Lights(_engine.Zones, _s.For));
        if (Report.Problems is { Count: > 0 } went) b.Append("\nRecent device problems:\n").Append(string.Concat(went.Select(p => $"- {p}\n")));
        if (_crash != null) b.Append($"\nLast crash:\n```\n{_crash.Trim()}\n```\n");
        return Report.Clean(b.ToString());
    }

    void SendReport()
    {
        var (url, cut) = Report.Link(ReportWords.Text, _details);
        bool copied = cut && Copy(Report.Text(ReportWords.Text, _details));
        _opened = url;
        try { if (!_demo) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ReportNote.Text = "Your browser didn't open. Press Copy, then paste it at github.com/ExfilBravo/afterglow/issues.";
            return;
        }
        ReportNote.Text = !cut ? "Opened in your browser. Nothing is posted until you press Create there."
            : copied ? "Opened in your browser. It was too long for the link, so the full report is copied: paste it in, then press Create."
            : "Opened in your browser, but shortened. Press Copy, paste the full report in, then press Create.";
    }

    bool Copy(string text)
    {
        if (_demo) return true;
        try { Clipboard.SetText(text); return true; }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }

    internal void DemoReport(string words) { OpenReport(); ReportWords.Text = words; }
}
