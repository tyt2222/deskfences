using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using DeskFences.Models;
using DeskFences.Services;

namespace DeskFences.Views;

public partial class FenceWindow : Window
{
    private const double CollapsedHeight = 30;

    // One icon cell, plus the space taken by borders, margins and the title bar.
    private const double CellSize = 80;
    private const double ChromeWidth = 14;
    private const double ChromeHeight = 42;
    private const int MinColumns = 2;
    private const int MinRows = 1;

    private readonly FenceConfig _config;
    private readonly FenceManager _manager;
    private readonly string _folder;
    private readonly FileSystemWatcher? _watcher;
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private Point? _dragStart;
    private bool _closing;

    public FenceWindow(FenceConfig config, FenceManager manager)
    {
        InitializeComponent();
        _config = config;
        _manager = manager;
        // The Recycle Bin fence has no folder of its own.
        _folder = config.IsRecycleBin ? "" : config.PortalPath ?? FileOps.FenceFolder(config.Id);
        TitleText.ToolTip = config.PortalPath == null ? null
            : Directory.Exists(_folder) ? _folder
            : $"Pasta não encontrada: {_folder}";

        Title = TitleText.Text = config.Title;
        config.Width = Width = Snap(config.Width, ChromeWidth, MinColumns);
        config.Height = Height = Snap(config.Height, ChromeHeight, MinRows);
        MinWidth = Snap(0, ChromeWidth, MinColumns);
        // Pulls fences back on screen if a monitor was removed.
        Left = Math.Clamp(config.X, SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenLeft + Math.Max(0, SystemParameters.VirtualScreenWidth - config.Width));
        Top = Math.Clamp(config.Y, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenTop + Math.Max(0, SystemParameters.VirtualScreenHeight - config.Height));

        LocationChanged += (_, _) => StoreBounds();
        SizeChanged += (_, e) =>
        {
            StoreBounds();
            if (e.WidthChanged)
                FitHeight();
        };

        AllowDrop = true;
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        Drop += OnDrop;

        _refreshTimer.Tick += (_, _) =>
        {
            _refreshTimer.Stop();
            Refresh();
        };

        if (Directory.Exists(_folder))
        {
            _watcher = new FileSystemWatcher(_folder);
            _watcher.Created += OnFolderChanged;
            _watcher.Changed += OnFolderChanged;
            _watcher.Deleted += OnFolderChanged;
            _watcher.Renamed += OnFolderChanged;
            _watcher.Renamed += (_, e) => Dispatcher.BeginInvoke(() => FollowRename(e.OldFullPath, e.FullPath));
            _watcher.Error += (_, _) => OnFolderChanged(this, null!);
            _watcher.EnableRaisingEvents = true;
        }

        if (config.IsRecycleBin)
            SetUpRecycleBin();
        SetUpPeek();
        ApplyAppearance();

        Refresh();
        ApplyState();
    }

    public void CloseForReal()
    {
        _closing = true;
        _watcher?.Dispose();
        _closeTimer.Stop();
        _binTimer?.Stop();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 must not make a fence disappear; app shutdown ignores this.
        e.Cancel = !_closing;
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var helper = new WindowInteropHelper(this);
        var style = NativeMethods.GetWindowLongPtr(helper.Handle, NativeMethods.GWL_EXSTYLE).ToInt64();
        NativeMethods.SetWindowLongPtr(helper.Handle, NativeMethods.GWL_EXSTYLE,
            new IntPtr(style | NativeMethods.WS_EX_TOOLWINDOW));

        // Being owned by the desktop keeps the fence visible after Win+D.
        helper.Owner = NativeMethods.FindWindow("Progman", null);

        HwndSource.FromHwnd(helper.Handle).AddHook(KeepAtBottom);
        SetDepth(helper.Handle, NativeMethods.HWND_BOTTOM);
    }

    private IntPtr KeepAtBottom(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_WINDOWPOSCHANGING && !_moving)
        {
            // Only requests to restack are redirected: resizing must not sink a fence under another.
            var position = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
            if ((position.flags & NativeMethods.SWP_NOZORDER) == 0)
            {
                position.hwndInsertAfter = NativeMethods.HWND_BOTTOM;
                Marshal.StructureToPtr(position, lParam, false);
            }
        }

