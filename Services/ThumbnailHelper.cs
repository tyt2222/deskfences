using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskFences.Services;

public static class ThumbnailHelper
{
    private const int ResizeToFit = 0x0;
    private const int ThumbnailOnly = 0x8;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic",
        ".mp4", ".mkv", ".avi", ".mov", ".wmv"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int Width;
        public int Height;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr context, in Guid iid,
        out IShellItemImageFactory item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    public static bool Supports(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <returns>Null when Windows has no thumbnail for the file.</returns>
    public static ImageSource? GetThumbnail(string path, int pixels) => GetImage(path, pixels, ThumbnailOnly);

    /// <summary>The folder picture Explorer shows, with a peek at what is inside.</summary>
    public static ImageSource? GetFolderPreview(string path, int pixels) => GetImage(path, pixels, ResizeToFit);

    private static ImageSource? GetImage(string path, int pixels, int flags)
    {
        IShellItemImageFactory? factory = null;
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out factory);
            if (factory.GetImage(new SIZE { Width = pixels, Height = pixels }, flags, out var bitmap) != 0)
                return null;

            try
            {
                var image = Imaging.CreateBitmapSourceFromHBitmap(
                    bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (factory != null)
                Marshal.ReleaseComObject(factory);
        }
    }
}
