using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskFences.Services;

/// <summary>Keeps desktop icons from staying under the fences.</summary>
public class IconGuard
{
    private readonly FenceManager _manager;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public IconGuard(FenceManager manager)
    {
        _manager = manager;
        _timer.Tick += (_, _) => Check();
    }

    public void Start() => _timer.Start();

    private void Check()
    {
        // Waits until a drag is over.
        if (Forms.Control.MouseButtons != Forms.MouseButtons.None)
            return;

        try
        {
            using var desktop = DesktopIcons.Open();
            // Windows does not accept positions while "auto arrange icons" is on.
            if (desktop == null || desktop.AutoArrange)
                return;

            var origin = (Vector)desktop.Origin;
            Rect ToView(Int32Rect r) => new(new Point(r.X, r.Y) - origin, new Size(r.Width, r.Height));

            var fences = _manager.FenceBounds().Select(ToView).ToList();
            var screens = Forms.Screen.AllScreens
                .Select(s => s.WorkingArea)
                .Select(a => ToView(new Int32Rect(a.X, a.Y, a.Width, a.Height)))
                .ToList();

            desktop.Move(IconLayout.Resolve(desktop.Positions, desktop.Spacing, fences, screens));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            // Explorer may be restarting; the next tick tries again.
        }
    }
}
