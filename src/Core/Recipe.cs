namespace Afterglow.Core;

public enum LayerKind { Particles, Twinkle, Waves, Flames, Clouds, Lightning, Pulse, Heartbeat, Halves }
public enum Heading { Down, Up, Left, Right, Around, Outward }

/// <summary>One moving part of a described look. All amounts run 0..100.</summary>
public sealed record Layer(LayerKind Kind, IReadOnlyList<Rgb> Colors)
{
    public Heading Direction { get; init; } = Heading.Down;
    public int Amount { get; init; } = 50;
    public int Speed { get; init; } = 40;
    public int Size { get; init; } = 30;
    public int Trail { get; init; }
    public int Sway { get; init; }
}

/// <summary>Where an LED sits in the room: across, down, how far round its own fan, and how wide its device is for its height.</summary>
public readonly record struct Spot(double X, double Y, double Turn, double Wide, bool Fan);

/// <summary>
/// A look made of layers over a background, as designed by the offline AI. Unlike the built-in effects it knows where
/// every LED really is, so snow falls down through the case and flames rise.
/// </summary>
public sealed record Recipe(string Name, IReadOnlyList<Rgb> Background, IReadOnlyList<Layer> Layers)
{
    /// <summary>Stands in for darkness on the keyboard, whose keys can't go dark one by one.</summary>
    public Rgb Keyboard { get; init; } = new(0, 30, 255);

    /// <param name="pace">Makes everything slower or faster, but never turns a flash into a strobe.</param>
    public Rgb[] Render(double seconds, IReadOnlyList<Spot> spots, bool canDim, double pace = 1)
    {
        var leds = new Rgb[spots.Count];
        for (int i = 0; i < leds.Length; i++)
        {
            var s = spots[i];
            var c = Blend(Background, s.Y);
            if (!canDim && Bright(c) < 0.25) c = Keyboard;
            for (int n = 0; n < Layers.Count; n++)
            {
                var (over, k) = Show(Layers[n], n, i, s, seconds * pace, seconds, pace);
                if (k > 0) c = c.Mix(over, Math.Min(1, k));
            }
            leds[i] = !canDim && Bright(c) < 0.15 ? Keyboard : c;
        }
        return leds;
    }

