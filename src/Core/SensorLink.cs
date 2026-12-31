using System.Text.Json;

namespace Afterglow.Core;

/// <summary>One sensor as the hardware names it. Kind is Temperature (degrees C) or Fan (turns a minute).</summary>
public sealed record RawSensor(string Id, string Device, string DeviceKind, string Name, string Kind, float? Value);

/// <summary>
/// What the app and the sensor helper agree on: the app sends one byte, and the helper answers with a length (4 bytes)
/// and that much JSON. The helper only ever reads, so there is nothing else to ask for.
/// </summary>
public static class SensorLink
{
    public const string Pipe = "Afterglow.Sensors";
    public const string TaskName = "Afterglow sensors";
    public const string Argument = "--sensors";
    const int Most = 1 << 20;

    public static void Write(Stream s, IReadOnlyList<RawSensor> sensors)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(sensors);
        s.Write(BitConverter.GetBytes(body.Length));
        s.Write(body);
        s.Flush();
    }

    public static List<RawSensor> Read(Stream s)
    {
        var size = new byte[4];
        s.ReadExactly(size);
        int n = BitConverter.ToInt32(size);
        if (n is < 0 or > Most) throw new IOException("The sensor helper sent something odd.");
        var body = new byte[n];
        s.ReadExactly(body);
        try { return JsonSerializer.Deserialize<List<RawSensor>>(body) ?? []; }
        catch (JsonException e) { throw new IOException("The sensor helper sent something odd.", e); }
    }
}
