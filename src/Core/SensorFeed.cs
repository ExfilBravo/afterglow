namespace Afterglow.Core;

/// <summary>One line on the Sensors page. Temperatures are in degrees C, fans in turns a minute.</summary>
public sealed record Reading(string Id, string Name, bool Fan, double Value);

/// <summary>Asks the sensor helper for readings once a second, but only while someone is looking at them.</summary>
public sealed class SensorFeed : IDisposable
{
    CancellationTokenSource? _on;

    public static bool Enabled => File.Exists(RamLink.Exe) && File.Exists(RamLink.SensorTask);

    /// <summary>Fresh readings, or null when the helper can't be reached. Raised on a background thread.</summary>
    public event Action<IReadOnlyList<RawSensor>?>? Arrived;

    public void Start()
    {
        if (_on != null) return;
        var on = _on = new();
        new Thread(() => Run(on.Token)) { IsBackground = true, Name = "Sensors" }.Start();
    }

    /// <summary>Lets the helper go; it closes by itself.</summary>
    public void Stop() { _on?.Cancel(); _on = null; }

    void Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = Helper.Connect(SensorLink.Pipe, SensorLink.TaskName);
                while (!stop.IsCancellationRequested)
                {
                    pipe.WriteByte(1);
                    pipe.Flush();
                    var all = SensorLink.Read(pipe);
                    if (!stop.IsCancellationRequested) Arrived?.Invoke(all);
                    stop.WaitHandle.WaitOne(1000);
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                if (!stop.IsCancellationRequested) Arrived?.Invoke(null);
                stop.WaitHandle.WaitOne(2000);
            }
        }
    }

    public void Dispose() => Stop();

    // What ASUS wires to each fan input of this chip on its B760 boards.
    static readonly string[] AsusFans = ["Chassis fan 1", "CPU fan", "CPU optional fan", "Chassis fan 2", "Chassis fan 3", "AIO pump"];

    /// <summary>
    /// The readings worth showing, in plain words. Chips also report inputs that aren't wired to anything, which give
    /// nonsense like -11 degrees, so only sensors with a known meaning are used.
    /// </summary>
    /// <param name="board">The motherboard's maker and model.</param>
    public static List<Reading> Pick(IReadOnlyList<RawSensor> all, string board)
    {
        List<Reading> temps = [], fans = [];
        void Temp(RawSensor? s, string name) { if (s?.Value is { } v and > 0 and < 130) temps.Add(new(s.Id, name, false, v)); }
        var hot = all.Where(s => s.Kind == "Temperature").ToList();
        var spin = all.Where(s => s is { Kind: "Fan", Value: >= 0 and < 20000 }).ToList();

        string[] cpu = ["CPU Package", "Core (Tctl/Tdie)", "Core (Tctl)", "Core (Tdie)", "Core Max"];
        Temp(cpu.Select(n => hot.FirstOrDefault(s => s.DeviceKind == "Cpu" && s.Name == n && s.Value > 0)).FirstOrDefault(s => s != null), "CPU");

        var cards = hot.Where(s => s.DeviceKind.StartsWith("Gpu") && s.Name == "GPU Core").ToList();
        foreach (var c in cards) Temp(c, cards.Count == 1 ? "Graphics card" : c.Device);

        bool nuvoton = all.Any(s => s.Device.Contains("NCT679"));
        Temp(hot.FirstOrDefault(s => s.DeviceKind == "SuperIO" && (s.Name is "Motherboard" or "System" || nuvoton && s.Name == "Temperature #2")), "Motherboard");

        bool known = board.Contains("ASUS", StringComparison.OrdinalIgnoreCase) && board.Contains("B760") && all.Any(s => s.Device.Contains("NCT6798D"));
        foreach (var f in spin.Where(s => s.DeviceKind == "SuperIO"))
        {
            int at = int.TryParse(f.Id[(f.Id.LastIndexOf('/') + 1)..], out int n) ? n : -1;
            string name = !f.Name.StartsWith("Fan #") ? f.Name : known && at >= 0 && at < AsusFans.Length ? AsusFans[at] : $"Board fan {at + 1}";
            fans.Add(new(f.Id, name, true, f.Value!.Value));
        }
        var cooling = spin.Where(s => s.DeviceKind.StartsWith("Gpu")).ToList();
        // A card's fans turn together, so they share a line.
        foreach (var card in cooling.GroupBy(s => s.Device))
            fans.Add(new(card.First().Id, cards.Count > 1 ? card.Key + " fans" : card.Count() == 1 ? "Graphics card fan" : "Graphics card fans", true, card.Max(s => s.Value!.Value)));
        return [.. temps, .. fans.OrderBy(f => f.Name == "CPU fan" ? 0 : 1)];
    }

    /// <summary>A board input that reads 0 has nothing plugged in. A graphics card really does stop its fans when cool.</summary>
    public static bool MayBeEmpty(Reading r) => r.Fan && r.Value == 0 && !r.Id.StartsWith("/gpu");
}
