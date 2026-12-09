using System.Text.Json;

namespace DeskFences.Services;

/// <summary>Options that apply to every fence.</summary>
public class Settings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFences", "settings.json");

    public static Settings Current { get; } = Load();

    public bool SingleClickOpen { get; set; } = true;
    public bool FolderCursor { get; set; } = true;
    public bool FolderAnimation { get; set; } = true;
    public bool HideTrayIcon { get; set; }
    public TaskbarEffect TaskbarEffect { get; set; }
    public string TaskbarColor { get; set; } = "#000000";
    /// <summary>How much of the colour covers the taskbar background, in percent.</summary>
    public int TaskbarStrength { get; set; } = 40;
    public bool EffectOnTaskbar { get; set; } = true;
    public bool EffectOnStart { get; set; } = true;
    public bool EffectOnTray { get; set; } = true;
    public bool EffectOnNotifications { get; set; } = true;
    public bool EffectOnSearch { get; set; } = true;
    public bool AnimatedWallpaper { get; set; }
    /// <summary>Picture being animated; null for the one that comes with the app.</summary>
    public string? WallpaperImage { get; set; }
    public int WallpaperIntensity { get; set; } = 50;
    /// <summary>Speed of the animation, in percent.</summary>
    public int WallpaperSpeed { get; set; } = 100;

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }

    private static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
        }

        return new Settings();
    }
}
