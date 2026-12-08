using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskFences.Views;

/// <summary>
/// A border with "continuous" corners, as used by Apple: the curve eases into the straight edges
/// instead of starting abruptly like a circular arc. CornerRadius.TopLeft sets the size of all corners.
/// </summary>
public class SquircleBorder : Border
{
    // How far along each edge a corner reaches, as a multiple of the radius.
    private const double Reach = 1.52866483;

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        // Keeps square children, such as the title bar, inside the rounded shape.
        Clip = Shape(new Rect(RenderSize), CornerRadius.TopLeft);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        var thickness = BorderThickness.Left;
        var area = new Rect(RenderSize);
        context.DrawGeometry(Background, null, Shape(area, CornerRadius.TopLeft));

        if (BorderBrush == null || thickness <= 0 || area.Width <= thickness || area.Height <= thickness)
            return;

        // The line is drawn just inside the shape so the clip does not cut it in half.
        area.Inflate(-thickness / 2, -thickness / 2);
        context.DrawGeometry(null, new Pen(BorderBrush, thickness), Shape(area, CornerRadius.TopLeft - thickness / 2));
    }

    private static Geometry Shape(Rect area, double radius)
    {
        // Small fences, such as a collapsed one, get a smaller radius so opposite corners do not cross.
        var r = Math.Max(0, Math.Min(radius, Math.Min(area.Width, area.Height) / (2 * Reach)));
        var geometry = new StreamGeometry();

        using (var path = geometry.Open())
        {
            // Offsets are measured from a corner: "a" along the incoming edge, "b" along the outgoing one.
            void Corner(Point corner, Vector incoming, Vector outgoing, bool first)
            {
                Point At(double a, double b) => corner - incoming * (a * r) + outgoing * (b * r);

                if (first)
                    path.BeginFigure(At(Reach, 0), true, true);
                else
                    path.LineTo(At(Reach, 0), true, true);

                path.BezierTo(At(1.08849296, 0), At(0.86840694, 0), At(0.63149379, 0.07491139), true, true);
                path.BezierTo(At(0.37282383, 0.16905956), At(0.16905956, 0.37282383), At(0.07491139, 0.63149379),
                    true, true);
                path.BezierTo(At(0, 0.86840694), At(0, 1.08849296), At(0, Reach), true, true);
            }

            var right = new Vector(1, 0);
            var down = new Vector(0, 1);
            Corner(area.TopRight, right, down, true);
            Corner(area.BottomRight, down, -right, false);
            Corner(area.BottomLeft, -right, -down, false);
            Corner(area.TopLeft, -down, right, false);
        }

        geometry.Freeze();
        return geometry;
    }
}
