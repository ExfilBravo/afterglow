using System.Text;

namespace Afterglow.Core;

/// <summary>ASUS motherboard RGB controller (USB 0B05:19AF): the addressable headers on the board.</summary>
public sealed class AuraBoard : ILightDevice
{
    const int LedsPerPacket = 20;
    readonly HidLink _hid;
    public string Firmware { get; }
    public IReadOnlyList<Zone> Zones { get; }
    public int MinFrameMs => 16;

    AuraBoard(HidLink hid, string firmware, List<Zone> zones) { _hid = hid; Firmware = firmware; Zones = zones; }

    public static AuraBoard? Find()
    {
        var hid = HidLink.Open(0x0B05, 0x19AF, 0xFF7200A1);
        if (hid == null) return null;
        try
        {
            var fw = hid.Ask([0xEC, 0x82], r => r[1] == 0x02);
            var channels = new List<byte>();
            var zones = new List<Zone>();
            for (byte c = 0; c < 16; c++)
            {
                hid.Write([0xEC, 0x31, c]);
                var r = hid.Ask([0xEC, 0xB1], x => x[1] == 0x31 && x[2] == c);
                if (r == null || r[3] == 0) break;
                channels.Add(c);
                if ((r[3] & 0xF0) != 0x20) continue; // addressable headers only
                int header = r[3] & 0x0F;
                zones.Add(new($"aura-{header}", $"Board header {header + 1}", "Motherboard", 60, r[5]));
            }
            if (zones.Count == 0) { hid.Dispose(); return null; }

            hid.Write([0xEC, 0x52, 0x53, 0x00, 0x01]); // plain addressable protocol
            Thread.Sleep(60);
            foreach (byte c in channels) hid.Write([0xEC, 0x35, c, 0x00, 0x00, 0xFF]); // host-driven colours
            return new(hid, fw == null ? "" : Encoding.ASCII.GetString(fw, 2, 16).TrimEnd('\0'), zones);
        }
        catch { hid.Dispose(); throw; }
    }

    public void Send(Zone zone, Rgb[] leds)
    {
        foreach (var p in Packets((byte)(zone.Id[^1] - '0'), leds)) _hid.Write(p);
    }

    /// <summary>Colour frame split into reports; the last one carries the apply flag.</summary>
    public static List<byte[]> Packets(byte header, Rgb[] leds)
    {
        var list = new List<byte[]>();
        for (int at = 0; at < leds.Length; at += LedsPerPacket)
        {
            int n = Math.Min(LedsPerPacket, leds.Length - at);
            var b = new byte[65];
            b[0] = 0xEC;
            b[1] = 0x40;
            b[2] = (byte)(header | (at + n >= leds.Length ? 0x80 : 0));
            b[3] = (byte)at;
            b[4] = (byte)n;
            for (int i = 0; i < n; i++) (b[5 + i * 3], b[6 + i * 3], b[7 + i * 3]) = (leds[at + i].R, leds[at + i].G, leds[at + i].B);
            list.Add(b);
        }
        return list;
    }

    public void Dispose() => _hid.Dispose();
}
