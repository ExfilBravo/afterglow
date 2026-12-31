using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Afterglow;

public enum ThemeChoice { Windows, Light, Dark }

/// <summary>The app's own colours. They stay neutral, so the only strong colour on screen comes from the lights.</summary>
public static class Theme
{
    public static bool Dark { get; private set; } = true;
    public static event Action? Changed;

    static readonly (string Key, string Dark, string Light)[] Colours =
    [
        ("Ground", "#131417", "#E6E7E9"),   // behind the PC
        ("Panel", "#1A1C20", "#F4F4F3"),    // controls
        ("Raised", "#25282D", "#FFFFFF"),   // boxes and buttons
        ("Hover", "#30343A", "#E9EAEC"),
        ("Line", "#2C2F35", "#D3D5D9"),
        ("Edge", "#6A6F79", "#878C95"),     // outlines of things you can use
        ("Ink", "#EFEDE8", "#17181B"),
        ("Muted", "#A3A6AD", "#575B63"),
        ("OnInk", "#131417", "#FFFFFF"),
        ("Case", "#0B0C0E", "#FBFBFA"),
        ("CaseLine", "#2A2D32", "#C9CCD1"),
        ("Fan", "#17191C", "#EEEFF0"),
        ("Blade", "#202327", "#DFE1E4"),
        ("Unlit", "#2B2E33", "#CDD0D5"),
    ];

    public static Color Get(string key)
    {
        var c = Colours.First(c => c.Key == key);
        return (Color)ColorConverter.ConvertFromString(Dark ? c.Dark : c.Light);
    }

    public static SolidColorBrush Brush(string key) => (SolidColorBrush)Application.Current.Resources[key];

    public static void Use(ThemeChoice choice)
    {
        Dark = choice == ThemeChoice.Dark || choice == ThemeChoice.Windows && WindowsIsDark();
        foreach (var c in Colours)
        {
            var b = new SolidColorBrush(Get(c.Key));
            b.Freeze();
            Application.Current.Resources[c.Key] = b;
        }
        Changed?.Invoke();
    }

    static bool WindowsIsDark()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("AppsUseLightTheme") is 0;
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);

    /// <summary>Tells Windows which shade of window border to draw.</summary>
    public static void Frame(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        int dark = Dark ? 1 : 0;
        if (h != IntPtr.Zero) _ = DwmSetWindowAttribute(h, 20, ref dark, 4);
    }
}