    static double Bright(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0;

    static (Rgb, double) Show(Layer l, int n, int led, Spot s, double t, double real, double pace)
    {
        double amount = l.Amount / 100.0, speed = l.Speed / 100.0, size = l.Size / 100.0;
        double rate = 0.04 + 1.1 * speed * speed; // crossings per second
        int seed = n * 1000;
        switch (l.Kind)
        {
            case LayerKind.Particles: return Particles(l, seed, s, t * rate, amount, size);
            case LayerKind.Twinkle:
            {
                double p = t * (0.15 + 1.6 * speed) + Scene.Hash(led, seed + 7);
                int beat = (int)Math.Floor(p);
                if (Scene.Hash(led + 31, seed + beat) > 0.06 + 0.8 * amount) return default;
                double g = Math.Sin(Math.PI * (p - beat));
                return (Pick(l.Colors, Scene.Hash(led + 77, seed + beat)), g * g);
            }
            case LayerKind.Waves:
            {
                var (u, _, _) = Along(l.Direction, s);
                // Round a fan a pattern has to meet itself, so only whole numbers of waves fit.
                double waves = 0.6 + 3 * (1 - size);
                if (l.Direction == Heading.Around) waves = Math.Max(1, Math.Round(waves * 0.8));
                double phase = u * waves - t * rate * 0.9;
                double crest = 0.5 + 0.5 * Math.Cos(2 * Math.PI * phase * (l.Colors.Count > 1 && amount < 0.9 ? l.Colors.Count : 1));
                return (Cycle(l.Colors, phase), amount >= 0.9 ? 1 : Math.Clamp(crest * 1.7 - (1 - amount) * 1.2, 0, 1));
            }
            case LayerKind.Flames:
            {
                double x = s.X * s.Wide * (3 + 6 * (1 - size)) + seed, y = s.Y * 2.2 + t * (0.6 + 5 * speed);
                double heat = Math.Clamp(0.7 * Scene.Noise(x, y) + 0.3 * Scene.Noise(x * 2.1 + 50, y * 1.9) + (s.Y - 0.5) * 0.7 + (amount - 0.5) * 0.7, 0, 1);
                return (Blend(l.Colors, heat), Math.Clamp(heat * 2.2 - 0.25, 0, 1));
            }
            case LayerKind.Clouds:
            {
                double z = 1 + 3.5 * (1 - size), go = t * (0.05 + 0.9 * speed), x = s.X * s.Wide * z + seed, y = s.Y * z;
                double a = 0.65 * Scene.Noise(x + go, y + go * 0.6) + 0.35 * Scene.Noise(x * 2 - go * 0.7 + 60, y * 2 + go);
                double b = Scene.Noise(x * 0.8 - go * 0.5 + 200, y * 0.8 + go * 0.4 + 30);
                a = Math.Clamp((a - 0.5) * 1.7 + 0.5, 0, 1);
                return (Blend(l.Colors, a), amount >= 0.9 ? 1 : Math.Clamp((b - 0.5) * 1.8 + amount * 1.2, 0, 1));
            }
            case LayerKind.Lightning:
            {
                double often = Math.Min(0.9, (0.35 + 0.5 * speed) * pace), p = real * often;
                int beat = (int)Math.Floor(p);
                double since = (p - beat) / often - 0.5 * Scene.Hash(beat, seed + 3);
                if (Scene.Hash(beat, seed + 5) > 0.15 + 0.7 * amount || since is < 0 or > 0.7) return default;
                double near = Math.Exp(-Math.Pow((s.X - Scene.Hash(beat, seed + 9)) / (0.2 + size), 2));
                double glow = Math.Exp(-since * 9) + (since > 0.2 ? 0.7 * Math.Exp(-(since - 0.2) * 8) : 0);
                return (Pick(l.Colors, Scene.Hash(beat, seed + 11)), glow * near);
            }
            case LayerKind.Pulse:
            {
                double p = real * Math.Min(2, (0.08 + 1.9 * speed * speed) * pace);
                int beat = (int)Math.Floor(p);
                double k = Math.Pow(0.5 - 0.5 * Math.Cos(2 * Math.PI * p), 1 + 2 * (1 - size));
                return (l.Colors[Mod(beat, l.Colors.Count)], k * (0.35 + 0.65 * amount));
            }
            case LayerKind.Heartbeat:
            {
                double p = real * Math.Min(1.4, (0.5 + 0.9 * speed) * pace);
                p -= Math.Floor(p);
                double k = Math.Exp(-Math.Pow((p - 0.12) / 0.06, 2)) + 0.75 * Math.Exp(-Math.Pow((p - 0.36) / 0.08, 2));
                return (l.Colors[0], k);
            }
            case LayerKind.Halves:
            {
                double p = real * Math.Min(2.4, (0.4 + 1.6 * speed) * pace);
                int beat = (int)Math.Floor(p);
                bool second = (s.Fan ? s.Turn >= 0.5 : s.X >= 0.5) ^ (beat % 2 != 0);
                double k = Math.Min(1, Math.Min(p - beat, 1 - (p - beat)) / 0.12);
                return (l.Colors[second ? l.Colors.Count - 1 : 0], k * (second && l.Colors.Count == 1 ? 0 : 1));
            }
            default: return default;
        }
    }

    static (Rgb, double) Particles(Layer l, int seed, Spot s, double t, double amount, double size)
    {
        var (u, v, longer) = Along(l.Direction, s);
        bool round = l.Direction == Heading.Around;
        double broad = l.Direction is Heading.Down or Heading.Up ? s.Wide : 1, radius = 0.035 + 0.17 * size, tail = radius + l.Trail / 100.0 * 0.6;
        int count = round ? 1 + (int)(amount * 4) : (int)Math.Ceiling((3 + 30 * amount) * (1 - 0.5 * size) * broad * longer);
        double most = 0;
        Rgb color = default;
        for (int m = 0; m < count; m++)
        {
            double pace = 0.75 + 0.5 * Scene.Hash(m, seed + 1), p = t * pace + Scene.Hash(m, seed + 2);
            int pass = (int)Math.Floor(p);
            double ahead, side = 0;
            if (round)
            {
                // Everything on a fan goes round at one speed, evenly spaced.
                double behind = t + (double)m / count - u;
                behind -= Math.Floor(behind);
                ahead = behind > 0.9 ? behind - 1 : behind;
                pass = m;
            }
            else
            {
                double room = tail + radius;
                ahead = ((p - pass) * (1 + 2 * room) - room - u) * longer;
                if (ahead < -radius * 3 || ahead > tail * 3) continue;
                double lane = Scene.Hash(m + 500, seed + pass) * broad + l.Sway / 100.0 * 0.14 * Math.Sin((p - pass) * 9 + m);
                side = v * broad - lane;
                if (Math.Abs(side) > radius * 3) continue;
            }
            double along = ahead / (ahead > 0 ? tail : radius);
            double k = Math.Exp(-along * along - side * side / (radius * radius));
            if (k <= most) continue;
            most = k;
            color = Pick(l.Colors, Scene.Hash(m + 900, seed + pass));
        }
        return (color, most < 0.02 ? 0 : most);
    }

    /// <summary>How far along a direction an LED is, 0..1, how far to the side, and the direction's length against the height.</summary>
    static (double U, double V, double Longer) Along(Heading d, Spot s) => d switch
    {
        Heading.Up => (1 - s.Y, s.X, 1),
        Heading.Right => (s.X, s.Y, s.Wide),
        Heading.Left => (1 - s.X, s.Y, s.Wide),
        Heading.Around => (s.Turn, 0, 1),
        Heading.Outward => (Math.Min(1, Math.Sqrt(Math.Pow((s.X - 0.5) * s.Wide, 2) + Math.Pow(s.Y - 0.5, 2)) / (0.7 * Math.Max(1, s.Wide * 0.75))), Math.Atan2(s.Y - 0.5, (s.X - 0.5) * s.Wide) / (2 * Math.PI) + 0.5, 1),
        _ => (s.Y, s.X, 1),
    };

    static int Mod(int a, int n) => (a % n + n) % n;
    static Rgb Pick(IReadOnlyList<Rgb> c, double k) => c[Math.Min(c.Count - 1, (int)(k * c.Count))];
    static Rgb Blend(IReadOnlyList<Rgb> c, double k)
    {
        if (c.Count == 0) return Rgb.Black;
        k = Math.Clamp(k, 0, 1) * (c.Count - 1);
        int i = Math.Min(c.Count - 1, (int)k);
        return i == c.Count - 1 ? c[i] : c[i].Mix(c[i + 1], k - i);
    }
    static Rgb Cycle(IReadOnlyList<Rgb> c, double k)
    {
        k = (k - Math.Floor(k)) * c.Count;
        int i = (int)k % c.Count;
        return c[i].Mix(c[(i + 1) % c.Count], k - Math.Floor(k));
    }

    /// <summary>Where a zone's LEDs are, matching the picture of the case. A port nobody has matched yet counts as the front fans.</summary>
    public static Spot[] Places(Zone zone, int count, IReadOnlyList<Part>? parts, int fanLeds, int frontFans = 3)
    {
        var at = new Spot[count];
        for (int i = 0; i < count; i++)
        {
            if (zone.Points is { } p) { var (x, y) = i < p.Count ? p[i] : (0.5, 0.5); at[i] = new(x, y, x, 3, false); continue; }
            double k = count > 1 ? (double)i / (count - 1) : 0;
            if (zone.What is Thing.Gpu) { at[i] = new(0.07 + 0.55 * k, 0.54, k, 1, false); continue; }
            if (zone.What is Thing.Board) { at[i] = new(0.135, 0.12 + 0.28 * k, k, 1, false); continue; }
            if (zone.What is not (Thing.Port or Thing.Ram)) { at[i] = new(count > 1 ? k : 0.5, 0.5, k, 1, false); continue; }
            if (zone.What == Thing.Ram) { at[i] = new(zone.OptIn ? 0.54 + Math.Min(zone.Nth, 3) * 0.035 : zone.Id.EndsWith('2') ? 0.6 : 0.54, 0.14 + 0.3 * k, k, 1, false); continue; }
            var part = parts is { Count: > 0 } ? parts[0] : Part.Front;
            if (part == Part.Strip)
            {
                // Down the front edge, then back along the bottom.
                double d = k * 1.5;
                at[i] = d < 0.65 ? new(0.895, 0.14 + d, k, 1, false) : new(0.895 - (d - 0.65), 0.83, k, 1, false);
                continue;
            }
            int each = Math.Max(1, fanLeds), fan = i / each % Math.Max(1, frontFans);
            var front = FrontFan(fan, frontFans);
            if (part == Part.Top) { at[i] = new(0.17 + 0.6 * k, 0.12, k, 1, false); continue; }
            var (cx, cy, r) = part switch { Part.Pump => (0.3, 0.3, 0.07), Part.Cpu => (0.375, 0.3, 0.125), Part.Rear => (0.1, 0.25, 0.115), _ => (0.86, front.Y, front.R) };
            double turn = (i % each + 0.5) / each, a = turn * 2 * Math.PI;
            at[i] = new(cx + Math.Sin(a) * r * 0.75, cy - Math.Cos(a) * r * 0.75, turn, 1, true);
        }
        return at;
    }

    /// <summary>Height and size of a front fan, counted from the bottom.</summary>
    public static (double Y, double R) FrontFan(int i, int of) => of >= 3 ? (0.805 - i * 0.29, 0.138) : of == 2 ? (0.66 - i * 0.32, 0.153) : (0.5, 0.153);

    /// <summary>One lap across, for small samples.</summary>
    public static Spot[] Row(int count) => [.. Enumerable.Range(0, count).Select(i => new Spot((double)i / count, 0.55, (double)i / count, 2, true))];
}
