using HidSharp;

namespace Afterglow.Core;

/// <summary>
/// A Keychron keyboard on its USB cable, one colour per key. Keys can't be dimmed one by one: brightness is
/// for the whole board. Nothing is saved to the keyboard, and its own lighting is put back when the app lets go.
/// </summary>
public sealed class KeychronBoard : ILightDevice
{
    const int LinkReceiver = 0xD031; // the wireless receiver doesn't pass lighting commands on
    const byte Matrix = 3, Brightness = 1, EffectId = 2, ColorId = 4;
    const byte KeyRgb = 0xA8, LedCount = 5, LedsInRow = 6, GetType_ = 7, SetType = 8, GetColors = 9, SetColors = 10;
    const int PerPacket = 9;

    readonly HidLink _hid;
    readonly List<(byte Id, byte A, byte B)> _original = [];
    byte[] _originalKeys = [], _keys = [];
    byte _originalType;
    int _value = -1, _missed;
    byte _perKey;
    long _nextLook;
    public IReadOnlyList<Zone> Zones { get; private set; } = [];
    public int MinFrameMs => 25;

    KeychronBoard(HidLink hid) => _hid = hid;

    public static KeychronBoard? Find()
    {
        foreach (int pid in DeviceList.Local.GetHidDevices(0x3434).Select(d => d.ProductID).Distinct().Where(p => p != LinkReceiver))
        {
            var hid = HidLink.Open(0x3434, pid, 0xFF600061);
            if (hid == null) continue;
            var k = new KeychronBoard(hid);
            try { if (k.Start()) return k; }
            catch (Exception e) when (e is IOException or TimeoutException) { }
            k.Dispose();
        }
        return null;
    }

    bool Start()
    {
        int count = Key(LedCount) is { } r ? r[4] : 0;
        if (count == 0) return false;

        var keys = new byte[count * 3];
        for (int at = 0; at < count; at += PerPacket)
        {
            int n = Math.Min(PerPacket, count - at);
            if (Key(GetColors, (byte)at, (byte)n) is not { } c || c[3] != 0) return false;
            Array.Copy(c, 4, keys, at * 3, n * 3);
        }
        if (Key(GetType_) is not { } type) return false;
        var saved = new List<(byte, byte, byte)>();
        foreach (byte id in new[] { Brightness, ColorId, EffectId })
        {
            if (Get(id) is not { } v) return false;
            saved.Add((id, v.A, v.B));
        }
        // Everything needed to undo our changes is known from here on.
        (_originalKeys, _originalType) = (keys, type[4]);
        _original.AddRange(saved);
        _keys = [.. keys];

        // An out-of-range effect becomes the last one (mixed); per-key colour is the one before it.
        Set(EffectId, 0xFF);
        if (Get(EffectId) is not { A: > 1 and < 0xFF } last) return false;
        _perKey = (byte)(last.A - 1);
        Set(EffectId, _perKey);
        Key(SetType, 0);
        var (points, known) = Layout(count);
        Zones = [new("keychron", "Keychron keyboard", $"{count} keys, on its cable", count, count) { Fixed = true, CanDim = false, What = Thing.Keyboard, Points = points, Caps = known ? KeyLayout.Keys : null }];
        return true;
    }

    /// <summary>Where each LED sits, 0..1 in both directions, from the keyboard's own row and column table.</summary>
    ((double, double)[] Points, bool Known) Layout(int count)
    {
        var cells = new List<(int Led, int Row, int Col)>();
        for (byte row = 0; row < 6; row++)
            if (Key(LedsInRow, row, 0xFF, 0xFF, 0xFF) is { } r && r[3] == 0)
                for (int c = 0; c < 24; c++)
                    // Columns past the end read as LED 0, which really lives in the first cell.
                    if (r[4 + c] < count && (r[4 + c] != 0 || (row == 0 && c == 0))) cells.Add((r[4 + c], row, c));
        // A board that matches the photo gets its true positions, so patterns cross it evenly.
        if (Matches(cells, count)) return ([.. KeyLayout.Keys.Select(k => ((k.X + k.W / 2) / KeyLayout.Width, (k.Y + k.H / 2) / KeyLayout.Height))], true);
        var p = new (double, double)[count];
        double w = Math.Max(1, cells.Select(c => c.Col).DefaultIfEmpty().Max()), h = Math.Max(1, cells.Select(c => c.Row).DefaultIfEmpty().Max());
        foreach (var (led, row, col) in cells) p[led] = (col / w, row / h);
        return (p, false);
    }

