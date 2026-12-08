using System.Runtime.InteropServices;
using System.Windows;

namespace DeskFences.Services;

/// <summary>Reads and moves the icons of the Windows desktop through the shell.</summary>
public sealed class DesktopIcons : IDisposable
{
    private const int CSIDL_DESKTOP = 0;
    private const int SWC_DESKTOP = 8;
    private const int SWFO_NEEDDISPATCH = 1;
    private const uint SVGIO_ALLVIEW = 2;
    private const uint SVSI_POSITIONITEM = 0x80;

    private readonly IFolderView _view;
    private readonly List<IntPtr> _items = new();

    private DesktopIcons(IFolderView view, Point origin)
    {
        _view = view;
        Origin = origin;
    }

    /// <summary>Screen position of the point (0,0) of the desktop view.</summary>
    public Point Origin { get; }

    public List<Point> Positions { get; } = new();

    public Size Spacing { get; private set; }

    public bool AutoArrange => _view.GetAutoArrange() == 0;

    /// <returns>Null when the desktop is not available, for instance while Explorer restarts.</returns>
    public static DesktopIcons? Open()
    {
        var type = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!;
        var windows = (IShellWindows)Activator.CreateInstance(type)!;
        object location = CSIDL_DESKTOP;
        object root = new();
        var dispatch = windows.FindWindowSW(ref location, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);
        if (dispatch is not IServiceProvider provider)
            return null;

        var service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        var browserId = typeof(IShellBrowser).GUID;
        provider.QueryService(in service, in browserId, out var browserObject);
        var browser = (IShellBrowser)browserObject;
        browser.QueryActiveShellView(out var shellView);

        shellView.GetWindow(out var defView);
        var list = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        var origin = new NativeMethods.POINT();
        if (list == IntPtr.Zero || !ClientToScreen(list, ref origin))
            return null;

        var icons = new DesktopIcons((IFolderView)shellView, new Point(origin.X, origin.Y));
        icons.Read();
        return icons;
    }

    private void Read()
    {
        _view.GetSpacing(out var spacing);
        Spacing = new Size(spacing.X, spacing.Y);

        _view.ItemCount(SVGIO_ALLVIEW, out var count);
        for (var i = 0; i < count; i++)
        {
            _view.Item(i, out var item);
            _view.GetItemPosition(item, out var position);
            _items.Add(item);
            Positions.Add(new Point(position.X, position.Y));
        }
    }

    public void Move(IReadOnlyDictionary<int, Point> moves)
    {
        if (moves.Count == 0)
            return;

        var items = moves.Keys.Select(i => _items[i]).ToArray();
        var points = moves.Values
            .Select(p => new NativeMethods.POINT { X = (int)p.X, Y = (int)p.Y })
            .ToArray();
        _view.SelectAndPositionItems((uint)items.Length, items, points, SVSI_POSITIONITEM);
    }

    public void Dispose()
    {
        _items.ForEach(Marshal.FreeCoTaskMem);
        _items.Clear();
        Marshal.ReleaseComObject(_view);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? name);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref NativeMethods.POINT point);

    // Method order follows the COM vtables; unused slots are only there to keep it.
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        void Count();
        void Item();
        void NewEnum();
        void Register();
        void RegisterPending();
        void Revoke();
        void OnNavigate();
        void OnActivated();

        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object location,
            [MarshalAs(UnmanagedType.Struct)] ref object root, int windowClass, out int hwnd, int options);
    }

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        void QueryService(in Guid service, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow();
        void ContextSensitiveHelp();
        void InsertMenusSB();
        void SetMenuSB();
        void RemoveMenusSB();
        void SetStatusTextSB();
        void EnableModelessSB();
        void TranslateAcceleratorSB();
        void BrowseObject();
        void GetViewStateStream();
        void GetControlWindow();
        void SendControlMsg();
        void QueryActiveShellView(out IShellView view);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void GetWindow(out IntPtr window);
    }

    [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        void GetCurrentViewMode();
        void SetCurrentViewMode();
        void GetFolder();
        void Item(int index, out IntPtr item);
        void ItemCount(uint flags, out int count);
        void Items();
        void GetSelectionMarkedItem();
        void GetFocusedItem();
        void GetItemPosition(IntPtr item, out NativeMethods.POINT position);
        void GetSpacing(out NativeMethods.POINT spacing);
        void GetDefaultSpacing();

        [PreserveSig]
        int GetAutoArrange();

        void SelectItem();

        void SelectAndPositionItems(uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] items,
            [MarshalAs(UnmanagedType.LPArray)] NativeMethods.POINT[] positions, uint flags);
    }
}
