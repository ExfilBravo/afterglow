namespace Afterglow.Core;

/// <summary>
/// What the app and the RAM helper agree on. On connecting, the helper sends the number of sticks and each
/// one's LED count. The app then sends a stick number and its colours (3 bytes per LED); the helper answers 1 or 0.
/// </summary>
public static class RamLink
{
    public const string Pipe = "Afterglow.Ram";
    public const string TaskName = "Afterglow RAM lights";
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Afterglow RAM helper");
    public static readonly string Exe = Path.Combine(Folder, "Afterglow.RamHelper.exe");
    /// <summary>Each part that is set up leaves its task here, so the app can tell without asking Windows.</summary>
    public static readonly string RamTask = Path.Combine(Folder, "task.xml"), SensorTask = Path.Combine(Folder, "sensors.xml");
}
