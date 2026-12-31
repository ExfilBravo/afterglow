using HidSharp;

namespace Afterglow.Core;

/// <summary>A HID interface used for request/reply exchanges with fixed-size reports.</summary>
public sealed class HidLink : IDisposable
{
    readonly HidStream _s;
    public int OutLength { get; }

    HidLink(HidDevice d, HidStream s) { _s = s; OutLength = d.GetMaxOutputReportLength(); }

    public static HidLink? Open(int vid, int pid, uint usage)
    {
        foreach (var d in DeviceList.Local.GetHidDevices(vid, pid))
        {
            try
            {
                bool match = d.GetReportDescriptor().DeviceItems.Any(i => i.Usages.GetAllValues().Contains(usage));
                if (match && d.TryOpen(out var s)) return new HidLink(d, s);
            }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>Writes a report, zero-padded to full length. The first byte is the report ID.</summary>
    public void Write(ReadOnlySpan<byte> data)
    {
        var buf = new byte[OutLength];
        data.CopyTo(buf);
        _s.Write(buf);
    }

    public byte[]? Read(int timeoutMs)
    {
        _s.ReadTimeout = Math.Max(1, timeoutMs);
        try { return _s.Read(); }
        catch (TimeoutException) { return null; }
    }

    /// <summary>Sends a request and returns the first reply that matches, ignoring unrelated traffic.</summary>
    public byte[]? Ask(ReadOnlySpan<byte> request, Func<byte[], bool> isReply, int timeoutMs = 400)
    {
        Write(request);
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            var r = Read((int)(end - Environment.TickCount64));
            if (r != null && isReply(r)) return r;
        }
        return null;
    }

    public void Dispose() => _s.Dispose();
}
