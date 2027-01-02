using Afterglow.Core;

if (args is ["--looks", .. var wishes])
{
    // Asks the offline AI for each look and prints it: Tests.dll --looks "make it snow" "police"
    using var maker = new LookMaker();
    foreach (var wish in wishes)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { Console.WriteLine($"{wish} | {clock.Elapsed.TotalSeconds:0.0} | " + LookMaker.Write(await maker.Make(wish, null, default)) + $" | {clock.Elapsed.TotalSeconds:0.0}s"); }
        catch (IOException e) { Console.WriteLine($"{wish} | failed: {e.Message}"); }
    }
    return 0;
}

// Asks the real GitHub: Tests.dll --newest
if (args is ["--newest"]) { Console.WriteLine(await Updates.Newest() ?? "no answer"); return 0; }

if (args is ["--sensors", var seconds])
{
    // Prints this PC's real readings through the helper: Tests.dll --sensors 10
    using var feed = new SensorFeed();
    using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
    string maker = $"{k?.GetValue("BaseBoardManufacturer")} {k?.GetValue("BaseBoardProduct")}";
    var since = System.Diagnostics.Stopwatch.StartNew();
    feed.Arrived += all => Console.WriteLine($"{since.Elapsed.TotalSeconds,5:0.0}s  " + (all == null ? "no answer" : string.Join("  ", SensorFeed.Pick(all, maker).Where(r => !SensorFeed.MayBeEmpty(r)).Select(r => $"{r.Name} {r.Value:0}"))));
    feed.Start(); Thread.Sleep(1500); feed.Stop(); feed.Start(); // leaving the page and coming straight back
    Thread.Sleep(int.Parse(seconds) * 1000);
    return 0;
}

int bad = 0;
void Check(string what, bool ok) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) bad++; }
var red = new Rgb(255, 0, 0);

var p = AuraBoard.Packets(2, [.. Enumerable.Range(0, 45).Select(i => new Rgb((byte)i, 1, 2))]);
Check("45 LEDs take 3 motherboard packets", p.Count == 3 && p.All(x => x.Length == 65));
Check("only the last packet applies", p[0][2] == 2 && p[1][2] == 2 && p[2][2] == 0x82);
Check("offsets and counts", p[1][3] == 20 && p[1][4] == 20 && p[2][3] == 40 && p[2][4] == 5);
Check("colours are red, green, blue in order", p[2][5] == 40 && p[2][6] == 1 && p[2][7] == 2 && p[2][20] == 0);
Check("exactly 20 LEDs is one applied packet", AuraBoard.Packets(0, new Rgb[20]) is [{ } one] && one[2] == 0x80);
var h = IbpHub.Packet(3, [.. Enumerable.Repeat(red, 60)]);
Check("hub packet header and length", h.Length == 187 && Convert.ToHexString(h.AsSpan(0, 7)) == "FFEE0103003C00");
Check("hub colours are green, red, blue", h[7] == 0 && h[8] == 255 && h[9] == 0);

Check("hue wheel", Rgb.FromHsv(0, 1, 1) == red && Rgb.FromHsv(1 / 3.0, 1, 1) == new Rgb(0, 255, 0) && Rgb.FromHsv(-1 / 3.0, 1, 1) == new Rgb(0, 0, 255));
Check("colour converts to HSV and back", Enumerable.Range(0, 500).All(i => { var c = new Rgb((byte)(i * 7), (byte)(i * 13), (byte)(i * 29)); var (a, b, v) = c.ToHsv(); return Rgb.FromHsv(a, b, v) == c; }));
Check("hex parsing", Rgb.TryParse("#FF8000", out var o) && o == new Rgb(255, 128, 0) && !Rgb.TryParse("xyz", out _));
var s = new Scene(Effect.Solid, red, 0.5, 0.5);
Check("brightness scales", s.Render(0, 3).All(c => c == new Rgb(128, 0, 0)));
Check("off is black", (s with { Effect = Effect.Off }).Render(3, 5).All(c => c == Rgb.Black));
Check("rainbow spreads and moves", (s with { Effect = Effect.Rainbow }).Render(0, 30).Distinct().Count() > 20 && !(s with { Effect = Effect.Rainbow }).Render(0, 30).SequenceEqual((s with { Effect = Effect.Rainbow }).Render(1, 30)));

