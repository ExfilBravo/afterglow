using System.Windows;
using System.Windows.Threading;
using Afterglow.Core;

namespace Afterglow;

/// <summary>The "new version" button beside the app's name, and its switch in Settings.</summary>
public partial class MainWindow
{
    readonly DispatcherTimer _updates = new() { Interval = TimeSpan.FromSeconds(30) };
    bool _checking;

    void SetUpUpdates()
    {
        UpdateCheck.IsChecked = _s.CheckUpdates;
        UpdateCheck.Click += (_, _) => { _s.CheckUpdates = UpdateCheck.IsChecked == true; ShowUpdate(); Changed(); };
        UpdateNow.Click += async (_, _) => await LookForUpdate(true);
        UpdateNotice.Click += (_, _) => { if (!_demo && _s.NewestVersion is { } v) OpenPage(Updates.Page(v)); };
        ShowUpdate();
        if (_demo) return;
        // Soon after starting, then hourly to see whether a day has passed: the app may run for weeks.
        _updates.Tick += async (_, _) =>
        {
            _updates.Interval = TimeSpan.FromHours(1);
            var since = DateTime.UtcNow - _s.LastUpdateCheck;
            if (_s.CheckUpdates && (since > TimeSpan.FromDays(1) || since < TimeSpan.Zero)) await LookForUpdate(false);
        };
        _updates.Start();
    }

    async Task LookForUpdate(bool asked)
    {
        if (_checking || _demo) return;
        _checking = true;
        UpdateNow.IsEnabled = false;
        if (asked) UpdateText.Text = "Checking…";
        string? found = await Updates.Newest();
        _checking = false;
        UpdateNow.IsEnabled = true;
        _s.LastUpdateCheck = DateTime.UtcNow; // even when it failed, so it stays at one try a day
        if (found != null) _s.NewestVersion = found;
        Changed();
        ShowUpdate(!asked ? null : found == null ? "Couldn't reach GitHub. Try again later." : Updates.Newer(found, Version) ? null : "You have the newest version.");
    }

    void ShowUpdate(string? say = null)
    {
        bool newer = Updates.Newer(_s.NewestVersion, Version);
        UpdateNotice.Visibility = newer && _s.CheckUpdates ? Visibility.Visible : Visibility.Collapsed;
        if (newer) UpdateNotice.Content = $"Version {Updates.Say(_s.NewestVersion!)} is out";
        UpdateText.Text = say ?? (newer ? $"Version {Updates.Say(_s.NewestVersion!)} is out. Press the button beside Afterglow's name to see what's new."
            : "Asks GitHub once a day which version is newest. It sends nothing about your PC, and you choose whether to download.");
        if (say == null && newer && !_s.CheckUpdates) UpdateText.Text = $"Version {Updates.Say(_s.NewestVersion!)} is out. Turn this on to get a button for it.";
    }

    static void OpenPage(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
