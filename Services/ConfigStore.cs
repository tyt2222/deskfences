using System.Text.Json;
using DeskFences.Models;

namespace DeskFences.Services;

public static class ConfigStore
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFences");

    private static readonly string FilePath = Path.Combine(Folder, "config.json");

    /// <summary>Returns null on first run or when the file cannot be read.</summary>
    public static List<FenceConfig>? Load()
    {
        if (!File.Exists(FilePath))
            return null;

        try
        {
            return JsonSerializer.Deserialize<List<FenceConfig>>(File.ReadAllText(FilePath));
        }
        catch (JsonException)
        {
            File.Copy(FilePath, FilePath + ".bak", true);
            return null;
        }
    }

    public static void Save(IEnumerable<FenceConfig> fences)
    {
        Directory.CreateDirectory(Folder);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(fences, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, FilePath, true);
    }
}