        else if (msg == NativeMethods.WM_ENTERSIZEMOVE)
        {
            StartMove(hwnd);
            // In front while being dragged, otherwise it passes behind windows and other fences.
            _moving = true;
            SetDepth(hwnd, NativeMethods.HWND_TOPMOST);
        }
        else if (msg == NativeMethods.WM_EXITSIZEMOVE)
        {
            SetDepth(hwnd, NativeMethods.HWND_NOTOPMOST);
            _moving = false;
            SetDepth(hwnd, NativeMethods.HWND_BOTTOM);
        }
        else if (msg == NativeMethods.WM_MOVING)
        {
            SnapMoving(lParam);
            handled = true;
            return new IntPtr(1);
        }
        else if (msg == NativeMethods.WM_SIZING)
        {
            SnapSizing(wParam.ToInt32(), lParam);
            handled = true;
            return new IntPtr(1);
        }

        return IntPtr.Zero;
    }

    private static double Snap(double length, double chrome, int minCells) =>
        chrome + Math.Max(minCells, Math.Round((length - chrome) / CellSize)) * CellSize;

    // Rounds the rectangle being dragged to whole cells, moving only the dragged edges.
    private void SnapSizing(int edge, IntPtr lParam)
    {
        var scale = VisualTreeHelper.GetDpi(this);
        var rect = Marshal.PtrToStructure<NativeMethods.RECT>(lParam);

        var width = (int)Math.Round(
            Snap((rect.Right - rect.Left) / scale.DpiScaleX, ChromeWidth, MinColumns) * scale.DpiScaleX);
        var height = (int)Math.Round(
            (_config.AutoHeight
                ? FittedHeight(width / scale.DpiScaleX)
                : Snap((rect.Bottom - rect.Top) / scale.DpiScaleY, ChromeHeight, MinRows)) * scale.DpiScaleY);

        // WMSZ_*: 1 left, 2 right, 3 top, 4 top-left, 5 top-right, 6 bottom, 7 bottom-left, 8 bottom-right.
        if (edge is 1 or 4 or 7)
            rect.Left = rect.Right - width;
        else
            rect.Right = rect.Left + width;

        if (edge is 3 or 4 or 5)
            rect.Top = rect.Bottom - height;
        else
            rect.Bottom = rect.Top + height;

        Marshal.StructureToPtr(rect, lParam, false);
    }

    private void StoreBounds()
    {
        if (!IsLoaded || WindowState != WindowState.Normal)
            return;

        _config.X = Left;
        _config.Y = Top;
        _config.Width = Snap(ActualWidth, ChromeWidth, MinColumns);
        // The expanded height is kept for when the fence opens again.
        if (!_config.Collapsed)
            _config.Height = Snap(ActualHeight, ChromeHeight, MinRows);
        _manager.ScheduleSave();
    }

    private void OnFolderChanged(object sender, FileSystemEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            _refreshTimer.Stop();
            _refreshTimer.Start();
        });

    // Title bar

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (TitleBox.IsVisible || _config.Pinned)
            return;

        if (e.ClickCount == 2)
            StartRename();
        else
            DragMove();
    }

    private void StartRename()
    {
        if (_config.Pinned)
            return;

        TitleBox.Text = _config.Title;
        TitleBox.Visibility = Visibility.Visible;
        TitleText.Visibility = Visibility.Collapsed;
        Activate();
        TitleBox.Focus();
        TitleBox.SelectAll();
    }

    private void EndRename(bool keep)
    {
        if (!TitleBox.IsVisible)
            return;

        var text = TitleBox.Text.Trim();
        TitleBox.Visibility = Visibility.Collapsed;
        TitleText.Visibility = Visibility.Visible;

        if (!keep || text.Length == 0)
            return;

        _config.Title = Title = TitleText.Text = text;
        _manager.Save();
    }

    private void TitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            EndRename(true);
        else if (e.Key == Key.Escape)
            EndRename(false);
    }

    private void TitleBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => EndRename(true);

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        // A fence opened by hovering becomes permanently open.
        _config.Collapsed = !_config.Collapsed;
        _peeking = false;
        _closeTimer.Stop();
        ApplyState();
        _manager.Save();
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        EndRename(true);
        _config.Pinned = !_config.Pinned;
        ApplyState();
        _manager.Save();
    }

    private void ApplyState()
    {
        var collapsed = IsShut;
        // A fence opens again with nothing selected.
        if (collapsed)
            Items.UnselectAll();
        // Read first: changing MinHeight resizes the window, which stores the new height.
        var expandedHeight = _config.Height;
        var locked = _config.Collapsed || _config.Pinned;
        ResizeMode = locked ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowChrome.GetWindowChrome(this).ResizeBorderThickness = new Thickness(locked ? 0 : 6);
        PinButton.Content = _config.Pinned ? "\uE840" : "\uE718";
        PinButton.ToolTip = _config.Pinned ? "Desafixar" : "Fixar (trava posição, tamanho e nome)";
        // Ordered so the window is resized only once.
        if (collapsed)
        {
            MinHeight = CollapsedHeight;
            Height = CollapsedHeight;
        }
        else
        {
            Height = expandedHeight;
            MinHeight = Snap(0, ChromeHeight, MinRows);
        }
        // Chevron down to expand, up to collapse.
        CollapseButton.Content = _config.Collapsed ? "" : "";
        CollapseButton.ToolTip = _config.Collapsed ? "Expandir" : "Recolher";
    }

    // Items

    private List<string> SelectedPaths() => Items.SelectedItems.Cast<FenceItem>().Select(i => i.Path).ToList();

    // The Recycle Bin keeps the double click, so that selecting does not ask to restore.
    private bool OpensOnSingleClick => Settings.Current.SingleClickOpen && !_config.IsRecycleBin;

    private void Item_Click(object sender, MouseButtonEventArgs e)
    {
        // _dragStart is only still set when the button went down on an item and no drag followed.
        if (!OpensOnSingleClick || _dragStart == null)
            return;

        _dragStart = null;
        // Ctrl and Shift are for selecting.
        if (Keyboard.Modifiers == ModifierKeys.None && ((ListBoxItem)sender).DataContext is FenceItem item)
            Start(item.Path);
    }

    private void Item_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (OpensOnSingleClick)
            return;

        if (e.ChangedButton != MouseButton.Left || ((ListBoxItem)sender).DataContext is not FenceItem item)
            return;

        if (_config.IsRecycleBin)
            AskRestore(item);
        else
            Start(item.Path);
    }

    private static void Start(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show(ex.Message, "DeskFences");
        }
    }

    // Drag and drop

    private void Items_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        // The second press of a double click is ignored so the item is not opened twice.
        _dragStart = ItemsControl.ContainerFromElement(Items, (DependencyObject)e.OriginalSource) is ListBoxItem &&
                     !(OpensOnSingleClick && e.ClickCount > 1)
            ? e.GetPosition(this)
            : null;

    private void Items_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        // Items in the bin only leave it by being restored.
        if (_config.IsRecycleBin || _dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed)
            return;

        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _dragStart = null;
        var paths = SelectedPaths();
        if (paths.Count == 0)
            return;

        DragDrop.DoDragDrop(Items, new DataObject(DataFormats.FileDrop, paths.ToArray()),
            DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        // Reporting "None" stops the drag source from deleting originals: the move is done here.
        e.Effects = DragDropEffects.None;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths)
            return;

        var errors = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (!_config.IsRecycleBin)
                    FileOps.MoveInto(path, _folder);
                else if (FileOps.ContainsFences(path))
                    errors.Add($"{Path.GetFileName(path)}: contém as próprias fences.");
                else
                    RecycleBin.Send(path);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        if (_config.IsRecycleBin)
            UpdateRecycleBin();

        if (errors.Count > 0)
            Dispatcher.BeginInvoke(() => MessageBox.Show(string.Join("\n", errors), "DeskFences"));
    }
}
