using System.Windows;

namespace DeskFences.Services;

/// <summary>Finds new places for desktop icons that ended up under a fence.</summary>
public static class IconLayout
{
    /// <summary>All values are in the coordinates of the desktop view.</summary>
    /// <returns>New position for each icon that has to move, by index.</returns>
    public static Dictionary<int, Point> Resolve(IReadOnlyList<Point> icons, Size spacing,
        IReadOnlyList<Rect> fences, IReadOnlyList<Rect> screens)
    {
        var moves = new Dictionary<int, Point>();
        if (spacing.Width <= 0 || spacing.Height <= 0)
            return moves;

        var covered = Enumerable.Range(0, icons.Count)
            .Where(i => fences.Any(f => Overlaps(Footprint(icons[i], spacing), f)))
            .ToList();
        if (covered.Count == 0)
            return moves;

        var taken = Enumerable.Range(0, icons.Count).Except(covered).Select(i => icons[i]).ToList();
        // Follows the grid of an icon that is staying where it is.
        var anchor = taken.Count > 0 ? taken[0] : new Point(spacing.Width / 4, 2);

        var slots = new List<Point>();
        foreach (var screen in screens)
        {
            for (var x = First(screen.X, anchor.X, spacing.Width); x < screen.Right; x += spacing.Width)
            for (var y = First(screen.Y, anchor.Y, spacing.Height); y < screen.Bottom; y += spacing.Height)
            {
                var slot = new Point(x, y);
                var area = Footprint(slot, spacing);
                if (screen.Contains(area) && !fences.Any(f => Overlaps(area, f)))
                    slots.Add(slot);
            }
        }

        foreach (var index in covered)
        {
            var free = slots
                .Where(s => taken.All(t => Math.Abs(t.X - s.X) >= spacing.Width * 0.7 ||
                                           Math.Abs(t.Y - s.Y) >= spacing.Height * 0.7))
                .OrderBy(s => (s - icons[index]).LengthSquared)
                .Cast<Point?>()
                .FirstOrDefault();
            if (free is not { } position)
                continue;

            moves[index] = position;
            taken.Add(position);
        }

        return moves;
    }

    // An icon position is the left of the picture, a little inside its cell.
    private static Rect Footprint(Point icon, Size spacing) =>
        new(icon.X - spacing.Width / 6, icon.Y, spacing.Width * 0.9, spacing.Height * 0.9);

    private static bool Overlaps(Rect a, Rect b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    private static double First(double start, double anchor, double step)
    {
        var offset = (anchor - start) % step;
        return start + (offset < 0 ? offset + step : offset);
    }
}
