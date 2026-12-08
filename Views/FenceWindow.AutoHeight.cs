using System.Windows;

namespace DeskFences.Views;

// Optional height that follows the number of items.
public partial class FenceWindow
{
    private double FittedHeight(double width)
    {
        var columns = Math.Max(MinColumns, (int)Math.Round((width - ChromeWidth) / CellSize));
        var rows = (int)Math.Ceiling(Items.Items.Count / (double)columns);

        // Never taller than the space left below the fence; the wheel scrolls the rest.
        var room = (int)((SystemParameters.WorkArea.Bottom - Top - ChromeHeight) / CellSize);
        rows = Math.Clamp(rows, MinRows, Math.Max(MinRows, room));

        return ChromeHeight + rows * CellSize;
    }

    private void FitHeight()
    {
        if (!_config.AutoHeight)
            return;

        var height = FittedHeight(_config.Width);
        if (height == _config.Height)
            return;

        _config.Height = height;
        if (!IsShut)
            Height = height;
        _manager.ScheduleSave();
    }

    private void ToggleAutoHeight()
    {
        _config.AutoHeight = !_config.AutoHeight;
        FitHeight();
        _manager.Save();
    }
}
