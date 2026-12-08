using System.Windows.Controls;
using DeskFences.Services;

namespace DeskFences.Views;

// Favourite folders: kept at the top of the fence and marked with a star.
public partial class FenceWindow
{
    private bool IsFavorite(string path) =>
        _config.Favorites.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

    private void AddFavoriteEntry(ContextMenu menu, FenceItem item)
    {
        if (!ItemActions.IsFolder(item.Path))
            return;

        var favorite = IsFavorite(item.Path);
        AddEntry(menu, favorite ? "Remover dos favoritos" : "Favoritar", true, () => SetFavorite(item.Path, !favorite));
        menu.Items.Add(new Separator());
    }

    private void SetFavorite(string path, bool favorite)
    {
        var name = Path.GetFileName(path);
        _config.Favorites.RemoveAll(f => f.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (favorite)
            _config.Favorites.Add(name);

        Refresh();
        _manager.Save();
    }

    // A renamed favourite stays a favourite.
    private void FollowRename(string oldPath, string newPath)
    {
        if (!IsFavorite(oldPath))
            return;

        _config.Favorites.RemoveAll(f => f.Equals(Path.GetFileName(oldPath), StringComparison.OrdinalIgnoreCase));
        _config.Favorites.Add(Path.GetFileName(newPath));
        _manager.Save();
    }
}
