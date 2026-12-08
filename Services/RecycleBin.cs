using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace DeskFences.Services;

public static class RecycleBin
{
    private const int FolderId = 10;

    /// <param name="Path">Where the item sits inside the bin.</param>
    public record Entry(string Name, string Path, DateTime Deleted);

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long Size;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr owner, string? root, int flags);

    /// <summary>Cheap value that changes whenever the contents change.</summary>
    public static (long Items, long Size) State()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.Items, info.Size) : (0, 0);
    }

    public static List<Entry> List()
    {
        var entries = new List<Entry>();
        foreach (var item in Items())
        {
            object? deleted = item.ExtendedProperty("System.Recycle.DateDeleted");
            entries.Add(new Entry((string)item.Name, (string)item.Path, deleted as DateTime? ?? DateTime.MinValue));
        }

        return entries;
    }

    public static void Restore(IReadOnlyCollection<string> paths) => Invoke(paths, "undelete");

    /// <summary>Windows asks for confirmation.</summary>
    public static void DeleteForever(IReadOnlyCollection<string> paths) => Invoke(paths, "delete");

    /// <summary>Windows asks for confirmation.</summary>
    public static void Empty(IntPtr owner) => SHEmptyRecycleBin(owner, null, 0);

    public static void Send(string path)
    {
        if (Directory.Exists(path))
            FileSystem.DeleteDirectory(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin);
        else
            FileSystem.DeleteFile(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin);
    }

    private static void Invoke(IReadOnlyCollection<string> paths, string verb)
    {
        foreach (var item in Items())
        {
            if (paths.Contains((string)item.Path, StringComparer.OrdinalIgnoreCase))
                item.InvokeVerb(verb);
        }
    }

    private static IEnumerable<dynamic> Items()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic items = shell.NameSpace(FolderId).Items();
        for (var i = 0; i < (int)items.Count; i++)
            yield return items.Item(i);
    }
}
