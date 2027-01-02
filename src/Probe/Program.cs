using System.IO.Ports;
using System.Text;
using Afterglow.Core;

// --ram <file>: looks for lighting chips on the memory sticks and writes what it finds. Changes no colours.
if (args is ["--ram", var report])
{
    var o = new StringBuilder();
    try
    {
        using var bus = new SmBus();
        o.AppendLine("bus open");
        foreach (byte a in EneRam.Addresses)
        {
            int r = bus.ReadByte(a);
            if (r < 0) continue;
            bool ene = EneRam.IsEne(bus, a);
            o.AppendLine($"{a:X2}: answers, ENE signature {ene}");
            if (!ene) { o.AppendLine("    A0..AF: " + string.Join(" ", Enumerable.Range(0xA0, 16).Select(i => bus.ReadByte(a, (byte)i).ToString("X2")))); continue; }
            o.AppendLine($"    name {EneRam.Name(bus, a)}");
            o.AppendLine("    config " + string.Join(" ", Enumerable.Range(0, 64).Select(i => EneRam.Read(bus, a, (ushort)(0x1C00 + i)).ToString("X2"))));
            o.AppendLine("    mode " + string.Join(" ", Enumerable.Range(0, 4).Select(i => EneRam.Read(bus, a, (ushort)(0x8020 + i)).ToString("X2"))));
        }
        o.AppendLine("done");
    }
    catch (Exception e) { o.AppendLine($"{e.GetType().Name}: {e.Message}"); }
    File.WriteAllText(report, o.ToString());
    return;
}

// --ram-speed <file>: runs effects on the sticks at the app's pace and writes the processor use. Quit Afterglow first.
if (args is ["--ram-speed", var speeds])
{
    var o = new StringBuilder();
    try
    {
        using var bus = new SmBus();
        var painters = EneRam.Find(bus).Select(s => (s.Leds, Painter: new EneRam.Painter(bus, s))).ToList();
        foreach (var p in painters) { p.Painter.Learn(); o.AppendLine($"stick with {p.Leds} LEDs, moves on by itself: {p.Painter.MovesOn}"); }
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var effect in new[] { Effect.Fire, Effect.Rainbow, Effect.Wave, Effect.Aurora })
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            me.Refresh();
            var before = me.TotalProcessorTime;
            int frames = 0, refused = 0;
            double due = 0;
            while (clock.Elapsed.TotalSeconds < 6)
            {
                var leds = new Scene(effect, new(255, 0, 0), 0.7, 0.45).Render(clock.Elapsed.TotalSeconds, painters[0].Leds, ring: painters[0].Leds);
                foreach (var p in painters) if (!p.Painter.Show([.. leds.SelectMany(c => new[] { c.R, c.G, c.B })])) refused++;
                frames++;
                due = Math.Max(due + 25, clock.Elapsed.TotalMilliseconds - 25);
                Thread.Sleep((int)Math.Max(1, due - clock.Elapsed.TotalMilliseconds));
            }
            me.Refresh();
            o.AppendLine($"{effect}: {frames / clock.Elapsed.TotalSeconds:0.0} frames a second, {refused} refused, {(me.TotalProcessorTime - before) / clock.Elapsed * 100:0.0}% of one core");
        }
    }
    catch (Exception e) { o.AppendLine($"{e.GetType().Name}: {e.Message}"); }
    File.WriteAllText(speeds, o.ToString());
    return;
}

// --light: shows red on the motherboard, blue on the hub and green on the keyboard for 25 seconds and reports what accepted it.
if (args.Contains("--light"))
{
    Parallel.ForEach(Engine.Hardware(() => true), src =>
    {
        try
        {
            using var d = src.Item2();
            if (d == null) { Console.WriteLine($"{src.Item1}: not found"); return; }
            int frames = 0; long t0 = Environment.TickCount64, worst = 0;
            var scene = new Scene(Effect.Breathing, src.Item1 switch { "Motherboard" => new(255, 0, 0), "Hub" => new(0, 0, 255), _ => new(0, 255, 0) }, 0.8, 0.7);
            while (Environment.TickCount64 - t0 < 25000)
            {
                foreach (var z in d.Zones)
                {
                    long a = Environment.TickCount64;
                    d.Send(z, scene.Render((a - t0) / 1000.0, z, z.DefaultLeds));
                    worst = Math.Max(worst, Environment.TickCount64 - a);
                    frames++;
                }
                Thread.Sleep(d.MinFrameMs);
            }
            foreach (var z in d.Zones) d.Send(z, (scene with { Effect = Effect.Solid }).Render(0, z, z.DefaultLeds));
            Console.WriteLine($"{src.Item1}: {d.Zones.Count} zones, {frames} frames accepted, slowest write {worst} ms");
        }
        catch (Exception e) { Console.WriteLine($"{src.Item1}: {e.GetType().Name}: {e.Message}"); }
    });
    return;
}

// Asks each device what it is. Sends status requests only; never writes colours or settings.
string Hex(byte[]? b, int n = 64) => b == null ? "(no reply)" : Convert.ToHexString(b.AsSpan(0, Math.Min(n, b.Length)));
string Guard(string name, Func<string> f)
{
    try { return $"== {name}\n{f()}"; } catch (Exception e) { return $"== {name}\n{e.GetType().Name}: {e.Message}\n"; }
}

