using System.Text.Json;
using DeskFences.Models;

namespace DeskFences.Services;

public static class ConfigStore
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFences");

    private static readonly string FilePath = Path.Combine(Folder, "config.json");
    private static readonly string BackupFolder = Path.Combine(Folder, "backups");

    private const int MaxBackups = 15;
    private static readonly TimeSpan BackupInterval = TimeSpan.FromHours(1);
    private static bool _backedUpThisSession;

    /// <summary>Returns null on first run or when the file cannot be read.</summary>
    public static List<FenceConfig>? Load()
    {
        if (!File.Exists(FilePath))
            return null;

        if (Read(FilePath) is { } fences)
            return fences;

        // Damaged: keep it aside and fall back to the newest backup that can be read.
        File.Copy(FilePath, FilePath + ".bak", true);
        return Backups().Select(f => Read(f.FullName)).FirstOrDefault(b => b != null);
    }

    public static List<FenceConfig>? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<List<FenceConfig>>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Newest first.</summary>
    public static List<FileInfo> Backups() =>
        Directory.Exists(BackupFolder)
            ? new DirectoryInfo(BackupFolder).GetFiles("config-*.json").OrderByDescending(f => f.Name).ToList()
            : new List<FileInfo>();

    /// <summary>
    /// Copies the saved layout: on the first change of a session and then at most once an hour,
    /// unless forced. Nothing is copied when it matches the newest backup.
    /// </summary>
    public static void Backup(bool force = false)
    {
        if (Read(FilePath) == null)
            return;

        var backups = Backups();
        var newest = backups.FirstOrDefault();
        if (!force && _backedUpThisSession && newest != null && DateTime.Now - newest.CreationTime < BackupInterval)
            return;

        _backedUpThisSession = true;
        if (newest != null && File.ReadAllText(newest.FullName) == File.ReadAllText(FilePath))
            return;

        Directory.CreateDirectory(BackupFolder);
        var target = Path.Combine(BackupFolder, $"config-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.Copy(FilePath, target, true);
        // A copy keeps the original times; the interval is counted from now.
        File.SetCreationTime(target, DateTime.Now);

        foreach (var old in Backups().Skip(MaxBackups))
            old.Delete();
    }

    public static void Save(IEnumerable<FenceConfig> fences)
    {
        Directory.CreateDirectory(Folder);
        try
        {
            Backup();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("Falha ao fazer backup do layout", ex);
        }

        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(fences, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, FilePath, true);
    }
}
