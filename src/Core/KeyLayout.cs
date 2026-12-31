namespace Afterglow.Core;

/// <summary>One key, measured in key widths from the top left.</summary>
public readonly record struct KeyCap(double X, double Y, double W, double H, CapColor Color);
public enum CapColor { Light, Dark, Red }

/// <summary>Where the keys really are on the user's 97-key Keychron with a knob, taken from a photo of it.</summary>
public static partial class KeyLayout
{
    public const double Width = 19.25, Height = 6.5;
    /// <summary>Lit keys in each row of the keyboard's own table. The layout is only right for a board that matches.</summary>
    public static readonly int[] RowCounts = [16, 18, 17, 17, 17, 12];

    /// <summary>In LED order: left to right, top to bottom.</summary>
    public static IReadOnlyList<KeyCap> Keys { get; } = Build();

    static List<KeyCap> Build()
    {
        var k = new List<KeyCap>();
        void Add(double x, double y, double w = 1, double h = 1, CapColor c = CapColor.Light) => k.Add(new(x, y, w, h, c));
        void Run(int n, double x, double y, CapColor c = CapColor.Light) { for (int i = 0; i < n; i++) Add(x + i, y, c: c); }
        const CapColor dark = CapColor.Dark;
        // Esc, F keys in fours, del home end
        Add(0, 0, c: CapColor.Red); Run(4, 2, 0); Run(4, 6.5, 0, dark); Run(4, 11, 0); Run(3, 15.25, 0, dark);
        // Numbers, backspace, top of the number pad
        Add(0, 1.25, c: dark); Run(12, 1, 1.25); Add(13, 1.25, 2, c: dark); Run(4, 15.25, 1.25);
        // Tab to backslash, 7 8 9
        Add(0, 2.25, 1.5, c: dark); Run(12, 1.5, 2.25); Add(13.5, 2.25, 1.5, c: dark); Run(3, 15.25, 2.25);
        // Caps to enter, 4 5 6, and the tall plus that starts a row higher
        Add(0, 3.25, 1.75, c: dark); Run(11, 1.75, 3.25); Add(12.75, 3.25, 2.25, c: CapColor.Red); Run(3, 15.25, 3.25); Add(18.25, 2.25, 1, 2);
        // Shift to shift, up, 1 2 3, tall enter
        Add(0, 4.25, 2.25, c: dark); Run(10, 2.25, 4.25); Add(12.25, 4.25, 1.75, c: dark); Add(14.25, 4.5); Run(3, 15.25, 4.25); Add(18.25, 4.25, 1, 2);
        // Bottom row, arrows set a little lower, 0 and point
        for (int i = 0; i < 3; i++) Add(i * 1.25, 5.25, 1.25, c: dark);
        Add(3.75, 5.25, 6.25); Run(3, 10, 5.25, dark); Run(3, 13.25, 5.5); Run(2, 16.25, 5.25);
        return k;
    }
}
