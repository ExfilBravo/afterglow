using System.Diagnostics;
using System.IO.Pipes;

namespace Afterglow.Core;

/// <summary>Memory sticks with ENE lighting, through the RAM helper.</summary>
public sealed class RamSticks : ILightDevice
{
    static long _retryAt;
    readonly NamedPipeClientStream _pipe;
    public IReadOnlyList<Zone> Zones { get; }
    public int MinFrameMs => 25;
    public static bool Enabled => File.Exists(RamLink.Exe);

    RamSticks(NamedPipeClientStream pipe, byte[] leds)
    {
        _pipe = pipe;
        Zones = [.. leds.Select((n, i) => new Zone($"ram-{i + 1}", $"RAM stick {i + 1}", $"{n} LEDs", n, n) { Fixed = true })];
    }

    /// <summary>RAM lights are on unless the user said no, so the first launch sets them up by itself.</summary>
    /// <param name="choice">Null until the user has accepted or declined.</param>
    public static bool ShouldSetUp(bool? choice, bool driverInstalled, bool enabled) => choice == null && driverInstalled && !enabled;

    public static void RetryNow() => _retryAt = 0;

    public static RamSticks? Find() => Find(startHelper: true);

    /// <param name="startHelper">False to use only a helper that is already running.</param>
    public static RamSticks? Find(bool startHelper)
    {
        if (startHelper && (!Enabled || Environment.TickCount64 < _retryAt)) return null;
        _retryAt = Environment.TickCount64 + 30000; // don't keep restarting the helper if there's nothing to find
        var pipe = new NamedPipeClientStream(".", RamLink.Pipe, PipeDirection.InOut);
        try
        {
            try { pipe.Connect(200); }
            catch (TimeoutException) when (startHelper)
            {
                using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), ["/run", "/tn", RamLink.TaskName]) { CreateNoWindow = true, UseShellExecute = false });
                p?.WaitForExit(3000);
                pipe.Connect(5000);
            }
            int count = pipe.ReadByte();
            if (count > 0)
            {
                var leds = new byte[count];
                pipe.ReadExactly(leds);
                _retryAt = 0;
                return new(pipe, leds);
            }
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { }
        pipe.Dispose();
        return null;
    }

    public void Send(Zone zone, Rgb[] leds)
    {
        var b = new byte[1 + leds.Length * 3];
        b[0] = (byte)(zone.Id[^1] - '1');
        for (int i = 0; i < leds.Length; i++) (b[1 + i * 3], b[2 + i * 3], b[3 + i * 3]) = (leds[i].R, leds[i].G, leds[i].B);
        _pipe.Write(b);
        if (_pipe.ReadByte() != 1) throw new IOException("The memory stick didn't take the colours.");
    }

    public void Dispose() => _pipe.Dispose();
}
