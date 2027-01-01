namespace Afterglow.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Black = new(0, 0, 0);
    public static readonly Rgb White = new(255, 255, 255);

    public Rgb Mix(Rgb other, double k) => new(To(R + (other.R - R) * k), To(G + (other.G - G) * k), To(B + (other.B - B) * k));
    public Rgb Scale(double k) => new(To(R * k), To(G * k), To(B * k));
    static byte To(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);

    /// <summary>All components 0..1; hue wraps.</summary>
    public static Rgb FromHsv(double h, double s, double v)
    {
        h = (h - Math.Floor(h)) * 6;
        double F(double n) { double k = (n + h) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
        return new(To(F(5) * 255), To(F(3) * 255), To(F(1) * 255));
    }

    public (double H, double S, double V) ToHsv()
    {
        double r = R / 255.0, g = G / 255.0, b = B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        double h = d == 0 ? 0 : max == r ? (g - b) / d : max == g ? 2 + (b - r) / d : 4 + (r - g) / d;
        h /= 6;
        return (h < 0 ? h + 1 : h, max == 0 ? 0 : d / max, max);
    }

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    public static bool TryParse(string text, out Rgb c)
    {
        c = default;
        text = text.Trim().TrimStart('#');
        if (text.Length != 6 || !int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
        c = new((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
}

public enum Effect { Solid, Breathing, Rainbow, Cycle, Comet, Wave, Chase, Sparkle, Fire, Aurora, Meteors, Wash, Off, Custom }

/// <summary>Around: the pattern goes round every fan, LED by LED. Through: it runs through all lights as one path.</summary>
public enum Flow { Around, Through }

/// <summary>One device's place on a path shared by several: where it starts, how much it covers, and the LEDs before it.</summary>
public readonly record struct Span(double Start, double Length, int LedsBefore, int Zones)
{
    public static readonly Span Whole = new(0, 1, 0, 1);

    /// <summary>Places each item on the path in order, all with an equal share.</summary>
    public static Span At(IReadOnlyList<int> ledCounts, int index) =>
        new((double)index / ledCounts.Count, 1.0 / ledCounts.Count, ledCounts.Take(index).Sum(), ledCounts.Count);
}

/// <summary>What the lights should show. Brightness and speed run 0..1.</summary>
public sealed record Scene(Effect Effect, Rgb Color, double Brightness, double Speed)
{
    public static readonly Scene Default = new(Effect.Solid, new(255, 120, 40), 0.8, 0.4);

    /// <summary>Used by the two-colour effects.</summary>
    public Rgb Color2 { get; init; } = new(30, 80, 255);

    /// <summary>What <see cref="Effect.Custom"/> shows.</summary>
    public Recipe? Recipe { get; init; }
    /// <summary>A described look is made at this speed; the slider makes it slower or faster from there.</summary>
    public const double MadeAt = 0.4;

    /// <summary>Shows the described look, or nothing if there isn't one.</summary>
    public Rgb[] RenderRecipe(double seconds, IReadOnlyList<Spot> spots, bool canDim = true) =>
        Recipe == null ? new Rgb[spots.Count] : [.. Recipe.Render(seconds, spots, canDim, Math.Pow(2, (Speed - MadeAt) * 4)).Select(c => c.Scale(Brightness))];

    public Flow Flow { get; init; } = Flow.Around;
    /// <summary>LEDs in one fan, until the user sets it.</summary>
    public const int DefaultRing = 60;
    /// <summary>Speed is set as turns of a fan this size, which fixes the pace from LED to LED.</summary>
    const int PaceRing = 16;

    public Rgb[] Render(double seconds, Zone zone, int count, Span? span = null, int ring = DefaultRing) => Render(seconds, count, zone.Points, zone.CanDim, span, zone.Fixed ? count : ring);

    /// <param name="points">Where each LED sits, 0..1 across and down. Without it the LEDs are an even strip.</param>
    /// <param name="canDim">False when single LEDs can't go dark, so effects use a second colour instead.</param>
    /// <param name="ring">With <see cref="Flow.Around"/>, how many LEDs make one full turn.</param>
    public Rgb[] Render(double seconds, int count, IReadOnlyList<(double X, double Y)>? points = null, bool canDim = true, Span? span = null, int ring = DefaultRing)
    {
        // Devices that know their size, like a RAM stick, are one full turn whatever the fan size is.
        if (Flow == Flow.Through) ring = count; else span = null;
        ring = Math.Max(2, ring); // may be more than count: fitting it to the count would change the speed
        var place = span ?? Span.Whole;
        double repeats = Math.Max(1, place.Zones / 3.0); // keeps long paths from looking like one flat colour
        var leds = new Rgb[count];
        double rate = 0.04 + Speed * Speed * 0.9; // cycles per second
        double t = seconds * rate;
        // Speed is how fast light moves from LED to LED, so a bigger fan takes longer to go round, at the same pace.
        double turn = Flow == Flow.Around && points == null ? t * PaceRing / ring : t;
        for (int i = 0; i < count; i++)
        {
            var (pos, y) = points != null && i < points.Count ? points[i] : ((double)(i % ring) / ring, 0.5);
            int step = place.LedsBefore + (points != null ? (int)Math.Round(pos * 18 + y * 5) : i);
            double local = pos;
            pos = place.Start + pos * place.Length;
            double wide = pos * repeats;
            leds[i] = Effect switch
            {
                Effect.Solid => Color,
                Effect.Breathing => Color.Scale(0.04 + 0.96 * Math.Pow(0.5 - 0.5 * Math.Cos(t * 2 * Math.PI), 1.6)),
                Effect.Rainbow => Rgb.FromHsv(wide - turn, 1, 1),
                // Around a fan, every LED has its own colour and they all move on one LED at a time.
                Effect.Cycle => Rgb.FromHsv(Flow == Flow.Through ? t : points != null ? pos - Math.Floor(t * 17) / 17 : (double)Mod(i - (int)Math.Floor(turn * ring), ring) / ring, 1, 1),
                Effect.Comet => (canDim ? Rgb.Black : Color2).Mix(Color, 0.03 + 0.97 * Math.Pow(1 - Frac(turn - pos), 5)),
                Effect.Wave => Color.Mix(Color2, 0.5 + 0.5 * Math.Sin(2 * Math.PI * (wide * 1.5 + y * 0.4 - turn))),
                Effect.Chase => Mod(step - (int)Math.Floor(t * 12), 6) < 3 ? Color : Color2,
                Effect.Sparkle => Sparkle(place.LedsBefore + i, t * 3),
                Effect.Fire => Fire(place.LedsBefore + (points != null ? local * 7 : i * 0.35), y, t * 8),
                Effect.Aurora => Aurora(wide * 4, y, t * 2),
                Effect.Meteors => Meteors(pos, turn, canDim ? Rgb.Black : Color2),
                Effect.Wash => Wash(turn - pos),
                _ => Rgb.Black,
            };
            leds[i] = leds[i].Scale(Brightness);
        }
        return leds;
    }

    Rgb Sparkle(int led, double t)
    {
        double p = t + Hash(led, 7);
        int beat = (int)Math.Floor(p);
        if (Hash(led, beat) > 0.3) return Color;
        double s = Math.Sin(Math.PI * Frac(p));
        return Color.Mix(Color2, s * s);
    }

    /// <summary>Several comets at once, each with its own speed and a new colour on every pass.</summary>
    static Rgb Meteors(double pos, double t, Rgb background)
    {
        const double tail = 0.22;
        var c = background;
        for (int m = 0; m < 4; m++)
        {
            double p = t * (0.6 + 0.6 * Hash(m, 1)) + Hash(m, 2);
            int pass = (int)Math.Floor(p);
            double behind = (p - pass) * (1 + tail) - pos;
            if (behind < 0 || behind >= tail) continue;
            double k = 1 - behind / tail;
            c = c.Mix(Rgb.FromHsv(Hash(m + 10, pass), 0.95, 1), k * k);
        }
        return c;
    }

    /// <summary>A new colour sweeps along the path and replaces the last one.</summary>
    static Rgb Wash(double p)
    {
        int pass = (int)Math.Floor(p);
        static Rgb Of(int n) => Rgb.FromHsv(n * 0.618034, 1, 1);
        return Of(pass - 1).Mix(Of(pass), Math.Min(1, (p - pass) / 0.06));
    }

    static Rgb Fire(double x, double y, double t)
    {
        double heat = Math.Clamp(0.65 * Noise(x, t) + 0.35 * Noise(x * 2.3 + 40, t * 1.9) + (y - 0.5) * 0.5, 0, 1);
        return Rgb.FromHsv(0.12 * heat * heat, 1, 0.2 + 0.8 * heat);
    }

    static Rgb Aurora(double x, double y, double t)
    {
        double hue = 0.33 + 0.45 * Noise(x + y - t * 0.6, t * 0.5);
        return Rgb.FromHsv(hue, 0.95, 0.25 + 0.75 * Noise(x * 1.4 + 90, t + y));
    }

    /// <summary>Smooth random values, 0..1.</summary>
    internal static double Noise(double x, double y)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
        double S(double f) => f * f * (3 - 2 * f);
        double fx = S(x - xi), fy = S(y - yi);
        double top = Hash(xi, yi) * (1 - fx) + Hash(xi + 1, yi) * fx, low = Hash(xi, yi + 1) * (1 - fx) + Hash(xi + 1, yi + 1) * fx;
        return top * (1 - fy) + low * fy;
    }

    internal static double Hash(int a, int b)
    {
        uint h = unchecked((uint)a * 374761393u + (uint)b * 668265263u);
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        return (h ^ (h >> 16)) / (double)uint.MaxValue;
    }

    static int Mod(int a, int n) => (a % n + n) % n;
    static double Frac(double x) => x - Math.Floor(x);
}

/// <summary>What sort of thing a zone lights. A port is anything in the case that can be matched to fans or strips.</summary>
public enum Thing { Port, Ram, Keyboard, Gpu, Board, Mouse, Mat, Headset, Other }

/// <summary>A run of LEDs on a device that is lit as one strip.</summary>
public sealed record Zone(string Id, string Name, string Detail, int DefaultLeds, int MaxLeds)
{
    /// <summary>The device knows its own LED count.</summary>
    public bool Fixed { get; init; }
    /// <summary>False when single LEDs can't be dimmed or turned off.</summary>
    public bool CanDim { get; init; } = true;
    public IReadOnlyList<(double X, double Y)>? Points { get; init; }
    /// <summary>Exact key positions, where known.</summary>
    public IReadOnlyList<KeyCap>? Caps { get; init; }
    /// <summary>Which LED lights each key, when they aren't one to one.</summary>
    public IReadOnlyList<int>? CapLeds { get; init; }
    public Thing What { get; init; }
    /// <summary>Left completely alone until the user switches it on.</summary>
    public bool OptIn { get; init; }
    /// <summary>The device this is part of, when a device has several zones.</summary>
    public string? Device { get; init; }
    public string? DeviceName { get; init; }
    /// <summary>Which of several alike devices this is, from 0.</summary>
    public int Nth { get; init; }
    /// <summary>What this most likely lights, going by its name.</summary>
    public Part? Likely { get; init; }
    /// <summary>Start of the ids of lights that are this same hardware, reached another way.</summary>
    public string? Twin { get; init; }
}

public interface ILightDevice : IDisposable
{
    IReadOnlyList<Zone> Zones { get; }
    /// <summary>Shortest useful time between frames.</summary>
    int MinFrameMs { get; }
    void Send(Zone zone, Rgb[] leds);
    /// <summary>Called after every zone that changed has been sent.</summary>
    void EndFrame() { }
    /// <summary>A zone that is only used on request was switched off.</summary>
    void Release(Zone zone) { }
    /// <summary>Called after every frame with the scene, for devices that can keep a look of their own.</summary>
    void Settle(Scene scene, bool on) { }
}
