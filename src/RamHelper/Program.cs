using System.Diagnostics;
using System.IO.Pipes;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using Afterglow.Core;

// Runs as administrator, because the hardware needs it. With no arguments it takes colours for the memory sticks' LEDs
// and nothing else. With --sensors it hands out temperatures and fan speeds, and takes nothing.
return args switch
{
    ["--install", .. var parts] => Setup.Install(parts is [] ? ["ram"] : parts),
    [SensorLink.Argument] => SensorServer.Run(),
    ["--dump", var file] => SensorServer.Dump(file),
    ["--uninstall"] => Setup.Uninstall(),
    [] => Server.Run(),
    _ => 2,
};

static class Server
{
    /// <summary>A pipe that only this user's programs on this PC can open.</summary>
    public static NamedPipeServerStream Open(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var access = new PipeSecurity();
        access.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        access.AddAccessRule(new(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, access);
    }

    public static bool WaitForApp(NamedPipeServerStream pipe)
    {
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { pipe.WaitForConnectionAsync(wait.Token).GetAwaiter().GetResult(); return true; }
        catch (OperationCanceledException) { return false; }
    }

    public static int Run()
    {
        using var one = new Mutex(true, @"Global\Afterglow.RamHelper", out bool first);
        if (!first) return 0;
        using var pipe = Open(RamLink.Pipe);
        if (!WaitForApp(pipe)) return 0;

        try
        {
            SmBus? bus = null;
            List<EneRam.Stick> sticks = [];
            List<EneRam.Painter> painters = [];
            try
            {
                bus = new SmBus();
                sticks = EneRam.Find(bus);
                foreach (var s in sticks) { var p = new EneRam.Painter(bus, s); p.Learn(); painters.Add(p); }
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or DllNotFoundException) { sticks = []; }
            using (bus)
            {
                pipe.Write([(byte)sticks.Count, .. sticks.Select(s => (byte)s.Leds)]);
                while (sticks.Count > 0)
                {
                    int n = pipe.ReadByte();
                    if (n < 0 || n >= sticks.Count) break;
                    var colours = new byte[sticks[n].Leds * 3];
                    pipe.ReadExactly(colours);
                    bool ok;
                    try { ok = painters[n].Show(colours); } catch (TimeoutException) { ok = false; }
                    pipe.WriteByte(ok ? (byte)1 : (byte)0);
                }
            }
        }
        catch (IOException) { } // the app closed
        return 0;
    }
}

static class Setup
{
    /// <summary>Sets up the parts asked for ("ram", "sensors") and takes away the others.</summary>
    public static int Install(string[] parts)
    {
        try
        {
            StopAll();
            // Program Files, so that only an administrator can change what runs as administrator.
            string from = AppContext.BaseDirectory;
            if (Directory.Exists(RamLink.Folder)) Directory.Delete(RamLink.Folder, true);
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".pdb")))
            {
                string to = Path.Combine(RamLink.Folder, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to, true);
            }
            int bad = 0;
            bad += Task(parts.Contains("ram"), RamLink.TaskName, RamLink.RamTask, "", "Lets Afterglow set the colours of the memory sticks. Runs only while Afterglow is open.");
            bad += Task(parts.Contains("sensors"), SensorLink.TaskName, RamLink.SensorTask, SensorLink.Argument, "Lets Afterglow read temperatures and fan speeds. Runs only while Afterglow is open.");
            return bad;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 1; }
    }

    static int Task(bool wanted, string name, string xml, string argument, string about)
    {
        if (!wanted) { Tasks("/delete", "/tn", name, "/f"); return 0; }
        using var me = WindowsIdentity.GetCurrent();
        File.WriteAllText(xml, $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>{about}</Description></RegistrationInfo>
              <Principals><Principal id="Author"><UserId>{me.User!.Value}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <AllowStartOnDemand>true</AllowStartOnDemand>
              </Settings>
              <Actions Context="Author"><Exec><Command>"{SecurityElement.Escape(RamLink.Exe)}"</Command><Arguments>{argument}</Arguments></Exec></Actions>
            </Task>
            """, System.Text.Encoding.Unicode);
        return Tasks("/create", "/tn", name, "/xml", xml, "/f") == 0 ? 0 : 1;
    }

    static void StopAll()
    {
        Tasks("/end", "/tn", RamLink.TaskName);
        Tasks("/end", "/tn", SensorLink.TaskName);
        foreach (var p in Process.GetProcessesByName("Afterglow.RamHelper"))
            using (p) if (p.Id != Environment.ProcessId) { p.Kill(); p.WaitForExit(3000); }
    }

    public static int Uninstall()
    {
        StopAll();
        Tasks("/delete", "/tn", RamLink.TaskName, "/f");
        Tasks("/delete", "/tn", SensorLink.TaskName, "/f");
        try { if (Directory.Exists(RamLink.Folder)) Directory.Delete(RamLink.Folder, true); return 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 1; }
    }

    static int Tasks(params string[] a)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), a) { CreateNoWindow = true, UseShellExecute = false })!;
        p.WaitForExit();
        return p.ExitCode;
    }
}