foreach (var fx in Enum.GetValues<Effect>())
{
    var sc = s with { Effect = fx, Brightness = 1 };
    var grid = Enumerable.Range(0, 97).Select(i => (i % 17 / 16.0, i / 17 / 5.0)).ToArray();
    var strip = sc.Render(2.3, 60); var keys = sc.Render(2.3, 97, grid, false);
    Check($"{fx} fills strips and keyboards", strip.Length == 60 && keys.Length == 97);
    if (fx is Effect.Wave or Effect.Chase or Effect.Sparkle or Effect.Fire or Effect.Aurora or Effect.Comet or Effect.Meteors)
        Check($"{fx} varies per LED and moves", strip.Distinct().Count() > 1 && keys.Distinct().Count() > 1 && !strip.SequenceEqual(sc.Render(3.1, 60)));
}
var spans = Enumerable.Range(0, 3).Select(i => Span.At([97, 20, 8], i)).ToArray();
Check("devices share the path without gaps", spans[0].Start == 0 && Math.Abs(spans[1].Start - spans[0].Length) < 1e-9 && Math.Abs(spans[2].Start + spans[2].Length - 1) < 1e-9 && spans[2].LedsBefore == 117);
var around = s with { Effect = Effect.Cycle, Brightness = 1, Speed = 0.4 };
var a0 = around.Render(5, 60, ring: 16); double tick = 1 / ((0.04 + 0.16 * 0.9) * 16);
Check("cycle gives every LED in a fan its own colour", a0.Take(16).Distinct().Count() == 16 && a0.Skip(16).Take(16).SequenceEqual(a0.Take(16)));
var a1 = around.Render(5 + tick, 60, ring: 16);
Check("cycle moves on one LED at a time", a1.Skip(1).Take(15).SequenceEqual(a0.Take(15)));
double[] Pace(int ring) { int At(double t) { var l = (s with { Effect = Effect.Comet, Color = red, Brightness = 1 }).Render(t, ring, ring: ring); return Array.IndexOf(l, l.MaxBy(c => (int)c.R)); } return [((At(1.0) - At(0.5)) % ring + ring) % ring]; }
Check("light moves at the same pace whatever the fan size", Math.Abs(Pace(16)[0] - Pace(60)[0]) <= 1 && Math.Abs(Pace(24)[0] - Pace(60)[0]) <= 1);
Check("fans default to 60 LEDs", new ZoneSetting().Ring == 60 && around.Render(5, 60).Distinct().Count() > 50);
Check("a port's LED count doesn't change its speed", new[] { Effect.Rainbow, Effect.Cycle, Effect.Comet, Effect.Wave, Effect.Wash }.All(fx => new[] { 1, 8, 24 }.All(n => new[] { 1.3, 7.7 }.All(at => (around with { Effect = fx }).Render(at, n, ring: 60).SequenceEqual((around with { Effect = fx }).Render(at, 60, ring: 60).Take(n))))));
Check("a RAM stick is one full turn", around.Render(5, new Zone("r", "r", "", 8, 8) { Fixed = true, What = Thing.Ram }, 8).Distinct().Count() == 8);
var grid2 = Enumerable.Range(0, 97).Select(i => (i % 17 / 16.0, i / 17 / 5.0)).ToArray();
Check("cycle varies across the keyboard", around.Render(5, 97, grid2, false).Distinct().Count() > 10);
var comet = s with { Flow = Flow.Through, Effect = Effect.Comet, Color = red, Brightness = 1 };
var peaks = Enumerable.Range(0, 400).Select(i => i / 100.0).Select(t => (t, d: Enumerable.Range(0, 3).MaxBy(i => comet.Render(t, 20, null, true, spans[i]).Max(c => (int)c.R)))).ToList();
var visits = peaks.Select(p => p.d).Aggregate(new List<int>(), (l, d) => { if (l.Count == 0 || l[^1] != d) l.Add(d); return l; });
Check("a comet visits devices one after another", visits.Count >= 3 && visits.Zip(visits.Skip(1)).All(v => v.Second == (v.First + 1) % 3));
// Described looks
var aura = new Zone("aura-0", "x", "", 60, 120);
var front = Recipe.Places(aura, 24, null, 8);
Check("the first front fan is the lowest", front.Take(8).Average(p => p.Y) > front.Skip(16).Average(p => p.Y) + 0.4);
Check("every place is inside the picture", new Part[] { Part.Front, Part.Cpu, Part.Rear, Part.Strip }.All(p => Recipe.Places(aura, 120, [p], 8).All(q => q.X is >= 0 and <= 1 && q.Y is >= 0 and <= 1)));
var column = Enumerable.Range(0, 40).Select(i => new Spot(0.5, i / 39.0, 0, 0.3, false)).ToArray();
// One flake: its brightest point should only ever move down until it leaves.
double Middle(Heading way, double at) { var f = new Recipe("x", [Rgb.Black], [new(LayerKind.Particles, [Rgb.White]) { Direction = way, Amount = 60, Speed = 30, Size = 5 }]).Render(at, column, true); return f.Sum(c => (double)c.R) < 40 ? double.NaN : f.Select((c, i) => (double)c.R * c.R * i).Sum() / f.Sum(c => (double)c.R * c.R); }
int Steps(Heading way, int sign) => Enumerable.Range(0, 600).Select(i => Middle(way, i * 0.05 + 0.05) - Middle(way, i * 0.05)).Count(d => d * sign > 0);
Check("snow falls and bubbles rise", Steps(Heading.Down, 1) > 3 * Steps(Heading.Down, -1) && Steps(Heading.Up, -1) > 3 * Steps(Heading.Up, 1));
var everything = from k in Enum.GetValues<LayerKind>() from way in Enum.GetValues<Heading>() from v in new[] { 0, 50, 100 } select new Recipe("x", [new(0, 0, 40)], [new(k, [new(255, 0, 0), new(0, 255, 0), Rgb.White]) { Direction = way, Amount = v, Speed = v, Size = v, Trail = v, Sway = v }]);
var board = Recipe.Places(new Zone("k", "k", "", 97, 97) { Fixed = true, CanDim = false, Points = [.. KeyLayout.Keys.Select(k => (k.X / 20, k.Y / 7))] }, 97, null, 8);
Check("every kind of layer runs at every setting", everything.All(r => new[] { 0, 0.7, 1e5 }.All(at => r.Render(at, front, true).Length == 24)));
Check("no key is ever left dark", everything.All(r => new[] { 0.2, 3.1, 8.8 }.All(at => r.Render(at, board, false).All(c => Math.Max(c.R, Math.Max(c.G, c.B)) > 35))));
Check("every kind of layer lights something and moves", everything.Where(r => r.Layers[0].Amount == 50).All(r => Enumerable.Range(0, 60).Select(i => string.Join(",", r.Render(i * 0.31, front, true))).Distinct().Count() > 5));
Check("whole-PC flashing stays under 3 a second", new[] { LayerKind.Pulse, LayerKind.Halves, LayerKind.Heartbeat, LayerKind.Lightning }.All(k =>
{
    var r = new Recipe("x", [Rgb.Black], [new(k, [Rgb.White]) { Amount = 100, Speed = 100, Size = 100 }]);
    var on = Enumerable.Range(0, 1000).Select(i => r.Render(i * 0.01, front, true, 6)[0].R > 128).ToList();
    return on.Zip(on.Skip(1)).Count(x => !x.First && x.Second) <= 30;
}));
var read = LookMaker.Read("""{"name":"Test","background":["#000010"],"layers":[{"kind":"twinkle","direction":"down","colors":["#ffffff"],"amount":500,"speed":20,"size":10,"trail":0,"sway":0},{"kind":"clouds","direction":"up","colors":["#ff0000","#200000"],"amount":100,"speed":20,"size":10,"trail":0,"sway":0}],"keyboard":"#000000"}""")!;
Check("a look is put right: range, order, keyboard", read.Layers[1].Amount == 100 && read.Layers[0].Kind == LayerKind.Clouds && Math.Max(read.Keyboard.R, Math.Max(read.Keyboard.G, read.Keyboard.B)) > 200);
Check("a look survives writing and reading", LookMaker.Write(LookMaker.Read(LookMaker.Write(read))!) == LookMaker.Write(read));
Check("nonsense from the AI is refused", new[] { "", "hello", "[]", "{}", "{\"name\":\"x\",\"layers\":[]}", "{\"name\":3,\"layers\":[{}]}", "{\"name\":\"x\",\"layers\":[{\"kind\":\"bomb\",\"colors\":[\"#fff\"]}]}" }.All(t => LookMaker.Read(t) == null));
var saved = System.Text.Json.JsonSerializer.Deserialize<Scene>(System.Text.Json.JsonSerializer.Serialize(s with { Effect = Effect.Custom, Recipe = read }))!;
Check("a saved look looks the same", saved.RenderRecipe(2.5, front).SequenceEqual((s with { Effect = Effect.Custom, Recipe = read }).RenderRecipe(2.5, front)));
var wash = s with { Effect = Effect.Wash, Brightness = 1 };
Check("wash changes colour with each pass", Enumerable.Range(0, 40).Select(i => wash.Render(i, 1, ring: 16)[0]).Distinct().Count() > 5);
var (hsv, val) = KeychronBoard.Convert([red, Rgb.Black, new(0, 0, 128), Rgb.White], [9, 9, 9, 7, 8, 9, 9, 9, 9, 9, 9, 9]);
Check("keyboard colours: hue, saturation, shared brightness", hsv[0] == 0 && hsv[1] == 255 && hsv[6] == 170 && hsv[10] == 0 && val == 255);
Check("a black key keeps its last colour", hsv[3] == 7 && hsv[4] == 8);