string Aura()
{
    var o = new StringBuilder();
    using var h = HidLink.Open(0x0B05, 0x19AF, 0xFF7200A1);
    if (h == null) return "could not open";
    var fw = h.Ask([0xEC, 0x82], r => r[1] == 0x02);
    o.AppendLine("firmware " + (fw == null ? "?" : Encoding.ASCII.GetString(fw, 2, 16).TrimEnd('\0')));
    var cfg = h.Ask([0xEC, 0xB0], r => r[1] == 0x30);
    o.AppendLine("config " + Hex(cfg));
    if (cfg != null) o.AppendLine($"argb headers {cfg[4 + 0x02]}, fixed leds {cfg[4 + 0x1B]}, 12V headers {cfg[4 + 0x1D]}");
    for (byte c = 0; c < 16; c++)
    {
        h.Write([0xEC, 0x31, c]);
        var r = h.Ask([0xEC, 0xB1], x => x[1] == 0x31 && x[2] == c);
        if (r == null || r[3] == 0) break;
        o.AppendLine($"channel {c}: type {r[3]:X2} max {r[5]}  {Hex(r, 16)}");
    }
    return o.ToString();
}

string Hub()
{
    var o = new StringBuilder();
    using var p = new SerialPort("COM3", 2000000) { ReadTimeout = 200, WriteTimeout = 500, DtrEnable = true };
    p.Open();
    foreach (var (name, cmd) in new (string, byte[])[] {
        ("info", [0xFF, 0xCC, 0x01, 0x00]), ("firmware", [0xFF, 0xDD, 0x02, 0x00]),
        ("port 1", [0xFF, 0xCC, 0x01, 0x01]), ("port 2", [0xFF, 0xCC, 0x01, 0x02]), ("port 3", [0xFF, 0xCC, 0x01, 0x03]) })
    {
        p.DiscardInBuffer();
        p.Write(cmd, 0, cmd.Length);
        Thread.Sleep(120);
        var b = new byte[p.BytesToRead];
        p.Read(b, 0, b.Length);
        o.AppendLine($"{name}: {b.Length} bytes {Hex(b, 60)}");
    }
    return o.ToString();
}

string Keychron()
{
    var o = new StringBuilder();
    using var h = HidLink.Open(0x3434, 0xD031, 0xFF600061);
    if (h == null) return "could not open";
    o.AppendLine("protocol " + Hex(h.Ask([0, 0x01], r => r[1] == 0x01), 8));
    foreach (byte channel in new byte[] { 2, 3 })
        for (byte v = 1; v <= 4; v++)
            o.AppendLine($"channel {channel} value {v}: " + Hex(h.Ask([0, 0x08, channel, v], r => r[1] is 0x08 or 0xFF), 10));
    return o.ToString();
}

string Logitech()
{
    var o = new StringBuilder();
    using var h = HidLink.Open(0x046D, 0xC547, 0xFF000002);
    if (h == null) return "could not open";
    for (byte d = 1; d <= 6; d++)
    {
        byte[]? Call(byte feature, byte fn, params byte[] a) =>
            h.Ask([0x11, d, feature, (byte)(fn << 4 | 0x0B), .. a], r => r[0] == 0x11 && r[1] == d && r[2] == feature && r[3] == (fn << 4 | 0x0B), 500);
        byte Feature(int id) => Call(0, 0, (byte)(id >> 8), (byte)id) is { } r ? r[4] : (byte)0;
        if (Call(0, 1, 0, 0, 0x5A) == null) { o.AppendLine($"slot {d}: nothing awake"); continue; }
        byte nf = Feature(0x0005);
        var name = new StringBuilder();
        if (nf != 0 && Call(nf, 0) is { } len)
            while (name.Length < len[4] && Call(nf, 1, (byte)name.Length) is { } part)
                name.Append(Encoding.ASCII.GetString(part, 4, Math.Min(16, len[4] - name.Length)));
        o.AppendLine($"slot {d}: {name}");
        foreach (int id in new[] { 0x8070, 0x8071, 0x8080, 0x8081, 0x8100, 0x1004 })
            if (Feature(id) is var ix and not 0) o.AppendLine($"   feature {id:X4} at index {ix}  info {Hex(Call(ix, 0, 0xFF, 0xFF, 0), 20)}");
    }
    return o.ToString();
}

string Lamps()
{
    var o = new StringBuilder();
    var sel = Windows.Devices.Lights.LampArray.GetDeviceSelector();
    var found = Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(sel).AsTask().Result;
    o.AppendLine($"{found.Count} found");
    foreach (var d in found)
    {
        var l = Windows.Devices.Lights.LampArray.FromIdAsync(d.Id).AsTask().Result;
        o.AppendLine(l == null ? $"{d.Name}: unavailable" : $"{d.Name}: {l.LampCount} lamps, {l.LampArrayKind}, vid {l.HardwareVendorId:X4} pid {l.HardwareProductId:X4}");
    }
    return o.ToString();
}

var jobs = new[] { ("Motherboard", (Func<string>)Aura), ("iBUYPOWER hub", Hub), ("Keychron", Keychron), ("Logitech", Logitech), ("Windows lamp arrays", Lamps) }
    .Select(j => Task.Run(() => Guard(j.Item1, j.Item2))).ToArray();
Task.WaitAll(jobs, 40000);
foreach (var j in jobs) Console.WriteLine(j.IsCompleted ? j.Result : "(still waiting)");
Environment.Exit(0);
