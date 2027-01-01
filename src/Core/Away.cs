using System.Text.Json.Serialization;
using Fx = Afterglow.Core.Effect;

namespace Afterglow.Core;

/// <summary>One of a Keychron keyboard's own effects, with its settings as the keyboard counts them (0..255).</summary>
public readonly record struct BoardLook(byte Effect, byte Brightness, byte Speed, byte Hue, byte Saturation)
{
    // Numbers on boards whose list ends with per-key colour (23) and mixed (24), which is what Keychron builds.
    public const byte Solid = 1, Breathing = 2, Spiral = 3, CycleAll = 4, CycleAcross = 5, PixelRain = 15;

    public override string ToString() => $"{Effect} {Brightness} {Speed} {Hue} {Saturation}";

    public static BoardLook? Parse(string? s)
    {
        var p = (s ?? "").Split(' ');
        var v = new byte[5];
        if (p.Length != 5) return null;
        for (int i = 0; i < 5; i++) if (!byte.TryParse(p[i], out v[i])) return null;
        return new(v[0], v[1], v[2], v[3], v[4]);
    }

    /// <summary>The same but for brightness, which the keyboard scales to its own limit and back, losing a step or so.</summary>
    public bool Matches(BoardLook o) => this with { Brightness = 0 } == o with { Brightness = 0 } && Math.Abs(Brightness - o.Brightness) <= 3;

    /// <summary>What it looks like, for a sentence.</summary>
    public string Say => Brightness == 0 ? "dark" : Effect switch
    {
        Solid => "one steady colour",
        Breathing => "one colour, breathing",
        Spiral => "one colour, swirling",
        CycleAll => "one colour at a time, changing",
        CycleAcross => "a moving rainbow",
        PixelRain => "keys lighting up in random colours",
        _ => "its own effect",
    };

    /// <summary>The closest the keyboard can do by itself to a look.</summary>
    /// <param name="fullList">False when the keyboard's effects aren't the list above, so only a steady colour is certain.</param>
    public static BoardLook Closest(Scene s, bool on, bool fullList = true)
    {
        double rate = 0.04 + s.Speed * s.Speed * 0.9; // cycles per second, as in Scene.Render
        static byte B(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        // How the keyboard turns its speed setting into time, which differs from effect to effect.
        byte cycle = B(4 * (rate * 65.536 - 1)), breath = B(rate * 262), spiral = B(rate * 131);
        BoardLook Of(byte effect, Rgb c, byte speed)
        {
            var (h, sat, v) = c.ToHsv();
            return new(effect, B(v * s.Brightness * 255), speed, (byte)(int)(h * 256), B(sat * 255));
        }
        var any = new Rgb(255, 0, 0); // for effects that pick their own colours
        var look = !on ? new(Solid, 0, 127, 0, 255) : s.Effect switch
        {
            Fx.Off => new(Solid, 0, 127, 0, 255),
            Fx.Solid or Fx.Sparkle => Of(Solid, s.Color, 127),
            Fx.Breathing => Of(Breathing, s.Color, breath),
            Fx.Rainbow => Of(CycleAcross, any, cycle),
            Fx.Cycle => Of(s.Flow == Flow.Through ? CycleAll : CycleAcross, any, cycle),
            Fx.Wash => Of(CycleAll, any, cycle),
            Fx.Comet or Fx.Wave or Fx.Chase => Of(Spiral, s.Color, spiral),
            Fx.Fire => Of(Spiral, new(255, 70, 0), spiral),
            Fx.Aurora => Of(Breathing, new(0, 255, 150), breath),
            Fx.Meteors => Of(PixelRain, any, 127),
            Fx.Custom when s.Recipe is { } r => Made(r),
            _ => Of(Solid, s.Color, 127),
        };
        return fullList || look.Effect == Solid ? look : Of(Solid, look.Effect is CycleAll or CycleAcross or PixelRain ? s.Color : Rgb.FromHsv(look.Hue / 256.0, look.Saturation / 255.0, 1), 127);

        BoardLook Made(Recipe r)
        {
            var main = r.Layers.Count > 0 ? r.Layers[0] : null;
            var color = main is { Colors.Count: > 0 } ? main.Colors[0] : r.Keyboard;
            return main?.Kind switch
            {
                LayerKind.Flames => Of(Spiral, color, spiral),
                LayerKind.Pulse or LayerKind.Heartbeat => Of(Breathing, color, breath),
                // Flakes, stars and clouds pass over the keys' own background colour, so that is what stays.
                _ => Of(Breathing, r.Keyboard, breath),
            };
        }
    }
}

/// <summary>What has been put in the keyboard's own memory for when it is off the cable. Kept with the settings.</summary>
public sealed class Away
{
    public bool On { get; set; }
    /// <summary>The effect the keyboard had before we first saved one, to put back.</summary>
    public string? Own { get; set; }
    /// <summary>What we last saved.</summary>
    public string? Saved { get; set; }
    /// <summary>What the keyboard was showing when it last came back to the cable.</summary>
    public string? Found { get; set; }
    /// <summary>Raised on a worker thread.</summary>
    [JsonIgnore] public Action? Changed { get; set; }
}