{
    byte[] was = [10, 10, 10, 50, 50, 50, 90, 90, 90];
    Check("RAM: everything is sent the first time", EneRam.Due(null, was).SequenceEqual([0, 1, 2]));
    Check("RAM: an unchanged frame sends nothing", EneRam.Due(was, [.. was]).Count == 0);
    Check("RAM: only LEDs that visibly changed are sent", EneRam.Due(was, [12, 8, 10, 50, 50, 53, 90, 86, 90]).SequenceEqual([1, 2]));
    Check("RAM: a slow fade is never more than 2 steps behind", Enumerable.Range(0, 256).Aggregate((Sent: new byte[3], Ok: true), (a, v) =>
    {
        byte[] now = [(byte)v, 0, 0];
        var sent = EneRam.Due(a.Sent, now).Count > 0 ? now : a.Sent;
        return (sent, a.Ok && Math.Abs(sent[0] - v) <= 2);
    }).Ok);
}
Check("RAM lights set themselves up once, unless declined", RamSticks.ShouldSetUp(null, true, false) && !RamSticks.ShouldSetUp(false, true, false) && !RamSticks.ShouldSetUp(null, false, false) && !RamSticks.ShouldSetUp(null, true, true));

var caps = KeyLayout.Keys;
Check("97 keys, in the keyboard's rows", caps.Count == 97 && KeyLayout.RowCounts.Sum() == 97);
Check("no keys overlap or leave the board", caps.All(a => a.X >= 0 && a.Y >= 0 && a.X + a.W <= KeyLayout.Width && a.Y + a.H <= KeyLayout.Height)
    && !caps.SelectMany((a, i) => caps.Skip(i + 1).Select(b => (a, b))).Any(p => p.a.X < p.b.X + p.b.W - 1e-9 && p.b.X < p.a.X + p.a.W - 1e-9 && p.a.Y < p.b.Y + p.b.H - 1e-9 && p.b.Y < p.a.Y + p.a.H - 1e-9));
