namespace Afterglow.Core;

/// <summary>The things in the case that a port can light.</summary>
public enum Part { Front, Cpu, Rear, Strip }

public sealed class ZoneSetting { public bool On { get; set; } = true; public int Leds { get; set; } public int? Order { get; set; }
    /// <summary>LEDs in one fan on this port.</summary>
    public int Ring { get; set; } = Scene.DefaultRing;
    /// <summary>What this port lights. Null until the user has said.</summary>
    public List<Part>? Parts { get; set; }
    /// <summary>LEDs in each fan, for the picture only. Eight fits a photo of the user's case.</summary>
    public int FanLeds { get; set; } = 8; }

/// <summary>Finds devices and keeps them showing the current scene.</summary>
public sealed class Engine : IDisposable
{
    sealed class Slot(string kind, Func<ILightDevice?> find)
    {
        public readonly string Kind = kind;
        public readonly Func<ILightDevice?> Find = find;
        public ILightDevice? Device;
        public long NextSearch;
        public readonly Dictionary<string, (Rgb[] Leds, long At)> Sent = [];
    }

    readonly Slot[] _slots;
    readonly Thread[] _threads;
    readonly long _start = Environment.TickCount64;
    readonly Func<Zone, ZoneSetting> _setting;
    volatile bool _stop;
    volatile Scene _scene = Scene.Default;
    volatile string? _flashZone;
    long _flashEnd;
    volatile Tuple<string, int>? _single;

    /// <summary>Lights one LED on a zone so its place can be seen. Null goes back to the scene.</summary>
    public (string Zone, int Led)? Single
    {
        get => _single is { } s ? (s.Item1, s.Item2) : null;
        set => _single = value is { } v ? Tuple.Create(v.Zone, v.Led) : null;
    }

    static Rgb[] OneLed(Zone z, int led)
    {
        // Keys can't go dark, so there the one key is red among white ones.
        var leds = new Rgb[z.MaxLeds];
        Array.Fill(leds, z.CanDim ? Rgb.Black : Rgb.White);
        // The ones already passed stay blue, so progress is easy to see.
        if (z.CanDim) for (int i = 0; i < Math.Min(led, leds.Length); i++) leds[i] = new(0, 30, 110);
        if (led >= 0 && led < leds.Length) leds[led] = z.CanDim ? Rgb.White : new(255, 0, 0);
        return leds;
    }

    public Scene Scene { get => _scene; set => _scene = value; }
    public double Seconds => (Environment.TickCount64 - _start) / 1000.0;
    /// <summary>Raised on a worker thread when a device appears or goes away.</summary>
    public event Action? DevicesChanged;

    public Engine(Func<Zone, ZoneSetting> setting, params (string Kind, Func<ILightDevice?> Find)[] sources)
    {
        timeBeginPeriod(1); // Windows otherwise rounds short waits up to about 16 ms
        _setting = setting;
        _slots = [.. sources.Select(s => new Slot(s.Kind, s.Find))];
        // One thread each, so a slow or missing device never holds up the others.
        _threads = [.. _slots.Select(s => new Thread(() => Run(s)) { IsBackground = true, Name = s.Kind })];
        foreach (var t in _threads) t.Start();
    }

    public static (string, Func<ILightDevice?>)[] Hardware =>
        [("Motherboard", () => AuraBoard.Find()), ("Hub", () => IbpHub.Find()), ("Keychron", () => KeychronBoard.Find()), ("RAM", () => RamSticks.Find())];

    /// <summary>In the order patterns flow through them: the user's order, or keyboard, motherboard, hub, RAM.</summary>
    public IReadOnlyList<Zone> Zones =>
        [.. _slots.SelectMany(s => s.Device?.Zones ?? []).OrderBy(z => _setting(z).Order ?? (z.Id.StartsWith("key") ? -1 : 1000))];

    int Count(Zone z) => z.Fixed ? z.MaxLeds : Math.Clamp(_setting(z).Leds, 1, z.MaxLeds);

    /// <summary>Lights that are switched off take up no room on the path.</summary>
    Span? Place(Zone zone)
    {
        if (_scene.Flow != Flow.Through) return null;
        var on = Zones.Where(z => _setting(z).On).ToList();
        int i = on.FindIndex(z => z.Id == zone.Id);
        return i < 0 ? null : Span.At([.. on.Select(Count)], i);
    }

    public void Flash(string zoneId) { Interlocked.Exchange(ref _flashEnd, Environment.TickCount64 + 3000); _flashZone = zoneId; }

    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    void Run(Slot s)
    {
        long due = 0;
        while (!_stop)
        {
            long now = Environment.TickCount64;
            try
            {
                if (s.Device == null)
                {
                    if (now >= s.NextSearch)
                    {
                        s.NextSearch = now + 5000;
                        s.Device = s.Find();
                        s.Sent.Clear();
                        if (s.Device != null) DevicesChanged?.Invoke();
                    }
                    Thread.Sleep(100);
                    continue;
                }
                foreach (var z in s.Device.Zones) Update(s, z, now);
                // Count from when the frame was due, so time spent sending isn't added to the wait.
                due = Math.Max(due + s.Device.MinFrameMs, Environment.TickCount64 - s.Device.MinFrameMs);
                Thread.Sleep((int)Math.Max(1, due - Environment.TickCount64));
            }
            catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException)
            {
                // Unplugged or busy: let go and look for it again shortly.
                var gone = s.Device;
                s.Device = null;
                s.NextSearch = now + 2000;
                try { gone?.Dispose(); } catch (IOException) { }
                if (gone != null) DevicesChanged?.Invoke();
            }
        }
        try { s.Device?.Dispose(); } catch (IOException) { }
    }

    /// <summary>What a zone should be showing right now.</summary>
    public Rgb[] Frame(Zone z)
    {
        long now = Environment.TickCount64;
        var set = _setting(z);
        int count = Count(z);
        if (_single is { } one && one.Item1 == z.Id) return OneLed(z, one.Item2);
        if (_flashZone == z.Id && now < Interlocked.Read(ref _flashEnd))
            return [.. Enumerable.Repeat(now / 250 % 2 == 0 ? Rgb.White : Rgb.Black, count)];
        if (set.On && _scene is { Effect: Effect.Custom } made) return made.RenderRecipe(Seconds, Recipe.Places(z, count, set.Parts, set.FanLeds), z.CanDim);
        return set.On ? _scene.Render(Seconds, z, count, Place(z), set.Ring) : new Rgb[count];
    }

    void Update(Slot s, Zone z, long now)
    {
        var leds = Frame(z);

        // Unchanged frames are repeated once a second, in case something else touched the lights.
        if (s.Sent.TryGetValue(z.Id, out var last) && now - last.At < 1000 && last.Leds.AsSpan().SequenceEqual(leds)) return;
        s.Device!.Send(z, leds);
        s.Sent[z.Id] = (leds, now);
    }

    public void Dispose()
    {
        _stop = true;
        foreach (var t in _threads) t.Join(1500);
        timeEndPeriod(1);
    }
}
