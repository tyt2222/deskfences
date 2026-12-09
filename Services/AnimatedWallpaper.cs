using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskFences.Services;

/// <summary>
/// Draws the wallpaper moving like a liquid, behind the desktop icons. The wallpaper set in Windows is
/// not changed: it shows again as soon as the animation stops.
/// </summary>
public static class AnimatedWallpaper
{
    private const int WS_CHILD = 0x40000000;
    private const int WS_VISIBLE = 0x10000000;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_LAYERED = 0x80000;
    private const long WS_EX_NOREDIRECTIONBITMAP = 0x200000;
    private const int DWMWA_CLOAKED = 14;
    private const uint LWA_ALPHA = 0x2;

    // The movement repeats exactly after this many seconds, so the clock can start over.
    private const double Loop = 20 * Math.PI;

    private static readonly DispatcherTimer Timer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(30)
    };

    private static readonly List<Surface> Surfaces = new();

    // A picture placed here replaces the one that comes with the app.
    private static readonly string OwnDefault = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFences", "wallpaper.jpg");

    private static string _screens = "";
    private static double _time;
    private static long _lastTick;
    private static long _nextCheck;
    private static long _nextCoverCheck;

    private sealed class Surface(IntPtr frame, HwndSource window, System.Drawing.Rectangle screen,
        LiquidEffect effect)
    {
        public IntPtr Frame => frame;
        public HwndSource Window => window;
        public System.Drawing.Rectangle Screen => screen;
        public LiquidEffect Effect => effect;
        public bool Covered { get; set; }
    }

    static AnimatedWallpaper() => Timer.Tick += (_, _) => Tick();

    /// <summary>Applies the current settings; call it again after changing them.</summary>
    public static void Apply()
    {
        Stop();
        if (!Settings.Current.AnimatedWallpaper)
            return;

        try
        {
            Build();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Não foi possível animar o papel de parede", ex);
            Stop();
            return;
        }

        _lastTick = Environment.TickCount64;
        Timer.Start();
    }

    /// <summary>Changes strength and speed without building the windows again.</summary>
    public static void Update()
    {
        foreach (var surface in Surfaces)
            surface.Effect.Amount = Amount();
    }

    public static void Stop()
    {
        Timer.Stop();
        Close();
    }

    private static double Amount() => Math.Clamp(Settings.Current.WallpaperIntensity, 0, 100) / 100.0 * 0.012;

    private static void Close()
    {
        foreach (var surface in Surfaces)
        {
            if (!surface.Window.IsDisposed)
                surface.Window.Dispose();
            DestroyWindow(surface.Frame);
        }

        Surfaces.Clear();
    }

    private static void Build()
    {
        _screens = Screens();
        var image = LoadImage();

        var progman = NativeMethods.FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
            return; // Explorer is restarting; tried again on the next check.

        // Asks the desktop to create the layer that sits between the wallpaper and the icons.
        SendMessageTimeout(progman, 0x052C, 0xD, 1, 0, 1000, out _);

        // Recent versions of Windows 11 keep the icons and the wallpaper inside the same window.
        var raised = (NativeMethods.GetWindowLongPtr(progman, NativeMethods.GWL_EXSTYLE).ToInt64() &
                      WS_EX_NOREDIRECTIONBITMAP) != 0;
        var parent = raised ? progman : FindWorker(progman);
        var icons = raised ? FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
        if (parent == IntPtr.Zero || (raised && icons == IntPtr.Zero))
            return;

        NativeMethods.GetWindowRect(parent, out var origin);
        foreach (var screen in Forms.Screen.AllScreens)
        {
            var bounds = screen.Bounds;
            // WPF refuses to make its own window layered, which is needed to show up on the recent
            // desktop, so it is placed inside a plain window that is.
            var frame = CreateWindowEx(
                WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | (raised ? WS_EX_LAYERED : 0),
                "Static", "DeskFences.Wallpaper", WS_CHILD | WS_VISIBLE,
                bounds.Left - origin.Left, bounds.Top - origin.Top, bounds.Width, bounds.Height,
                parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (frame == IntPtr.Zero)
                throw new System.ComponentModel.Win32Exception();

            if (raised)
            {
                SetLayeredWindowAttributes(frame, 0, 255, LWA_ALPHA);
                NativeMethods.SetWindowPos(frame, icons, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }

            var window = new HwndSource(new HwndSourceParameters("DeskFences.Wallpaper")
            {
                ParentWindow = frame,
                WindowStyle = WS_CHILD | WS_VISIBLE,
                Width = bounds.Width,
                Height = bounds.Height
            });

            var effect = new LiquidEffect { Amount = Amount() };
            window.RootVisual = new Rectangle
            {
                Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill },
                Effect = effect
            };

            Surfaces.Add(new Surface(frame, window, bounds, effect));
        }
    }

    private static void Tick()
    {
        var now = Environment.TickCount64;
        var elapsed = (now - _lastTick) / 1000.0;
        _lastTick = now;

        if (now >= _nextCheck)
        {
            _nextCheck = now + 1000;
            Check();
        }

        // Often enough that the movement is back as soon as the desktop shows up.
        if (now >= _nextCoverCheck)
        {
            _nextCoverCheck = now + 150;
            CheckCovered();
        }

        // The clock stops with the picture, so it goes on from the same frame instead of jumping.
        if (Surfaces.All(s => s.Covered))
            return;

        _time = (_time + elapsed * Math.Clamp(Settings.Current.WallpaperSpeed, 0, 200) / 100.0) % Loop;
        foreach (var surface in Surfaces)
        {
            // Nothing to draw while a window hides the whole screen.
            if (!surface.Covered)
                surface.Effect.Time = _time;
        }
    }

    private static void Check()
    {
        // Built again when Explorer restarts or the monitors change.
        if (Surfaces.Count == 0 || _screens != Screens() ||
            Surfaces.Any(s => s.Window.IsDisposed || !NativeMethods.IsWindow(s.Window.Handle)))
        {
            Close();
            try
            {
                Build();
            }
            catch (Exception ex)
            {
                CrashLog.Write("Não foi possível animar o papel de parede", ex);
                Timer.Stop();
            }
        }
    }

    // A screen is hidden when any window on it is maximized or fills it, whether or not it has the focus.
    private static void CheckCovered()
    {
        var covered = new HashSet<Surface>();
        var name = new System.Text.StringBuilder(64);
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window))
                return true;

            // Overlays and panels such as the Alt+Tab list let the desktop be seen.
            var style = NativeMethods.GetWindowLongPtr(window, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((style & (WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) != 0)
                return true;

            // Windows keeps some windows "visible" without showing them, as on other virtual desktops.
            if (DwmGetWindowAttribute(window, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            GetClassName(window, name, name.Capacity);
            if (name.ToString() is "Progman" or "WorkerW" or "XamlExplorerHostIslandWindow" ||
                !NativeMethods.GetWindowRect(window, out var area))
                return true;

            var zoomed = IsZoomed(window);
            foreach (var surface in Surfaces)
            {
                var screen = surface.Screen;
                var fills = area.Left <= screen.Left && area.Top <= screen.Top &&
                            area.Right >= screen.Right && area.Bottom >= screen.Bottom;
                if (fills || (zoomed && Forms.Screen.FromHandle(window).Bounds == screen))
                    covered.Add(surface);
            }

            return covered.Count < Surfaces.Count;
        }, IntPtr.Zero);

        foreach (var surface in Surfaces)
            surface.Covered = covered.Contains(surface);
    }

    private static string Screens() =>
        string.Join(";", Forms.Screen.AllScreens.Select(s => s.Bounds.ToString()));

    private static BitmapSource LoadImage()
    {
        var path = Settings.Current.WallpaperImage ?? OwnDefault;
        if (File.Exists(path))
        {
            try
            {
                using var file = File.OpenRead(path);
                return Decode(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                           or FileFormatException)
            {
                CrashLog.Write("A imagem do papel de parede não pôde ser lida", ex);
            }
        }

        using var resource = typeof(AnimatedWallpaper).Assembly.GetManifestResourceStream("wallpaper.jpg")!;
        return Decode(resource);
    }

    private static BitmapSource Decode(Stream stream)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    // Older versions of Windows: the layer is the window right after the one holding the icons.
    private static IntPtr FindWorker(IntPtr progman)
    {
        var worker = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            if (FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                worker = FindWindowEx(IntPtr.Zero, window, "WorkerW", null);
            return worker == IntPtr.Zero;
        }, IntPtr.Zero);

        return worker != IntPtr.Zero ? worker : FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
    }

    private delegate bool EnumProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, nint wParam, nint lParam,
        uint flags, uint timeout, out nint result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string title, int style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int size);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);
}