var table = KeyLayout.RowCounts.SelectMany((n, row) => Enumerable.Range(0, n).Select(c => (KeyLayout.RowCounts.Take(row).Sum() + c, row, c))).ToList();
Check("the photo's layout is used only for a board that matches", KeychronBoard.Matches(table, 97) && !KeychronBoard.Matches([.. table.Skip(1)], 96) && !KeychronBoard.Matches([.. table.Select(c => (c.Item1, c.row, -c.c))], 97));
{
    Scene Of(Effect e, double speed = 0.4) => Scene.Default with { Effect = e, Color = new(0, 0, 255), Brightness = 0.5, Speed = speed };
    Check("wireless look: a solid colour keeps its colour and brightness", BoardLook.Closest(Of(Effect.Solid), true) is { Effect: 1, Brightness: 128, Hue: 170, Saturation: 255 });
    Check("wireless look: off is dark", BoardLook.Closest(Of(Effect.Off), true).Brightness == 0 && BoardLook.Closest(Of(Effect.Fire), false).Brightness == 0);
    Check("wireless look: every effect has one, and faster is faster", Enum.GetValues<Effect>().All(e => BoardLook.Closest(Of(e), true) is { Effect: >= 1 and <= 22 }) && BoardLook.Closest(Of(Effect.Rainbow, 0.9), true).Speed > BoardLook.Closest(Of(Effect.Rainbow, 0.2), true).Speed);
    Check("wireless look: boards with another list only get a steady colour", Enum.GetValues<Effect>().All(e => BoardLook.Closest(Of(e), true, false).Effect == 1));
    var look = BoardLook.Closest(Of(Effect.Comet), true);
    Check("wireless look: a rounded brightness isn't a change, anything else is", new BoardLook(5, 180, 55, 0, 255).Matches(new(5, 179, 55, 0, 255)) && !new BoardLook(5, 180, 55, 0, 255).Matches(new(5, 100, 55, 0, 255)) && !new BoardLook(5, 180, 55, 0, 255).Matches(new(3, 180, 55, 0, 255)));
    Check("wireless look: written and read the same", BoardLook.Parse(look.ToString()) == look && BoardLook.Parse("") == null && BoardLook.Parse("1 2 3 4 999") == null && BoardLook.Parse(null) == null);
}
Check("a keyboard that slips to its own effect is put back, one switched off is not", KeychronBoard.NeedsPerKey(3, 23) && !KeychronBoard.NeedsPerKey(23, 23) && !KeychronBoard.NeedsPerKey(0, 23));

