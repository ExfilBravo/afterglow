using System.Windows;
using Afterglow.Core;

namespace Afterglow;

/// <summary>The switch in Settings for keeping a similar look in a Keychron keyboard while it is on wireless.</summary>
public partial class MainWindow
{
    void SetUpAway()
    {
        UseAway.Click += (_, _) => { _s.Away.On = UseAway.IsChecked == true; ShowAway(); Changed(); };
        _s.Away.Changed = () => Dispatcher.BeginInvoke(() => { ShowAway(); Changed(); });
        ShowAway();
    }

    void ShowAway()
    {
        var board = _engine.Zones.FirstOrDefault(z => z.Id == "keychron");
        AwayCard.Visibility = board != null || _s.Away.On ? Visibility.Visible : Visibility.Collapsed;
        UseAway.IsChecked = _s.Away.On;
        string look = board != null ? BoardLook.Closest(_s.Scene, _s.For(board).On).Say : BoardLook.Parse(_s.Away.Saved)?.Say ?? "its own effect";
        AwayText.Text = !_s.Away.On
            ? "Afterglow can't reach the keyboard on Bluetooth or its wireless receiver. This saves the closest built-in effect to the keyboard, so it still has a similar look."
              + (_s.Away.Saved != null ? " Its own effect goes back the next time it's on the cable." : "")
            : $"On wireless it will show: {look}. Saved to the keyboard a few seconds after you change the look. Turn this off on the cable to get its own effect back.";
    }
}
