using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Afterglow.Core;

/// <summary>A stand-in for OpenRGB: serves descriptions made by OpenRGB's own code and notes everything it is sent.</summary>
sealed class FakeOpenRgb : IDisposable
{
    readonly TcpListener _in;
    readonly List<byte[]> _devices;
    readonly byte[]? _resized;
    readonly uint _version;
    volatile TcpClient? _now;
    public readonly ConcurrentQueue<(int Device, int What, byte[] Body)> Got = new();
    public int Port => ((IPEndPoint)_in.LocalEndpoint).Port;
    public volatile int Connections;
    public bool Garbage;

    public static List<byte[]> Split(byte[] f) { var l = new List<byte[]>(); for (int at = 0; at < f.Length;) { int n = BitConverter.ToInt32(f, at); l.Add(f[(at + 4)..(at + 4 + n)]); at += 4 + n; } return l; }

    public FakeOpenRgb(byte[] devices, uint version, byte[]? resized = null, int port = 0)
    {
        (_devices, _version, _resized) = (Split(devices), version, resized == null ? null : Split(resized)[0]);
        _in = new(IPAddress.Loopback, port);
        _in.Start();
        new Thread(() => { try { while (true) { var c = _in.AcceptTcpClient(); _now = c; Connections++; new Thread(() => Serve(c)) { IsBackground = true }.Start(); } } catch (SocketException) { } }) { IsBackground = true }.Start();
    }

    static byte[] Packet(int device, int what, byte[] body) => [.. "ORGB"u8, .. BitConverter.GetBytes(device), .. BitConverter.GetBytes(what), .. BitConverter.GetBytes(body.Length), .. body];

