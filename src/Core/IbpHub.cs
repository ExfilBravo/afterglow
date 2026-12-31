using System.IO.Ports;
using Microsoft.Win32;

namespace Afterglow.Core;

/// <summary>
/// iBUYPOWER Mini Hub (USB serial 3402:0900). It answers the same firmware request as HYTE's Nexus hubs,
/// so it is driven with their colour command. It doesn't report what is plugged into it.
/// </summary>
public sealed class IbpHub : ILightDevice
{
    readonly SerialPort _port;
    public IReadOnlyList<Zone> Zones { get; } =
        [.. Enumerable.Range(1, 3).Select(i => new Zone($"ibp-{i}", $"Hub port {i}", "iBUYPOWER hub", 60, 200))];
    public int MinFrameMs => 16;

    IbpHub(SerialPort port) => _port = port;

    public static IbpHub? Find()
    {
        foreach (string name in PortNames())
        {
            var p = new SerialPort(name, 2000000) { ReadTimeout = 300, WriteTimeout = 500, DtrEnable = true };
            try
            {
                p.Open();
                p.DiscardInBuffer();
                p.Write([0xFF, 0xDD, 0x02, 0x00], 0, 4);
                Thread.Sleep(120);
                var b = new byte[Math.Max(2, p.BytesToRead)];
                if (p.BytesToRead >= 4) { p.Read(b, 0, b.Length); if (b[0] == 0xFF && b[1] == 0xDD) return new(p); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException) { }
            p.Dispose();
        }
        return null;
    }

    static List<string> PortNames()
    {
        var present = SerialPort.GetPortNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\VID_3402&PID_0900");
        foreach (var id in root?.GetSubKeyNames() ?? [])
        {
            using var k = root!.OpenSubKey(id + @"\Device Parameters");
            if (k?.GetValue("PortName") is string n && present.Contains(n)) names.Add(n);
        }
        return names;
    }

    public void Send(Zone zone, Rgb[] leds)
    {
        var p = Packet((byte)(zone.Id[^1] - '0'), leds);
        _port.Write(p, 0, p.Length);
        if (_port.BytesToRead > 0) _port.DiscardInBuffer();
    }

    public static byte[] Packet(byte port, Rgb[] leds)
    {
        var b = new byte[7 + leds.Length * 3];
        (b[0], b[1], b[2], b[3], b[4], b[5]) = (0xFF, 0xEE, 0x01, port, (byte)(leds.Length >> 8), (byte)leds.Length);
        for (int i = 0; i < leds.Length; i++) (b[7 + i * 3], b[8 + i * 3], b[9 + i * 3]) = (leds[i].G, leds[i].R, leds[i].B);
        return b;
    }

    public void Dispose() => _port.Dispose();
}