    /// <summary>Same number of keys in every row, numbered left to right.</summary>
    public static bool Matches(IReadOnlyList<(int Led, int Row, int Col)> cells, int count) =>
        count == KeyLayout.Keys.Count && cells.OrderBy(c => c.Row).ThenBy(c => c.Col).Select(c => c.Led).SequenceEqual(Enumerable.Range(0, count))
        && cells.GroupBy(c => c.Row).OrderBy(g => g.Key).Select(g => g.Count()).SequenceEqual(KeyLayout.RowCounts);

    byte[]? Key(byte cmd, params byte[] a) => _hid.Ask([0, KeyRgb, cmd, .. a], r => r[1] == KeyRgb && r[2] == cmd, 250);
    (byte A, byte B)? Get(byte id) => _hid.Ask([0, 0x08, Matrix, id], r => r[1] == 0x08 && r[2] == Matrix && r[3] == id) is { } r ? (r[4], r[5]) : null;
    void Set(byte id, byte a, byte b = 0) => _hid.Ask([0, 0x07, Matrix, id, a, b], r => r[1] == 0x07 && r[3] == id, 250);

    public void Send(Zone zone, Rgb[] leds)
    {
        var (keys, value) = Convert(leds, _keys);
        SendKeys(keys);
        if (value != _value) { Set(Brightness, (byte)value); _value = value; }
        KeepPerKey();
    }

    /// <summary>
    /// The keyboard's own shortcuts and Keychron's app can pick another effect, which ignores our colours. This
    /// looks once a second and puts per-key colour back. Lights switched off at the keyboard (effect 0) stay off.
    /// </summary>
    void KeepPerKey()
    {
        if (Environment.TickCount64 < _nextLook) return;
        _nextLook = Environment.TickCount64 + 1000;
        if (Get(EffectId) is { } now && NeedsPerKey(now.A, _perKey)) Set(EffectId, _perKey);
        if (Key(GetType_) is { } type && type[4] != 0) Key(SetType, 0);
    }

    public static bool NeedsPerKey(byte effect, byte perKey) => effect != 0 && effect != perKey;

    /// <summary>Hue and saturation per key, plus one brightness for the board. Black keys keep their last colour.</summary>
    public static (byte[] Keys, int Value) Convert(Rgb[] leds, byte[] previous)
    {
        var keys = new byte[leds.Length * 3];
        double max = 0;
        for (int i = 0; i < leds.Length; i++)
        {
            var (h, s, v) = leds[i].ToHsv();
            max = Math.Max(max, v);
            if (v == 0) Array.Copy(previous, i * 3, keys, i * 3, 3);
            else (keys[i * 3], keys[i * 3 + 1], keys[i * 3 + 2]) = ((byte)(int)(h * 256), (byte)Math.Round(s * 255), 255);
        }
        return (keys, (int)Math.Round(max * 255));
    }

    void SendKeys(byte[] keys)
    {
        int count = keys.Length / 3;
        for (int at = 0; at < count; at += PerPacket)
        {
            int n = Math.Min(PerPacket, count - at);
            var part = keys.AsSpan(at * 3, n * 3);
            if (part.SequenceEqual(_keys.AsSpan(at * 3, n * 3))) continue;
            if (Key(SetColors, [(byte)at, (byte)n, .. part]) == null)
            {
                if (++_missed >= 4) throw new IOException("The keyboard stopped answering.");
                continue; // still marked as changed, so it goes out again next frame
            }
            _missed = 0;
            part.CopyTo(_keys.AsSpan(at * 3));
        }
    }

    public void Dispose()
    {
        try
        {
            if (_original.Count > 0)
            {
                _missed = 0;
                SendKeys(_originalKeys);
                Key(SetType, _originalType);
                foreach (var (id, a, b) in _original) Set(id, a, b);
            }
        }
        catch (Exception e) when (e is IOException or TimeoutException) { }
        _hid.Dispose();
    }
}
