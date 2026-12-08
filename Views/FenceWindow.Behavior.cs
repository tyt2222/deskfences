using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DeskFences.Services;
using Forms = System.Windows.Forms;

namespace DeskFences.Views;

// Snapping while moving, and opening a collapsed fence on hover.
public partial class FenceWindow
{
    private readonly DispatcherTimer _closeTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool _peeking;
    private int _outsideTicks;
    private int _grabX;
    private int _grabY;
    private bool _moving;

    private bool IsShut => _config.Collapsed && !_peeking;

    private void SetUpPeek()
    {
        MouseEnter += (_, _) => StartPeek();
        // Mouse events do not fire while files are being dragged over the window.
        DragEnter += (_, _) => StartPeek();

        _closeTimer.Tick += (_, _) =>
        {
            var busy = _menuOpen || TitleBox.IsVisible || Forms.Control.MouseButtons != Forms.MouseButtons.None;
            _outsideTicks = busy || IsCursorInside() ? 0 : _outsideTicks + 1;
            if (_outsideTicks >= 2)
                EndPeek();
        };
    }

    private void StartPeek()
    {
        if (!_config.Collapsed || _peeking)
            return;

        _peeking = true;
        _outsideTicks = 0;
        _manager.BringAboveOtherFences(this);
        ApplyState();
        _closeTimer.Start();
    }

    private void EndPeek()
    {
        _closeTimer.Stop();
        if (!_peeking)
            return;

        _peeking = false;
        ApplyState();
    }

    private bool IsCursorInside()
    {
        var handle = new WindowInteropHelper(this).Handle;
        return NativeMethods.GetWindowRect(handle, out var rect) &&
               NativeMethods.GetCursorPos(out var point) &&
               point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom;
    }

    private static void SetDepth(IntPtr hwnd, IntPtr depth) =>
        NativeMethods.SetWindowPos(hwnd, depth, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);

    private void StartMove(IntPtr hwnd)
    {
        NativeMethods.GetWindowRect(hwnd, out var rect);
        NativeMethods.GetCursorPos(out var cursor);
        _grabX = cursor.X - rect.Left;
        _grabY = cursor.Y - rect.Top;
    }

    // The position is taken from the cursor each time, so a snapped fence can be pulled away again.
    private void SnapMoving(IntPtr lParam)
    {
        var rect = Marshal.PtrToStructure<NativeMethods.RECT>(lParam);
        NativeMethods.GetCursorPos(out var cursor);

        var moving = new Int32Rect(cursor.X - _grabX, cursor.Y - _grabY,
            rect.Right - rect.Left, rect.Bottom - rect.Top);
        var area = Forms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y)).WorkingArea;
        var snapped = SnapHelper.Snap(moving, new Int32Rect(area.X, area.Y, area.Width, area.Height),
            _manager.OtherFenceBounds(this),
            (int)Math.Round(CellSize * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX));

        rect.Left = snapped.X;
        rect.Top = snapped.Y;
        rect.Right = snapped.X + snapped.Width;
        rect.Bottom = snapped.Y + snapped.Height;
        Marshal.StructureToPtr(rect, lParam, false);
    }
}
