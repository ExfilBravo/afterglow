using System.Diagnostics;
using System.IO.Pipes;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using Afterglow.Core;

// Runs as administrator, because the memory bus needs it. All it accepts is colours for the memory sticks' LEDs.
return args switch
{
    ["--install"] => Setup.Install(),
    ["--uninstall"] => Setup.Uninstall(),
    [] => Server.Run(),
    _ => 2,
};

static class Server
{
    public static int Run()
    {
        using var one = new Mutex(true, @"Global\Afterglow.RamHelper", out bool first);
        if (!first) return 0;
        using var identity = WindowsIdentity.GetCurrent();
        var access = new PipeSecurity();
        access.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        access.AddAccessRule(new(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        using var pipe = NamedPipeServerStreamAcl.Create(RamLink.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, access);
        using (var wait = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            try { pipe.WaitForConnectionAsync(wait.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { return 0; }

        try
        {
            SmBus? bus = null;
            List<EneRam.Stick> sticks = [];
            try { bus = new SmBus(); sticks = EneRam.Find(bus); }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or DllNotFoundException) { }
            using (bus)
            {
                pipe.Write([(byte)sticks.Count, .. sticks.Select(s => (byte)s.Leds)]);
                while (bus != null && sticks.Count > 0)
                {
                    int n = pipe.ReadByte();
                    if (n < 0 || n >= sticks.Count) break;
                    var colours = new byte[sticks[n].Leds * 3];
                    pipe.ReadExactly(colours);
                    bool ok;
                    try { ok = EneRam.Show(bus, sticks[n], colours); } catch (TimeoutException) { ok = false; }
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
    public static int Install()
    {
        try
        {
            Tasks("/end", "/tn", RamLink.TaskName);
            foreach (var p in Process.GetProcessesByName("Afterglow.RamHelper"))
                using (p) if (p.Id != Environment.ProcessId) { p.Kill(); p.WaitForExit(3000); }

            // Program Files, so that only an administrator can change what runs as administrator.
            string from = AppContext.BaseDirectory;
            Directory.CreateDirectory(Path.Combine(RamLink.Folder, "PawnIO"));
            foreach (var f in Directory.GetFiles(from, "Afterglow.RamHelper.*").Concat(Directory.GetFiles(from, "System.*.dll"))) File.Copy(f, Path.Combine(RamLink.Folder, Path.GetFileName(f)), true);
            foreach (var f in Directory.GetFiles(Path.Combine(from, "PawnIO"))) File.Copy(f, Path.Combine(RamLink.Folder, "PawnIO", Path.GetFileName(f)), true);

            using var me = WindowsIdentity.GetCurrent();
            string xml = Path.Combine(RamLink.Folder, "task.xml");
            File.WriteAllText(xml, $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <RegistrationInfo><Description>Lets Afterglow set the colours of the memory sticks. Runs only while Afterglow is open.</Description></RegistrationInfo>
                  <Principals><Principal id="Author"><UserId>{me.User!.Value}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <AllowStartOnDemand>true</AllowStartOnDemand>
                  </Settings>
                  <Actions Context="Author"><Exec><Command>"{SecurityElement.Escape(RamLink.Exe)}"</Command></Exec></Actions>
                </Task>
                """, System.Text.Encoding.Unicode);
            return Tasks("/create", "/tn", RamLink.TaskName, "/xml", xml, "/f");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 1; }
    }

    public static int Uninstall()
    {
        Tasks("/end", "/tn", RamLink.TaskName);
        Tasks("/delete", "/tn", RamLink.TaskName, "/f");
        foreach (var p in Process.GetProcessesByName("Afterglow.RamHelper"))
            using (p) if (p.Id != Environment.ProcessId) { p.Kill(); p.WaitForExit(3000); }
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
