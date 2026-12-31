using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace Afterglow;

/// <summary>Turns ASUS's lighting service off and back on. Windows asks for permission each time.</summary>
static class AsusLighting
{
    const string Service = "LightingService";

    public static bool Installed => Start != null;
    public static bool Enabled => Start is not null and not 4;
    static int? Start => Registry.GetValue($@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\{Service}", "Start", null) as int?;
    public static bool Running
    {
        get { var p = Process.GetProcessesByName(Service); foreach (var x in p) x.Dispose(); return p.Length > 0; }
    }

    /// <returns>False if permission was declined or the change didn't take.</returns>
    public static async Task<bool> Set(bool on)
    {
        string cmd = on
            ? $"/c sc config {Service} start= auto && sc start {Service}"
            : $"/c sc config {Service} start= disabled & sc stop {Service}";
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\cmd.exe"), cmd)
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            await p!.WaitForExitAsync();
        }
        catch (Win32Exception) { return false; }
        for (int i = 0; i < 20 && Running != on; i++) await Task.Delay(500);
        return Running == on && Enabled == on;
    }
}