// Engine against stand-in devices: one healthy, one that fails once and must come back.
var good = new Fake("good"); int opened = 0; Fake? flaky = null;
var off = new ZoneSetting { Leds = 4 };
using (var e = new Engine(z => z.Id == "good" ? off : new() { Leds = 999 }, ("a", () => good), ("b", () => { opened++; return flaky = new Fake("flaky") { FailAt = opened == 1 ? 3 : -1 }; })) { Scene = s })
{
    Thread.Sleep(500);
    Check("scene reaches the device", good.Last is { Length: 4 } l && l[0] == new Rgb(128, 0, 0));
    int n = good.Count; Thread.Sleep(400);
    Check("still scenes aren't resent constantly", good.Count - n <= 1);
    Check("LED count is capped at the device's limit", flaky?.Last?.Length == 8);
    e.Flash("good"); Thread.Sleep(600);
    Check("flash overrides the scene", good.Seen.Contains(Rgb.White));
    e.Single = ("good", 6); Thread.Sleep(300);
    Check("LED test shows the newest white and the passed ones blue, past the set count", good.Last is { Length: 8 } q && q[6] == Rgb.White && q.Count(c => c == Rgb.White) == 1 && q.Take(6).All(c => c.B > c.R && c.R == 0) && q[7] == Rgb.Black);
    e.Single = null; Thread.Sleep(300);
    Check("the scene returns afterwards", good.Last is { Length: 4 });
    off.On = false; Thread.Sleep(3000);
    Check("a zone switched off goes black", good.Last![0] == Rgb.Black);
    e.Scene = s with { Effect = Effect.Rainbow }; Thread.Sleep(600);
    Check("a failed device is found again", opened >= 2 && flaky!.Count > 3);
}
Check("devices are released on exit", good.Closed && flaky!.Closed);
RawSensor Raw(string id, string kind, string name, float? v, string device = "Nuvoton NCT6798D", string of = "SuperIO") => new(id, device, of, name, kind, v);
RawSensor[] pc = [Raw("/lpc/x/temperature/1", "Temperature", "Temperature #1", 33.5f), Raw("/lpc/x/temperature/2", "Temperature", "Temperature #2", 34), Raw("/lpc/x/temperature/5", "Temperature", "Temperature #5", -11),
    Raw("/lpc/x/fan/0", "Fan", "Fan #1", 0), Raw("/lpc/x/fan/1", "Fan", "Fan #2", 752), Raw("/lpc/x/fan/3", "Fan", "Fan #4", 1115), Raw("/c/22", "Temperature", "CPU Package", 37, "i7", "Cpu"), Raw("/c/23", "Temperature", "P-Core #1 Distance to TjMax", 60, "i7", "Cpu"),
    Raw("/gpu-nvidia/0/temperature/0", "Temperature", "GPU Core", 54, "RTX", "GpuNvidia"), Raw("/gpu-nvidia/0/fan/1", "Fan", "GPU Fan 1", 0, "RTX", "GpuNvidia"), Raw("/gpu-nvidia/0/fan/2", "Fan", "GPU Fan 2", 900, "RTX", "GpuNvidia")];
