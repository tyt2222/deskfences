using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskFences.Services;

namespace DeskFences.Views;

// Optional cursor and animation when the mouse is over a folder.
public partial class FenceWindow
{
    private const double HoverScale = 1.15;
    private static readonly Duration HoverDuration = TimeSpan.FromMilliseconds(90);

    private void Item_MouseEnter(object sender, MouseEventArgs e)
    {
        var container = (ListBoxItem)sender;
        if (container.DataContext is not FenceItem { IsFolder: true })
        {
            container.ClearValue(CursorProperty);
            return;
        }

        if (Settings.Current.FolderCursor)
            container.Cursor = Cursors.Hand;
        else
            container.ClearValue(CursorProperty);

        if (Settings.Current.FolderAnimation)
            ScaleIcon(container, HoverScale);
    }

    private void Item_MouseLeave(object sender, MouseEventArgs e) => ScaleIcon((ListBoxItem)sender, 1);

    private static void ScaleIcon(ListBoxItem container, double target)
    {
        if (FindChild(container, "IconHost") is not { } icon)
            return;

        if (icon.RenderTransform is not ScaleTransform { IsFrozen: false } scale)
        {
            if (target == 1)
                return;

            icon.RenderTransform = scale = new ScaleTransform();
        }

        var animation = new DoubleAnimation(target, HoverDuration) { EasingFunction = new QuadraticEase() };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private static FrameworkElement? FindChild(DependencyObject parent, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.Name == name)
                return element;

            if (FindChild(child, name) is { } found)
                return found;
        }

        return null;
    }
}
