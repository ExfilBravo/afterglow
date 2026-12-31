using System.IO.Pipes;
using Afterglow.Core;
using LibreHardwareMonitor.Hardware;

/// <summary>
/// Reads temperatures and fan speeds for the app. A process of its own, so trouble here can't stop the memory lights.
/// It never sets anything: no fan control is touched. Memory and drives are left out, because the memory bus is busy
/// with the lights and asking drives can wake them.
/// </summary>
static class SensorServer
{
    public static int Run()
    {
        using var one = new Mutex(true, @"Global\Afterglow.SensorHelper", out bool first);
        if (!first) return 0;
        using var pipe = Server.Open(SensorLink.Pipe);
        if (!Server.WaitForApp(pipe)) return 0;
        Computer? pc = null;
        try
        {
            pc = new Computer { IsMotherboardEnabled = true, IsCpuEnabled = true, IsGpuEnabled = true };
            pc.Open();
            while (pipe.ReadByte() >= 0) SensorLink.Write(pipe, Read(pc));
        }
        catch (IOException) { } // the app closed
        finally { pc?.Close(); }
        return 0;
    }

    public static List<RawSensor> Read(Computer pc)
    {
        var all = new List<RawSensor>();
        void Add(IHardware h)
        {
            h.Update();
            foreach (var s in h.Sensors)
                if (s.SensorType is SensorType.Temperature or SensorType.Fan)
                    all.Add(new(s.Identifier.ToString(), h.Name, h.HardwareType.ToString(), s.Name, s.SensorType.ToString(), s.Value is { } v && float.IsFinite(v) ? v : null));
            foreach (var sub in h.SubHardware) Add(sub);
        }
        foreach (var h in pc.Hardware) Add(h);
        return all;
    }

    /// <summary>For checking what a PC offers: writes every reading to a file.</summary>
    public static int Dump(string file)
    {
        var pc = new Computer { IsMotherboardEnabled = true, IsCpuEnabled = true, IsGpuEnabled = true };
        pc.Open();
        Read(pc);
        Thread.Sleep(1000);
        File.WriteAllLines(file, Read(pc).Select(s => $"{s.DeviceKind} | {s.Device} | {s.Kind} | {s.Name} | {s.Value} | {s.Id}"));
        pc.Close();
        return 0;
    }
}
