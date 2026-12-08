using System.Windows;

namespace DeskFences.Services;

/// <summary>
/// Moves a fence in grid steps, letting it stick to the screen edges and to other fences when close to them.
/// </summary>
public static class SnapHelper
{
    private const int Threshold = 14;
    private const int Gap = 8;

    public static Int32Rect Snap(Int32Rect moving, Int32Rect screen, IReadOnlyCollection<Int32Rect> others,
        int step)
    {
        var xs = new List<int> { screen.X + Gap, screen.X + screen.Width - moving.Width - Gap };
        var ys = new List<int> { screen.Y + Gap, screen.Y + screen.Height - moving.Height - Gap };

        foreach (var other in others)
        {
            // Same edge aligned, or side by side.
            xs.AddRange(new[]
            {
                other.X, other.X + other.Width - moving.Width,
                other.X + other.Width + Gap, other.X - moving.Width - Gap
            });
            ys.AddRange(new[]
            {
                other.Y, other.Y + other.Height - moving.Height,
                other.Y + other.Height + Gap, other.Y - moving.Height - Gap
            });
        }

        return new Int32Rect(
            Nearest(moving.X, xs, screen.X + Gap, screen.X + screen.Width - moving.Width - Gap, step),
            Nearest(moving.Y, ys, screen.Y + Gap, screen.Y + screen.Height - moving.Height - Gap, step),
            moving.Width, moving.Height);
    }

    private static int Nearest(int value, List<int> candidates, int origin, int last, int step)
    {
        var best = candidates.MinBy(c => Math.Abs(c - value));
        if (Math.Abs(best - value) <= Threshold)
            return best;

        var grid = origin + (int)Math.Round((value - origin) / (double)step) * step;
        // Rounding must not push a fence past the far edge of the screen.
        return value <= last ? Math.Min(grid, last) : grid;
    }
}
