using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Afterglow.Core;

namespace Afterglow;

public sealed record Preset(string Name, Scene Scene);

public sealed class Settings
{
    public Scene Scene { get; set; } = Scene.Default;
    public ConcurrentDictionary<string, ZoneSetting> Zones { get; set; } = new();
    /// <summary>Null until the user has accepted or declined.</summary>
    public bool? RamLights { get; set; }
    /// <summary>Whether to offer looks designed by the offline AI. Looks already saved work either way.</summary>
    public bool DescribeLooks { get; set; } = true;
    public bool Fahrenheit { get; set; }
    public ThemeChoice Theme { get; set; }
    /// <summary>The effect to go back to when the lights are switched on again.</summary>
    public Effect? Before { get; set; }
    public bool KeepRunning { get; set; } = true;
    public List<Preset> Presets { get; set; } =
    [
        new("Ember", new(Effect.Solid, new(255, 90, 20), 0.8, 0.4)),
        new("Deep blue", new(Effect.Breathing, new(20, 60, 255), 0.8, 0.3)),
        new("Rainbow", new(Effect.Rainbow, new(255, 255, 255), 0.7, 0.4)),
        new("Night", new(Effect.Solid, new(255, 60, 10), 0.12, 0.4)),
    ];

    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Afterglow");
    static readonly string File_ = Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public ZoneSetting For(Zone z) => Zones.GetOrAdd(z.Id, _ => new ZoneSetting { Leds = z.DefaultLeds });

    public static Settings Load()
    {
        try { if (File.Exists(File_)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_), Json) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            try { File.Copy(File_, File_ + ".unreadable", true); } catch (IOException) { } // keep it; start fresh
        }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(File_ + ".new", JsonSerializer.Serialize(this, Json));
            File.Move(File_ + ".new", File_, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