    void Serve(TcpClient c)
    {
        try
        {
            var s = c.GetStream();
            var h = new byte[16];
            while (true)
            {
                s.ReadExactly(h);
                int device = BitConverter.ToInt32(h, 4), what = BitConverter.ToInt32(h, 8);
                var body = new byte[BitConverter.ToInt32(h, 12)];
                s.ReadExactly(body);
                Got.Enqueue((device, what, body));
                if (Garbage && what == 1) { s.Write(Packet(device, 1, [.. Enumerable.Range(0, 300).Select(i => (byte)(i * 37))])); continue; }
                if (what == 40) { s.Write(Packet(0, 40, BitConverter.GetBytes(_version))); s.Write(Packet(0, 51, [.. "Fake"u8, 0])); } // it also says its name, unasked
                if (what == 0) s.Write(Packet(0, 0, BitConverter.GetBytes(_devices.Count)));
                if (what == 1) s.Write(Packet(device, 1, [.. BitConverter.GetBytes(_devices[device].Length + 4), .. _devices[device]]));
                if (what == 1000 && _resized != null) _devices[device] = _resized;
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    public void SayListChanged() => _now!.GetStream().Write(Packet(0, 100, []));
    public void Hang() => _now!.Close();
    public void Dispose() { _in.Stop(); _now?.Close(); }
}

static class OpenRgbTests
{
    sealed class Native : ILightDevice
    {
        public IReadOnlyList<Zone> Zones { get; } = [new("aura-1", "Board header 1", "", 60, 120)];
        public int MinFrameMs => 30;
        public void Send(Zone z, Rgb[] l) { }
        public void Dispose() { }
    }

    static async Task<bool> Until(Func<bool> ok, int ms = 6000)
    {
        for (long end = Environment.TickCount64 + ms; Environment.TickCount64 < end; await Task.Delay(20)) if (ok()) return true;
        return ok();
    }

    public static async Task Run(Action<string, bool> check)
    {
        byte[] File_(string n) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "OpenRgb", $"openrgb-{n}.bin"));
        var v5 = OpenRgb.Saved(File_("v5"), 5);
        string Sum(List<Zone> l) => string.Join("|", l.Select(z => $"{z.Id},{z.Name},{z.DefaultLeds},{z.MaxLeds},{z.Fixed},{z.What},{z.Points?.Count},{z.Caps?.Count}"));
        check("OpenRGB: every protocol version reads the same", Sum(v5) == Sum(OpenRgb.Saved(File_("v4"), 4)) && Sum(v5) == Sum(OpenRgb.Saved(File_("v0"), 0)));
        check("OpenRGB: devices sorted into kinds", v5.GroupBy(z => z.What).ToDictionary(g => g.Key, g => g.Count()) is var n && n[Thing.Keyboard] == 2 && n[Thing.Ram] == 2 && n[Thing.Gpu] == 1 && n[Thing.Board] == 1 && n[Thing.Port] == 5 && n[Thing.Mouse] == 2 && !n.ContainsKey(Thing.Headset));
        check("OpenRGB: ids are unique and settled", v5.Select(z => z.Id).Distinct().Count() == v5.Count && v5.Count(z => z.Id.StartsWith("orgb-corsair_vengeance_rgb_ddr5-")) == 2);

        var keys = v5[0];
        bool Apart(IReadOnlyList<KeyCap> c) => !Enumerable.Range(0, c.Count).Any(i => Enumerable.Range(i + 1, c.Count - i - 1).Any(j => c[i].X < c[j].X + c[j].W - 0.01 && c[j].X < c[i].X + c[i].W - 0.01 && c[i].Y < c[j].Y + c[j].H - 0.01 && c[j].Y < c[i].Y + c[i].H - 0.01));
        check("OpenRGB: a keyboard's keys are laid out", keys.Caps!.Count == 87 && keys.Points!.Count == 87 && Apart(keys.Caps) && keys.Caps.Max(k => k.X + k.W) is > 18 and < 18.5);
        KeyLayout.Board Make(params string[] rows)
        {
            var names = new List<string>(); var map = new int[rows.Length, 20];
            for (int y = 0; y < rows.Length; y++) { var r = rows[y].Split(' '); for (int x = 0; x < 20; x++) if (x < r.Length && r[x] != "." && r[x] != "") { map[y, x] = names.Count; names.Add("Key: " + r[x].Replace('_', ' ')); } else map[y, x] = -1; }
            return KeyLayout.From(names.ToArray(), map);
        }
        var german = Make("` 1 2 3 4 5 6 7 8 9 0 ß ´ Backspace", "Tab Q W E R T Z U I O P Ü + Enter_(ISO)", "Caps_Lock A S D F G H J K L Ö Ä #", "Left_Shift \\_(ISO) Y X C V B N M , . - Right_Shift", "Left_Control Left_Windows Left_Alt Space Right_Alt Right_Fn Right_Control Media_Mute");
        check("OpenRGB: a German keyboard fits together", german.Caps != null && Apart(german.Caps) && german.Points.All(p => p.X is >= 0 and <= 1 && p.Y is >= 0 and <= 1));
        var odd = Make("a1 a2 a3 a4", "b1 b2 b3 b4");
        check("OpenRGB: unknown keys fall back to a plain grid", odd.Caps == null && odd.Points.Count == 8 && odd.Points.Distinct().Count() == 8);
        var areas = KeyLayout.Areas(4);
        check("OpenRGB: a four-area keyboard shows four areas", areas.Points.Count == 4 && areas.CapLeds!.Distinct().Count() == 4 && areas.CapLeds!.Count == areas.Caps!.Count && Apart(areas.Caps));

        var more = OpenRgb.Saved(File_("v5-more"), 5);
        Zone Of(string device) => more.First(z => z.DeviceName!.StartsWith(device));
        check("OpenRGB: a full European keyboard with media keys", Of("Logitech").Caps!.Count == 109 && Apart(Of("Logitech").Caps!));
        check("OpenRGB: a small keyboard has five rows", Apart(Of("Ducky").Caps!) && Of("Ducky").Caps!.Max(c => c.Y + c.H) == 5 && Of("Ducky").Caps!.Max(c => c.X + c.W) == 15);
        check("OpenRGB: a laptop with four areas", Of("Lenovo") is { MaxLeds: 4, CapLeds.Count: > 80 });
        check("OpenRGB: pumps are guessed, hubs are asked about", v5.Single(z => z.Likely != null) is { Likely: Part.Pump, MaxLeds: 24 } && more.All(z => z.Likely == null) && more.Count(z => !z.Fixed) == 2);
        check("OpenRGB: every light has a place in the picture", v5.Concat(more).All(z => new Part[] { Part.Front, Part.Cpu, Part.Rear, Part.Strip, Part.Top, Part.Pump }.All(p => Enumerable.Range(1, 3).All(fans => Recipe.Places(z, z.MaxLeds, [p], 8, fans).All(q => q.X is >= 0 and <= 1 && q.Y is >= 0 and <= 1)))));

        // A whole session, with the engine that runs in the app.
        using var fake = new FakeOpenRgb(File_("v5"), 6, File_("v5-resized"));
        var set = new ConcurrentDictionary<string, ZoneSetting>();
        ZoneSetting For(Zone z) => set.GetOrAdd(z.Id, _ => new ZoneSetting { Leds = z.DefaultLeds, On = !z.OptIn });
        var red = new Rgb(255, 10, 20);
        bool native = false;
        var engine = new Engine(For, ("Native", () => native ? new Native() : null), ("OpenRGB", () => OpenRgb.Find(fake.Port))) { Scene = new(Effect.Solid, red, 1, 0.5) };
        List<(int Device, int What, byte[] Body)> Since(int from) => [.. fake.Got.Skip(from)];
        static bool Asking(int what) => what is 0 or 1 or 40 or 50;
        check("OpenRGB: found", await Until(() => engine.Zones.Count == v5.Count));
        await Task.Delay(400);
        check("OpenRGB: nothing is changed until it's switched on", fake.Got.All(g => Asking(g.What)));
        check("OpenRGB: a device that stores every change is left out", OpenRgb.Current!.CannotAnimate is ["Saves Itself Headset"]);

        int mark = fake.Got.Count;
        var ram = engine.Zones.Where(z => z.What == Thing.Ram).ToList();
        For(ram[1]).On = true;
        check("OpenRGB: switching on one stick lights that stick", await Until(() => Since(mark).Any(g => g.What == 1050)));
        var sent = Since(mark);
        var leds = sent.First(g => g.What == 1050);
        check("OpenRGB: live mode first, then colours, on that device only", sent[0].What == 1100 && sent.All(g => g.Device == 2) && leds.Body.Length == 46 && BitConverter.ToInt32(leds.Body) == 46 && BitConverter.ToUInt16(leds.Body, 4) == 10 && leds.Body.Skip(6).Chunk(4).All(c => c is [255, 10, 20, 0]));

        mark = fake.Got.Count;
        For(ram[1]).On = false;
        check("OpenRGB: switching off gives its own lighting back", await Until(() => Since(mark).Any(g => g.What == 1101)));
        var back = Since(mark).First(g => g.What == 1101);
        byte[] own = FakeOpenRgb.Split(File_("v5"))[2];
        check("OpenRGB: with the mode and colours it had", BitConverter.ToInt32(back.Body) == back.Body.Length && BitConverter.ToInt32(back.Body, 4) == 1 && own.AsSpan().IndexOf(back.Body.AsSpan(8)) > 0 && Since(mark).Last(g => g.What == 1050).Body is [_, _, _, _, 10, 0, 0, 10, 0, 0, 1, 10, 0, 0, ..]);
        await Task.Delay(200);
        int quiet = fake.Got.Count;
        await Task.Delay(1300);
        check("OpenRGB: and is then left alone", fake.Got.Count == quiet);

        mark = fake.Got.Count;
        engine.Flash(ram[0].Id);
        check("OpenRGB: blinking a device that's off", await Until(() => Since(mark).Any(g => g.What == 1050 && g.Body[6] == 255 && g.Body[7] == 255)) && await Until(() => Since(mark).Any(g => g.What == 1101)));

        mark = fake.Got.Count;
        var strip = engine.Zones.First(z => z.Name.EndsWith("JRAINBOW1"));
        For(strip).Leds = 20;
        For(strip).On = true;
        check("OpenRGB: a strip is given its length", await Until(() => Since(mark).Any(g => g.What == 1000)) && Since(mark).First(g => g.What == 1000) is { Device: 4, Body: [1, 0, 0, 0, 20, 0, 0, 0] });
        check("OpenRGB: and then lit, in the right place", await Until(() => Since(mark).Any(g => g.What == 1050 && g.Body.Length == 6 + 74 * 4 && Enumerable.Range(0, 74).All(i => g.Body[6 + i * 4] == 255 == i is >= 6 and < 26))));
        await Task.Delay(300);
        check("OpenRGB: length is set once", Since(mark).Count(g => g.What == 1000) == 1);

        mark = fake.Got.Count;
        fake.SayListChanged();
        check("OpenRGB: picks up again when its devices change", await Until(() => fake.Connections == 2 && Since(mark).Any(g => g.What == 1050)) && Since(mark).All(g => g.What != 1101));
        mark = fake.Got.Count;
        fake.Hang();
        check("OpenRGB: picks up again after it restarts", await Until(() => fake.Connections == 3 && Since(mark).Any(g => g.What == 1050)));

        bool Asus() => engine.Zones.Any(z => z.Name.StartsWith("ASUS PRIME"));
        bool before = Asus();
        native = true;
        check("OpenRGB: hardware Afterglow drives itself isn't shown twice", before && await Until(() => engine.Zones.Any(z => z.Id == "aura-1") && !Asus()));

        mark = fake.Got.Count;
        engine.Dispose();
        await Task.Delay(100);
        check("OpenRGB: closing the app gives lighting back", Since(mark).Any(g => g is { What: 1101, Device: 4 }) && OpenRgb.Current == null);

        using var odd2 = new FakeOpenRgb(File_("v5"), 6) { Garbage = true };
        check("OpenRGB: nonsense is refused", OpenRgb.Find(odd2.Port) == null);
        using var web = new TcpListener(IPAddress.Loopback, 0);
        web.Start();
        _ = Task.Run(async () => { using var c = await web.AcceptTcpClientAsync(); await c.GetStream().WriteAsync("HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray()); await Task.Delay(300); });
        check("OpenRGB: another program on its port is refused", OpenRgb.Find(((IPEndPoint)web.LocalEndpoint).Port) == null);
    }
}
