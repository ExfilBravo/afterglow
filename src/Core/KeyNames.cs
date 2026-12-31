namespace Afterglow.Core;

/// <summary>Works out what a keyboard looks like from the names of its keys, for boards nobody has photographed.</summary>
public static partial class KeyLayout
{
    public readonly record struct Board(IReadOnlyList<(double X, double Y)> Points, IReadOnlyList<KeyCap>? Caps, IReadOnlyList<int>? CapLeds);

    /// <summary>Where each key sits on a full-size board with the US layout.</summary>
    static readonly Dictionary<string, KeyCap> Full = BuildFull();

    static Dictionary<string, KeyCap> BuildFull()
    {
        var k = new Dictionary<string, KeyCap>();
        void Add(string name, double x, double y, double w = 1, double h = 1, CapColor c = CapColor.Light) => k[name] = new(x, y, w, h, c);
        void Run(double x, double y, params string[] names) { foreach (var n in names) Add(n, x++, y); }
        const CapColor dark = CapColor.Dark;
        void Dark(double x, double y, params string[] names) { foreach (var n in names) Add(n, x++, y, c: dark); }
        Add("Escape", 0, 0, c: dark); Run(2, 0, "F1", "F2", "F3", "F4"); Dark(6.5, 0, "F5", "F6", "F7", "F8"); Run(11, 0, "F9", "F10", "F11", "F12"); Dark(15.25, 0, "Print Screen", "Scroll Lock", "Pause/Break");
        Run(0, 1.25, "`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "="); Add("Backspace", 13, 1.25, 2, c: dark); Dark(15.25, 1.25, "Insert", "Home", "Page Up"); Dark(18.5, 1.25, "Num Lock", "Number Pad /", "Number Pad *", "Number Pad -");
        Add("Tab", 0, 2.25, 1.5, c: dark); Run(1.5, 2.25, "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]"); Add("\\", 13.5, 2.25, 1.5); Dark(15.25, 2.25, "Delete", "End", "Page Down"); Run(18.5, 2.25, "Number Pad 7", "Number Pad 8", "Number Pad 9"); Add("Number Pad +", 21.5, 2.25, 1, 2, dark);
        Add("Caps Lock", 0, 3.25, 1.75, c: dark); Run(1.75, 3.25, "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'"); Add("Enter", 12.75, 3.25, 2.25, c: dark); Run(18.5, 3.25, "Number Pad 4", "Number Pad 5", "Number Pad 6");
        Add("Left Shift", 0, 4.25, 2.25, c: dark); Run(2.25, 4.25, "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/"); Add("Right Shift", 12.25, 4.25, 2.75, c: dark); Dark(16.25, 4.25, "Up Arrow"); Run(18.5, 4.25, "Number Pad 1", "Number Pad 2", "Number Pad 3"); Add("Number Pad Enter", 21.5, 4.25, 1, 2, dark);
        for (int i = 0; i < 3; i++) Add(new[] { "Left Control", "Left Windows", "Left Alt" }[i], i * 1.25, 5.25, 1.25, c: dark);
        Add("Space", 3.75, 5.25, 6.25);
        for (int i = 0; i < 4; i++) Add(new[] { "Right Alt", "Right Windows", "Menu", "Right Control" }[i], 10 + i * 1.25, 5.25, 1.25, c: dark);
        Dark(15.25, 5.25, "Left Arrow", "Down Arrow", "Right Arrow"); Add("Number Pad 0", 18.5, 5.25, 2); Run(20.5, 5.25, "Number Pad .");
        return k;
    }

    /// <summary>A keyboard that lights a few areas, not single keys: the usual keys, each showing its area's LED.</summary>
    public static Board Areas(int leds)
    {
        var caps = Full.Values.OrderBy(k => k.Y).ThenBy(k => k.X).ToList();
        double wide = caps.Max(k => k.X + k.W);
        return new([.. Enumerable.Range(0, leds).Select(i => ((i + 0.5) / leds, 0.5))], caps, [.. caps.Select(k => Math.Min(leds - 1, (int)((k.X + k.W / 2) / wide * leds)))]);
    }

    /// <param name="names">Each LED's name, like "Key: A".</param>
    /// <param name="map">Rows and columns of LED numbers, -1 where there's nothing.</param>
    public static Board From(ReadOnlySpan<string> names, int[,] map)
    {
        int n = names.Length;
        var key = new string[n];
        for (int i = 0; i < n; i++) key[i] = names[i].StartsWith("Key: ") ? names[i][5..] : "";
        var cell = new (int X, int Y)?[n];
        for (int y = 0; y < map.GetLength(0); y++) for (int x = 0; x < map.GetLength(1); x++) if (map[y, x] is >= 0 and var led && led < n) cell[led] ??= (x, y);

        bool iso = key.Contains("\\ (ISO)") || key.Contains("Enter (ISO)");
        var at = new KeyCap?[n];
        var used = new HashSet<string>();
        for (int i = 0; i < n; i++)
        {
            string k = key[i] == "\\ (ANSI)" ? "\\" : key[i];
            if (!used.Add(k)) continue;
            if (k == "Enter (ISO)") at[i] = new(13.75, 2.25, 1.25, 2, CapColor.Dark);
            else if (k == "\\ (ISO)") at[i] = new(1.25, 4.25, 1, 1, CapColor.Light);
            else if (k == "#" && iso) at[i] = new(12.75, 3.25, 1, 1, CapColor.Light);
            else if (Full.TryGetValue(k, out var cap)) at[i] = k == "Left Shift" && iso ? cap with { W = 1.25 } : k == "Enter" && iso ? new(13.75, 2.25, 1.25, 2, CapColor.Dark) : cap;
        }
        // Boards without a row of F keys have Escape where the ` would be.
        if (!used.Contains("F1") && !used.Contains("`") && Array.IndexOf(key, "Escape") is >= 0 and var esc) at[esc] = Full["`"] with { Color = CapColor.Dark };
        Share(["Right Alt", "Right Windows", "Right Fn", "Menu", "Right Control"], 10, 5);
        Share(["Left Control", "Left Fn", "Left Windows", "Left Alt"], 0, 3.75);

        // Too few known keys to trust it: show the plain grid the device describes.
        if (at.Count(a => a != null) < n * 0.6) return new(Grid(), null, null);

        // Keys with other names, on boards for other languages, go right after the key on their left.
        foreach (int i in Enumerable.Range(0, n).Where(i => at[i] == null && cell[i] != null && key[i] != "").OrderBy(i => cell[i]!.Value.X))
        {
            var (x, y) = cell[i]!.Value;
            int left = Enumerable.Range(0, n).Where(j => at[j] != null && cell[j] is { } c && c.Y == y && c.X < x).OrderByDescending(j => cell[j]!.Value.X).FirstOrDefault(-1);
            if (left < 0) continue;
            var spot = new KeyCap(at[left]!.Value.X + at[left]!.Value.W, at[left]!.Value.Y, 1, 1, CapColor.Light);
            if (spot.X + 1 <= 15.01 && !at.Any(a => a is { } o && o.X < spot.X + 0.99 && o.X + o.W > spot.X + 0.01 && o.Y < spot.Y + 0.99 && o.Y + o.H > spot.Y + 0.01)) at[i] = spot;
        }

        // Anything left, like media keys and light bars, goes in a thin row at the top right.
        var rest = Enumerable.Range(0, n).Where(i => at[i] == null).ToList();
        double x0 = at.Min(a => a?.X ?? 99), x1 = at.Max(a => a is { } o ? o.X + o.W : 0), y0 = at.Min(a => a?.Y ?? 99);
        double each = Math.Min(1, (x1 - x0) / Math.Max(1, rest.Count));
        for (int r = 0; r < rest.Count; r++) at[rest[r]] = new(x1 - (rest.Count - r) * each, y0 - 0.7, each, 0.5, CapColor.Dark);
        if (rest.Count > 0) y0 -= 0.7;
        var caps = at.Select(a => a!.Value with { X = a!.Value.X - x0, Y = a.Value.Y - y0 }).ToList();
        double wide = caps.Max(c => c.X + c.W), high = caps.Max(c => c.Y + c.H);
        return new([.. caps.Select(c => ((c.X + c.W / 2) / wide, (c.Y + c.H / 2) / high))], caps, null);

        // Boards differ in which of these they have, so the ones present share the space.
        void Share(string[] row, double from, double width)
        {
            var has = row.Select(k => Array.IndexOf(key, k)).Where(i => i >= 0).ToList();
            if (has.Count == 0) return;
            for (int j = 0; j < has.Count; j++) at[has[j]] = new(from + width * j / has.Count, 5.25, width / has.Count, 1, CapColor.Dark);
        }

        List<(double, double)> Grid()
        {
            int h = map.GetLength(0), w = map.GetLength(1);
            return [.. Enumerable.Range(0, n).Select(i => cell[i] is { } c ? (w > 1 ? c.X / (w - 1.0) : 0.5, h > 1 ? c.Y / (h - 1.0) : 0.5) : ((i + 0.5) / n, 0.0))];
        }
    }
}