var picked = SensorFeed.Pick(pc, "ASUSTeK COMPUTER INC. PRIME B760M-A AX6 II");
Check("sensors in plain words", picked.Select(r => r.Name).SequenceEqual(["CPU", "Graphics card", "Motherboard", "CPU fan", "Chassis fan 1", "Chassis fan 2", "Graphics card fans"]) && picked[2].Value == 34 && picked[^1].Value == 900);
Check("empty fan headers can be told apart", picked.Where(SensorFeed.MayBeEmpty).Select(r => r.Name).SequenceEqual(["Chassis fan 1"]));
Check("other boards don't get guessed names", SensorFeed.Pick(pc, "Other board").Any(r => r.Name == "Board fan 2") && SensorFeed.Pick([Raw("/c/22", "Temperature", "CPU Package", null, "i7", "Cpu")], "").Count == 0);
using (var wire = new MemoryStream()) { SensorLink.Write(wire, pc); wire.Position = 0; Check("sensors survive the trip", SensorLink.Read(wire).SequenceEqual(pc)); }
try { SensorLink.Read(new MemoryStream([255, 255, 255, 127, 0])); Check("odd sensor data is refused", false); } catch (IOException) { Check("odd sensor data is refused", true); }

await OpenRgbTests.Run(Check);

string[] order = ["1.1.0", "1.2.0-beta.1", "1.2.0-beta.2", "1.2.0-beta.10", "1.2.0", "1.10.0", "2.0.0-beta.1"];
Check("versions are put in order", Enumerable.Range(0, order.Length).All(i => Enumerable.Range(0, order.Length).All(j => Updates.Newer("v" + order[i], order[j]) == i > j)));
Check("odd answers about versions are ignored", new[] { "", "[]", "<html>", "{}", "{\"tag_name\":7}", "{\"tag_name\":\"v9.9.9/../../x\"}", "{\"tag_name\":\"latest\"}" }.All(a => Updates.Parse(a) == null) && Updates.Parse("{\"tag_name\":\"v1.3.0\"}") == "1.3.0" && !Updates.Newer(null, "1.0.0"));

string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
string clean = Report.Clean($@"Can't open \\?\hid#vid_1b1c&pid_1b73#SERIAL123#{{x}} or {home}\AppData\a.json or C:\Users\Somebody Else\b, {Environment.UserName} on {Environment.MachineName}");
Check("reports leave out names, folders and serial numbers", clean == @"Can't open (device) or (home)\AppData\a.json or (home)\b, (name) on (name)");
var (small, whole) = Report.Link("Fan & strip: 50% dim?\nMore #here", "- a");
Check("report link holds exactly what was written", !whole && Uri.UnescapeDataString(small).EndsWith("?title=Fan & strip: 50% dim?&body=" + Report.Text("Fan & strip: 50% dim?\nMore #here", "- a")) && small.Count(c => c == '&') == 1 && !small.Contains('#'));
var (big, cut) = Report.Link("Dark", string.Concat(Enumerable.Repeat("- a long line of details\n", 900)));
Check("a long report is shortened, keeping the words", cut && big.Length <= 5000 && big.Contains("Dark"));
var (wide, cutToo) = Report.Link(string.Concat(Enumerable.Repeat("😀", 1000)), "- a");
Check("long words in any script still make a link", cutToo && wide.Length is > 1000 and <= 5000 && !wide.Contains("%EF%BF%BD"));
Report.Note("Hub", new IOException("gone")); Report.Note("Hub", new IOException("gone"));
Check("repeated problems are counted", Report.Problems.Contains("Hub: IOException: gone (2 times)"));

Console.WriteLine(bad == 0 ? "all passed" : $"{bad} failed");
return bad;

class Fake(string id) : ILightDevice
{
    public int FailAt = -1; public volatile int Count; public volatile Rgb[]? Last; public bool Closed;
    public System.Collections.Concurrent.ConcurrentBag<Rgb> Seen = [];
    public IReadOnlyList<Zone> Zones { get; } = [new(id, id, "", 4, 8)];
    public int MinFrameMs => 20;
    public void Send(Zone z, Rgb[] l) { if (++Count == FailAt) throw new IOException("unplugged"); Last = l; Seen.Add(l[0]); }
    public void Dispose() => Closed = true;
}
