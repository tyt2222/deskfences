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

    // Reading every icon goes through Explorer, so it is done only when something may have moved,
    // and now and then for icons that appear on their own.
    private const int IdleInterval = 3000;
    private bool _dragged;
    private long _next;
    private List<Int32Rect> _lastFences = new();

    public IconGuard(FenceManager manager)
    {
        _manager = manager;
        _timer.Tick += (_, _) => Check();
    }

    public void Start() => _timer.Start();

    private void Check()
    {
        // Waits until a drag is over. Read globally: the drag usually happens in another program.
        if (GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0)
        {
            _dragged = true;
            return;
        }

        var bounds = _manager.FenceBounds();
        if (!_dragged && Environment.TickCount64 < _next && bounds.SequenceEqual(_lastFences))
            return;

        _dragged = false;
        _lastFences = bounds;
        _next = Environment.TickCount64 + IdleInterval;

        try
        {
            using var desktop = DesktopIcons.Open();
            // Windows does not accept positions while "auto arrange icons" is on.
            if (desktop == null || desktop.AutoArrange)
                return;

            var origin = (Vector)desktop.Origin;
            Rect ToView(Int32Rect r) => new(new Point(r.X, r.Y) - origin, new Size(r.Width, r.Height));

            var fences = bounds.Select(ToView).ToList();
            var screens = Forms.Screen.AllScreens
                .Select(s => s.WorkingArea)
                .Select(a => ToView(new Int32Rect(a.X, a.Y, a.Width, a.Height)))
                .ToList();

            desktop.Move(IconLayout.Resolve(desktop.Positions, desktop.Spacing, fences, screens));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            // Explorer may be restarting; the next tick tries again.
            _next = 0;
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
