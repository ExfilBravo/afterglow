using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Afterglow.Core;

/// <summary>
/// Lights that OpenRGB controls, reached through its SDK server on this PC. It knows hundreds of devices Afterglow
/// doesn't. Nothing is changed on a device until the user switches it on here, and its own lighting is put back
/// afterwards. Written from OpenRGB's SDK documentation.
/// </summary>
public sealed class OpenRgb : ILightDevice
{
    public const int Port = 6742;
    const int Speaks = 5; // the newest version of the protocol used here; newer servers still accept it
    const int Biggest = 8 << 20;
    const int Count = 0, Data = 1, Version = 40, ClientName = 50, ListChanged = 100, Resize = 1000, Leds = 1050, CustomMode = 1100, SetMode = 1101;

    sealed record Mode(string Name, uint Flags, uint Colours, byte[] Raw)
    {
        const uint SavesItself = 1 << 9;
        /// <summary>Colours sent often would wear out a device that stores each one, so only a true live mode will do.</summary>
        public bool Live => Name == "Direct" && Colours == 1 && (Flags & SavesItself) == 0;
        public bool Stored => (Flags & SavesItself) != 0;
    }
    sealed record Area(string Name, int Type, int Least, int Most, int Leds, bool Sizable, int[,]? Map, int First);
    /// <summary>One device as OpenRGB describes it.</summary>
    sealed class Controller
    {
        public int Index, Type, Active;
        public int Nth;
        public string Name = "", Serial = "", Location = "", Id = "", Shown = "";
        public List<Mode> Modes = [];
        public List<Area> Areas = [];
        public string[] LedNames = [];
        public Rgb[] Colours = [];
        public readonly HashSet<int> On = [];
        public bool Changed;
        public bool Live => Modes.FirstOrDefault(m => m.Name == "Direct" && m.Colours is 1 or 2)?.Live == true;
    }

    /// <summary>How each device was lit before Afterglow took over. Kept while the app runs, since OpenRGB may restart.</summary>
    static readonly ConcurrentDictionary<string, (int Mode, byte[] Raw, Rgb[] Colours)> Before = new();

    readonly Socket _s;
    int _version;
    readonly List<Controller> _all = [];
    readonly Dictionary<string, (Controller C, int Area)> _where = [];
    readonly Dictionary<string, (int Leds, long Since)> _wanted = [];
    readonly HashSet<(string, int)> _asked = []; // a size OpenRGB refuses isn't asked for again
    bool _lost;

    public IReadOnlyList<Zone> Zones { get; private set; } = [];
    public int MinFrameMs => 33;
    /// <summary>Devices whose lights can't be changed smoothly, by name.</summary>
    public IReadOnlyList<string> CannotAnimate { get; private set; } = [];

    /// <summary>Null when OpenRGB isn't connected.</summary>
    public static OpenRgb? Current { get; private set; }

    OpenRgb(Socket s) => _s = s;

