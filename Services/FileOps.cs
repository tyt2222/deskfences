using Microsoft.VisualBasic.FileIO;

namespace DeskFences.Services;

public static class FileOps
{
    public static readonly string Desktop =
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public static readonly string PublicDesktop =
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

    public static readonly string FencesRoot = Path.Combine(Desktop, ".fences");

    public static string FenceFolder(string id)
    {
        var root = Directory.CreateDirectory(FencesRoot);
        root.Attributes |= FileAttributes.Hidden;
        return Directory.CreateDirectory(Path.Combine(FencesRoot, id)).FullName;
    }

    /// <summary>
    /// Moves a file or folder into the target folder without overwriting anything.
    /// Files coming from another drive are copied, as Explorer does.
    /// </summary>
    public static void MoveInto(string source, string targetFolder)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var parent = Path.GetDirectoryName(source);
        if (parent == null || SamePath(parent, targetFolder))
            return;

        var sameDrive = SamePath(Path.GetPathRoot(source)!, Path.GetPathRoot(targetFolder)!);

        if (Directory.Exists(source))
        {
            if (IsInside(FencesRoot, source))
                throw new IOException("Essa pasta contém as próprias fences e não pode ser movida.");

            var target = UniquePath(targetFolder, Path.GetFileName(source), true);
            if (sameDrive)
                Directory.Move(source, target);
            else
                FileSystem.CopyDirectory(source, target);
        }
        else
        {
            var target = UniquePath(targetFolder, Path.GetFileName(source), false);
            if (sameDrive)
                File.Move(source, target);
            else
                File.Copy(source, target);
        }
    }

    public static string UniquePath(string folder, string name, bool isDirectory)
    {
        var candidate = Path.Combine(folder, name);
        var stem = isDirectory ? name : Path.GetFileNameWithoutExtension(name);
        var extension = isDirectory ? "" : Path.GetExtension(name);

        for (var i = 2; Path.Exists(candidate); i++)
            candidate = Path.Combine(folder, $"{stem} ({i}){extension}");

        return candidate;
    }

    public static bool ContainsFences(string path) => IsInside(FencesRoot, Path.GetFullPath(path));

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string path, string folder) =>
        SamePath(path, folder) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}
