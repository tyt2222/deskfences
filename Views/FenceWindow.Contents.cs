using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Media;
using DeskFences.Models;
using DeskFences.Services;

namespace DeskFences.Views;

// Listing, sorting and icons of what is inside a fence.
public partial class FenceWindow
{
    // Keeps a very large portal folder from freezing the window.
    private const int MaxItems = 500;

    private class FenceItem : INotifyPropertyChanged
    {
        private ImageSource? _icon;
        private double _iconSize = 32;

        public FenceItem(string name, string path)
        {
            Name = name;
            Path = path;
        }

        public string Name { get; }
        public string Path { get; }
        public bool IsFavorite { get; init; }
        public ImageSource? Icon => _icon;
        public double IconSize => _iconSize;

        // Filled in together with the icon.
        public bool IsFolder { get; private set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetImage(ImageSource? image, double size, bool isFolder)
        {
            IsFolder = isFolder;
            _icon = image;
            _iconSize = size;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IconSize)));
        }
    }

    private readonly Dictionary<(string, DateTime), (ImageSource? Image, double Size, bool IsFolder)> _images = new();
    private int _refreshVersion;

    private void Refresh()
    {
        var version = ++_refreshVersion;
        var selected = SelectedPaths().ToHashSet();
        var listed = _config.IsRecycleBin ? ListRecycleBin() : ListFolder();
        var items = listed.Select(l => l.Item).ToList();

        // Pictures of what is no longer here are let go.
        var present = listed.Select(l => l.Key).ToHashSet();
        foreach (var stale in _images.Keys.Where(k => !present.Contains(k)).ToList())
            _images.Remove(stale);

        var pending = new List<(FenceItem Item, (string, DateTime) Key)>();
        foreach (var (item, key) in listed)
        {
            if (_images.TryGetValue(key, out var cached))
                item.SetImage(cached.Image, cached.Size, cached.IsFolder);
            else
                pending.Add((item, key));
        }

        Items.ItemsSource = items;
        foreach (var item in items.Where(i => selected.Contains(i.Path)))
            Items.SelectedItems.Add(item);

        FitHeight();
        LoadImages(pending, version);
    }

    private List<(FenceItem Item, (string, DateTime) Key)> ListFolder()
    {
        var entries = new List<FileSystemInfo>();

        try
        {
            if (Directory.Exists(_folder))
                entries = new DirectoryInfo(_folder)
                    .EnumerateFileSystemInfos()
                    .Where(i => !i.Attributes.HasFlag(FileAttributes.Hidden))
                    .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return Sort(entries)
            .Take(MaxItems)
            .Select(i => (new FenceItem(DisplayName(i), i.FullName) { IsFavorite = IsFavorite(i.FullName) },
                (i.FullName, SafeWriteTime(i))))
            .ToList();
    }

    // Produced off the UI thread, one at a time, and shown as each one is ready.
    private async void LoadImages(List<(FenceItem Item, (string, DateTime) Key)> pending, int version)
    {
        foreach (var (item, key) in pending)
        {
            var image = await ShellWorker.Run(() =>
            {
                var isDirectory = Directory.Exists(item.Path);
                var thumbnail = isDirectory ? ThumbnailHelper.GetFolderPreview(item.Path, 96)
                    : ThumbnailHelper.Supports(item.Path) ? ThumbnailHelper.GetThumbnail(item.Path, 96)
                    : null;
                return thumbnail != null
                    ? (thumbnail, 44d, isDirectory)
                    : (IconHelper.GetIcon(item.Path), 32d, ItemActions.IsFolder(item.Path));
            });
            if (version != _refreshVersion)
                return;

            _images[key] = image;
            item.SetImage(image.Item1, image.Item2, image.Item3);
        }
    }

    // Favourites come first, then folders as in Explorer.
    private IEnumerable<FileSystemInfo> Sort(IEnumerable<FileSystemInfo> entries)
    {
        var ordered = entries.OrderByDescending(i => IsFavorite(i.FullName)).ThenByDescending(i => i is DirectoryInfo);
        var byName = StringComparer.CurrentCultureIgnoreCase;

        return _config.SortBy switch
        {
            SortOrder.Date => ordered.ThenByDescending(SafeWriteTime),
            SortOrder.Type => ordered.ThenBy(i => i.Extension, byName).ThenBy(i => i.Name, byName),
            _ => ordered.ThenBy(i => i.Name, byName)
        };
    }

    private static DateTime SafeWriteTime(FileSystemInfo info)
    {
        try
        {
            return info.LastWriteTimeUtc;
        }
        catch (IOException)
        {
            return DateTime.MinValue;
        }
    }

    private static string DisplayName(FileSystemInfo info) =>
        info.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
        info.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(info.Name)
            : info.Name;
}