    public static OpenRgb? Find(int port = Port)
    {
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, SendTimeout = 3000, ReceiveTimeout = 3000 };
        OpenRgb? it = null;
        try
        {
            // Only ever this PC.
            using (var limit = new CancellationTokenSource(400)) s.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), limit.Token).AsTask().GetAwaiter().GetResult();
            it = new(s);
            it.Start();
            return Current = it;
        }
        catch (Exception e) when (e is SocketException or IOException or OperationCanceledException) { if (it != null) it._lost = true; s.Dispose(); return null; }
    }

    void Start()
    {
        Send(0, Version, BitConverter.GetBytes(Speaks));
        _s.ReceiveTimeout = 1500;
        try { _version = Math.Min(Speaks, BitConverter.ToInt32(Await(Version))); }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut) { } // the first servers didn't answer this
        _s.ReceiveTimeout = 3000;
        Send(0, ClientName, [.. "Afterglow"u8, 0]);
        Send(0, Count, []);
        var n = Await(Count);
        int count = n.Length >= 4 ? BitConverter.ToInt32(n) : 0;
        if (count is < 0 or > 1000) throw new IOException("OpenRGB sent something odd.");
        for (int i = 0; i < count; i++) _all.Add(Ask(i));
        Name(_all);
        List();
    }

    Controller Ask(int index)
    {
        Send(index, Data, _version > 0 ? BitConverter.GetBytes(_version) : []);
        var c = Read(Await(Data).AsSpan(4), _version);
        c.Index = index;
        return c;
    }

    /// <summary>Tells devices with the same name apart, the same way each time.</summary>
    static void Name(List<Controller> all)
    {
        foreach (var same in all.GroupBy(c => (c.Name, c.Serial)))
        {
            int n = 0;
            foreach (var c in same) c.Id = $"orgb-{Slug(c.Name)}{(c.Serial == "" ? "" : "-" + Slug(c.Serial))}-{++n}";
        }
        foreach (var same in all.GroupBy(c => c.Name))
        {
            int n = 0;
            foreach (var c in same) { c.Nth = n++; c.Shown = same.Count() == 1 ? c.Name : $"{c.Name} {n}"; }
        }
    }

    static string Slug(string s) => string.Concat(s.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_'));

    void List()
    {
        _where.Clear();
        var zones = new List<Zone>();
        foreach (var c in _all.Where(c => c.Live))
        {
            var made = Describe(c);
            foreach (var (z, area) in made) _where[z.Id] = (c, area);
            zones.AddRange(made.Select(m => m.Zone));
        }
        Zones = zones;
        CannotAnimate = [.. _all.Where(c => !c.Live && c.Colours.Length > 0).Select(c => c.Shown)];
    }

    /// <summary>For tests and pictures: the lights in a saved set of descriptions, each with its length in front.</summary>
    public static List<Zone> Saved(byte[] file, int version)
    {
        var all = new List<Controller>();
        for (int at = 0; at < file.Length;)
        {
            int size = BitConverter.ToInt32(file, at);
            all.Add(Read(file.AsSpan(at + 4, size), version));
            at += 4 + size;
        }
        Name(all);
        return [.. all.Where(c => c.Live).SelectMany(Describe).Select(d => d.Zone)];
    }

    static readonly string[] Liquid = ["Kraken", "Hydro", "Liquid", "AIO", "Pump", "Celsius", "Ryujin", "Ryuo", "Water", "H100", "H115", "H150", "Elite LCD", "Galahad", "Lumen"];

    static List<(Zone Zone, int Area)> Describe(Controller c)
    {
        var made = new List<(Zone, int)>();
        var used = c.Areas.Select((a, i) => (Area: a, At: i)).Where(a => a.Area.Leds > 0 || a.Area.Sizable).ToList();
        // A keyboard's keys are its biggest zone; the rest are logos and edge lights.
        int main = c.Type is 5 or 18 or 19 && used.Count > 0 ? used.MaxBy(a => (a.Area.Map != null ? 10000 : 0) + a.Area.Leds).At : -1;
        // A cooler's biggest zone is taken to be its fan or pump; the rest, and fan hubs, are matched by hand.
        int cools = c.Type == 3 && used.Count > 0 ? used.MaxBy(a => a.Area.Leds).At : -1;
        bool liquid = Liquid.Any(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
        foreach (var (a, i) in used)
        {
            var what = c.Type switch
            {
                0 => a.Sizable ? Thing.Port : Thing.Board,
                1 => Thing.Ram,
                2 => Thing.Gpu,
                3 or 4 or 15 => Thing.Port,
                5 or 18 or 19 => Thing.Keyboard,
                6 => Thing.Mouse,
                7 => Thing.Mat,
                8 => Thing.Headset,
                _ => Thing.Other,
            };
            int most = a.Sizable ? Math.Clamp(a.Most, 1, 500) : a.Leds;
            int start = a.Sizable ? Math.Min(most, a.Leds > 0 ? a.Leds : 60) : a.Leds;
            string size = a.Sizable ? "" : a.Leds == 1 ? "1 LED" : $"{a.Leds} LEDs";
            // The list has room for a short name, so the device goes on the line below.
            bool lone = used.Count == 1;
            string detail = lone ? size == "" ? "Through OpenRGB" : size + ", through OpenRGB" : size == "" ? c.Shown : $"{c.Shown}, {size}";
            var z = new Zone($"{c.Id}-{i}", lone || a.Name == "" ? c.Shown : a.Name, detail, start, most)
            { Fixed = !a.Sizable, What = what, OptIn = true, Device = c.Id, DeviceName = c.Shown, Nth = c.Nth, Likely = i != cools || a.Sizable ? null : liquid ? Part.Pump : Part.Cpu, Twin = Twin(c) };
            if (i == main)
            {
                var keys = a.Map != null ? KeyLayout.From(c.LedNames.AsSpan(a.First, a.Leds), a.Map) : KeyLayout.Areas(a.Leds);
                z = z with { Points = keys.Points, Caps = keys.Caps, CapLeds = keys.CapLeds };
            }
            made.Add((z, i));
        }
        return made;
    }

    /// <summary>Devices Afterglow also drives by itself. Its own way wins while it works, so the two never fight.</summary>
    static string? Twin(Controller c)
    {
        bool Usb(string vendor, string product) => c.Location.Contains($"vid_{vendor}&pid_{product}", StringComparison.OrdinalIgnoreCase);
        return Usb("0b05", "19af") ? "aura-" : Usb("3402", "0900") ? "ibp-" : Usb("3434", "") ? "keychron" : c.Type == 1 ? "ram-" : null;
    }

    static Controller Read(ReadOnlySpan<byte> d, int v)
    {
        try
        {
            var r = new Reader(d);
            var c = new Controller { Type = r.Int(), Name = r.Text() };
            if (v >= 1) r.Text(); // vendor
            r.Text(); r.Text(); // description, version
            c.Serial = r.Text();
            c.Location = r.Text();
            int modes = r.Short();
            c.Active = r.Int();
            for (int i = 0; i < modes; i++)
            {
                int from = r.At;
                string name = r.Text();
                r.Int();
                uint flags = (uint)r.Int();
                r.Skip(v >= 3 ? 4 * 8 : 4 * 5); // speed, brightness and colour limits, speed, brightness
                r.Int(); // direction
                uint colours = (uint)r.Int();
                r.Skip(r.Short() * 4);
                c.Modes.Add(new(name, flags, colours, d[from..r.At].ToArray()));
            }
            int zones = r.Short(), first = 0;
            for (int i = 0; i < zones; i++)
            {
                string name = r.Text();
                int type = r.Int(), least = r.Int(), most = r.Int(), leds = r.Int();
                int[,]? map = null;
                if (r.Short() > 0)
                {
                    int h = r.Int(), w = r.Int();
                    if (h is < 0 or > 256 || w is < 0 or > 256) throw new IOException("OpenRGB sent something odd.");
                    map = new int[h, w];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) map[y, x] = r.Int(); // -1 where there's no key
                    if (h * w == 0) map = null;
                }
                if (v >= 4) for (int n = r.Short(); n > 0; n--) { r.Text(); r.Skip(12); } // segments
                int flags = v >= 5 ? r.Int() : least != most ? 2 : 0;
                if ((flags & 1) != 0) leds = Math.Min(leds, 1); // its size only matters to its built-in effects
                if (leds is < 0 or > 65535) throw new IOException("OpenRGB sent something odd.");
                c.Areas.Add(new(name, type, least, most, leds, (flags & 2) != 0 && most > 1, map, first));
                first += leds;
            }
            c.LedNames = new string[r.Short()];
            for (int i = 0; i < c.LedNames.Length; i++) { c.LedNames[i] = r.Text(); r.Int(); }
            c.Colours = new Rgb[r.Short()];
            for (int i = 0; i < c.Colours.Length; i++) { int n = r.Int(); c.Colours[i] = new((byte)n, (byte)(n >> 8), (byte)(n >> 16)); }
            if (first > c.Colours.Length || first > c.LedNames.Length) throw new IOException("OpenRGB sent something odd.");
            return c;
        }
        catch (ArgumentOutOfRangeException e) { throw new IOException("OpenRGB sent something odd.", e); }
    }

    ref struct Reader(ReadOnlySpan<byte> d)
    {
        readonly ReadOnlySpan<byte> _d = d;
        public int At { get; private set; }
        public int Int() { int v = BinaryPrimitives.ReadInt32LittleEndian(_d.Slice(At, 4)); At += 4; return v; }
        public int Short() { int v = BinaryPrimitives.ReadUInt16LittleEndian(_d.Slice(At, 2)); At += 2; return v; }
        public void Skip(int n) { _ = _d.Slice(At, n); At += n; }
        public string Text() { int n = Short(); var s = _d.Slice(At, n); At += n; return Encoding.UTF8.GetString(s).TrimEnd('\0').Trim(); }
    }

    void Send(int device, int what, ReadOnlySpan<byte> body)
    {
        var p = new byte[16 + body.Length];
        "ORGB"u8.CopyTo(p);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(4), device);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(8), what);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(12), body.Length);
        body.CopyTo(p.AsSpan(16));
        for (int at = 0; at < p.Length;) at += _s.Send(p.AsSpan(at));
    }

    (int What, byte[] Body) Receive()
    {
        byte[] Take(int n)
        {
            var b = new byte[n];
            for (int at = 0; at < n;) { int got = _s.Receive(b.AsSpan(at)); if (got == 0) throw new IOException("OpenRGB closed."); at += got; }
            return b;
        }
        var h = Take(16);
        int size = BitConverter.ToInt32(h, 12);
        if (!h.AsSpan(0, 4).SequenceEqual("ORGB"u8) || size is < 0 or > Biggest) throw new IOException("OpenRGB sent something odd.");
        return (BitConverter.ToInt32(h, 8), Take(size));
    }

    byte[] Await(int what)
    {
        for (int i = 0; i < 1000; i++)
        {
            var (got, body) = Receive();
            if (got == what) return body.Length >= 4 ? body : throw new IOException("OpenRGB sent something odd.");
            if (got == ListChanged) throw new IOException("OpenRGB's devices changed.");
        }
        throw new IOException("OpenRGB didn't answer.");
    }

    public void Send(Zone zone, Rgb[] leds)
    {
        try
        {
            if (!_where.TryGetValue(zone.Id, out var at)) return;
            var (c, i) = at;
            if (c.On.Count == 0) TakeOver(c);
            c.On.Add(i);
            if (c.Areas[i].Sizable && Settled(zone.Id, leds.Length) && c.Areas[i].Leds != leds.Length && _asked.Add((zone.Id, leds.Length)))
            {
                // OpenRGB has to know how long the strip is before it lights it.
                Send(c.Index, Resize, [.. BitConverter.GetBytes(i), .. BitConverter.GetBytes(leds.Length)]);
                var now = Ask(c.Index);
                if (now.Name != c.Name || now.Areas.Count != c.Areas.Count) throw new IOException("OpenRGB's devices changed.");
                var old = c.Colours;
                (c.Areas, c.LedNames, c.Colours) = (now.Areas, now.LedNames, now.Colours);
                for (int n = 0; n < Math.Min(old.Length, c.Colours.Length); n++) c.Colours[n] = old[n];
            }
            var a = c.Areas[i];
            for (int n = 0; n < a.Leds; n++) c.Colours[a.First + n] = n < leds.Length ? leds[n] : Rgb.Black;
            c.Changed = true;
        }
        catch (SocketException e) { _lost = true; throw new IOException("OpenRGB closed.", e); }
        catch (IOException) { _lost = true; throw; }
    }

    /// <summary>True once the length has stopped changing, so typing 120 doesn't resize to 1 and 12 on the way.</summary>
    bool Settled(string id, int leds)
    {
        long now = Environment.TickCount64;
        if (!_wanted.TryGetValue(id, out var w)) { _wanted[id] = (leds, now); return true; }
        if (w.Leds != leds) { _wanted[id] = (leds, now); return false; }
        return now - w.Since > 1200;
    }

    void TakeOver(Controller c)
    {
        if (c.Active >= 0 && c.Active < c.Modes.Count) Before.TryAdd(c.Id, (c.Active, c.Modes[c.Active].Raw, [.. c.Colours]));
        Send(c.Index, CustomMode, []);
    }

    /// <summary>Sends each device that changed all its colours at once.</summary>
    public void EndFrame()
    {
        try
        {
            while (_s.Available > 0) if (Receive().What == ListChanged) throw new IOException("OpenRGB's devices changed.");
            if (_s.Poll(0, SelectMode.SelectRead) && _s.Available == 0) throw new IOException("OpenRGB closed.");
            foreach (var c in _all.Where(c => c.Changed)) { SendColours(c, c.Colours); c.Changed = false; }
        }
        catch (SocketException e) { _lost = true; throw new IOException("OpenRGB closed.", e); }
        catch (IOException) { _lost = true; throw; }
    }

    void SendColours(Controller c, Rgb[] colours)
    {
        var b = new byte[6 + colours.Length * 4];
        BinaryPrimitives.WriteInt32LittleEndian(b, b.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), (ushort)colours.Length);
        for (int i = 0; i < colours.Length; i++) (b[6 + i * 4], b[7 + i * 4], b[8 + i * 4]) = (colours[i].R, colours[i].G, colours[i].B);
        Send(c.Index, Leds, b);
    }

    /// <summary>Switched off here: once none of a device's lights are used, it gets its own lighting back.</summary>
    public void Release(Zone zone)
    {
        try
        {
            if (!_where.TryGetValue(zone.Id, out var at) || !at.C.On.Remove(at.Area)) return;
            var (c, i) = at;
            if (c.On.Count == 0) { GiveBack(c); return; }
            c.Colours.AsSpan(c.Areas[i].First, c.Areas[i].Leds).Clear();
            c.Changed = true;
        }
        catch (SocketException e) { _lost = true; throw new IOException("OpenRGB closed.", e); }
    }

    void GiveBack(Controller c)
    {
        c.Changed = false;
        if (!Before.TryRemove(c.Id, out var was)) return;
        if (was.Colours.Length == c.Colours.Length) SendColours(c, was.Colours);
        // Setting a mode that stores itself is one write, but it may not be the mode it looks like; leave those alone.
        if (was.Mode < c.Modes.Count && !c.Modes[was.Mode].Stored)
            Send(c.Index, SetMode, [.. BitConverter.GetBytes(8 + was.Raw.Length), .. BitConverter.GetBytes(was.Mode), .. was.Raw]);
    }

    public void Dispose()
    {
        if (Current == this) Current = null;
        try
        {
            // After a lost connection the next one carries on, so there is nothing to put back yet.
            if (!_lost) foreach (var c in _all.Where(c => c.On.Count > 0)) GiveBack(c);
            if (!_lost) _s.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
        _s.Dispose();
    }
}
