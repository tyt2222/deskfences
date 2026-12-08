using System.Windows;

namespace DeskFences.Views;

// What the settings window changes in an open fence.
public partial class FenceWindow
{
    internal void Rename(string title)
    {
        title = title.Trim();
        if (title.Length == 0 || title == _config.Title)
            return;

        _config.Title = Title = TitleText.Text = title;
        _manager.Save();
    }

    internal void SetCollapsed(bool collapsed)
    {
        if (_config.Collapsed != collapsed)
            Collapse_Click(this, new RoutedEventArgs());
    }

    internal void SetPinned(bool pinned)
    {
        if (_config.Pinned != pinned)
            Pin_Click(this, new RoutedEventArgs());
    }

    internal void SetAutoHeight(bool autoHeight)
    {
        if (_config.AutoHeight != autoHeight)
            ToggleAutoHeight();
    }
}
