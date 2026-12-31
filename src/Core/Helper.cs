using System.Diagnostics;
using System.IO.Pipes;

namespace Afterglow.Core;

/// <summary>Reaches the administrator helper, starting the part that is needed.</summary>
static class Helper
{
    /// <param name="start">False to use only a helper that is already running.</param>
    public static NamedPipeClientStream Connect(string pipeName, string task, bool start = true)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
        try
        {
            try { pipe.Connect(200); }
            catch (TimeoutException) when (start)
            {
                using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), ["/run", "/tn", task]) { CreateNoWindow = true, UseShellExecute = false });
                p?.WaitForExit(3000);
                pipe.Connect(5000);
            }
            return pipe;
        }
        catch { pipe.Dispose(); throw; }
    }
}
