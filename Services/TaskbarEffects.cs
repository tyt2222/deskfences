using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Threading;

namespace DeskFences.Services;

public enum TaskbarEffect
{
    None,
    /// <summary>No background at all.</summary>
    Clear,
    /// <summary>See-through colour.</summary>
    Tint,
    /// <summary>Blurred, with a touch of colour.</summary>
    Blur
}

/// <summary>
/// Repaints only the taskbar background, leaving the icons as they are. Windows 11 draws it inside
/// Explorer, so a small native component (native\TaskbarBackdrop.cpp) is loaded there to do it.
/// </summary>
public static class TaskbarEffects
{
    private static readonly Guid Component = new("7c0b3c7a-5b0e-4c3e-9c55-2e0d5b6a9f41");
    private const int ElementNotFound = unchecked((int)0x80070490);

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(2) };

    // The component reads what to paint from here, and undoes everything once it is gone.
    private static MemoryMappedFile? _request;

    private static uint _loadedInto;
    private static DateTime _loadedAt;
    private static int _quickRestarts;
    private static bool _loading;

    static TaskbarEffects() => Timer.Tick += (_, _) => Connect();

    public static bool Available => Assembly.GetExecutingAssembly().GetManifestResourceInfo("TaskbarBackdrop.dll") != null;

    /// <summary>Applies the current settings; call it again after changing them.</summary>
    public static void Apply()
    {
        var settings = Settings.Current;
        if (settings.TaskbarEffect == TaskbarEffect.None || !Available)
        {
            Restore();
            return;
        }

        _request ??= MemoryMappedFile.CreateOrOpen(@"Local\DeskFences.TaskbarRequest", 12);

        // A blurred background keeps only part of the chosen colour, so the blur stays visible.
        var strength = Math.Clamp(settings.TaskbarStrength, 0, 100) / 100.0;
        if (settings.TaskbarEffect == TaskbarEffect.Blur)
            strength *= 0.7;

        using (var view = _request.CreateViewAccessor())
        {
            view.Write(0, (uint)settings.TaskbarEffect);
            view.Write(4, (uint)Math.Round(strength * 255) << 24 | ParseColor(settings.TaskbarColor));
            view.Write(8, 18u);
        }

        Timer.Start();
        Connect();
    }

    public static void Restore()
    {
        Timer.Stop();
        _request?.Dispose();
        _request = null;
    }

    private static uint ParseColor(string color) =>
        uint.TryParse(color.TrimStart('#'), System.Globalization.NumberStyles.HexNumber, null, out var value)
            ? value & 0xFFFFFF
            : 0;

    // Loads the component into Explorer, again whenever Explorer restarts.
    private static void Connect()
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || _loading)
            return;

        GetWindowThreadProcessId(taskbar, out var explorer);
        if (Mutex.TryOpenExisting($@"Local\DeskFences.Taskbar.v1.{explorer}", out var loaded))
        {
            loaded.Dispose();
            return;
        }

        if (_loadedInto == explorer)
            return;

        // Explorer closing right after receiving the component, twice, means it is not safe here.
        if (_loadedInto != 0 && DateTime.Now - _loadedAt < TimeSpan.FromMinutes(1) && ++_quickRestarts >= 2)
        {
            CrashLog.Write("Efeito da barra de tarefas desligado: o Explorador reiniciou logo após aplicá-lo", null);
            Settings.Current.TaskbarEffect = TaskbarEffect.None;
            Settings.Current.Save();
            Restore();
            return;
        }

        _loadedInto = explorer;
        _loadedAt = DateTime.Now;
        _loading = true;
        Task.Run(() =>
        {
            try
            {
                Load(explorer);
            }
            catch (Exception ex)
            {
                CrashLog.Write("Falha ao aplicar o efeito da barra de tarefas", ex);
            }
            finally
            {
                _loading = false;
            }
        });
    }

    private static void Load(uint explorer)
    {
        var path = Extract();
        var result = ElementNotFound;

        // Each connection name serves a single client, so the first free one is used.
        for (var i = 1; i <= 100 && result == ElementNotFound; i++)
            result = InitializeXamlDiagnosticsEx($"VisualDiagConnection{i}", explorer, "", path, Component, null);

        if (result < 0)
            CrashLog.Write($"O efeito da barra de tarefas não pôde ser aplicado (0x{result:X8})", null);
    }

    // The file name carries its contents' hash: a copy still loaded in Explorer cannot be overwritten.
    private static string Extract()
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("TaskbarBackdrop.dll")!;
        using var bytes = new MemoryStream();
        resource.CopyTo(bytes);

        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskFences");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder,
            $"TaskbarBackdrop-{Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..8]}.dll");
        if (!File.Exists(path))
            File.WriteAllBytes(path, bytes.ToArray());
        return path;
    }

    [DllImport("Windows.UI.Xaml.dll", CharSet = CharSet.Unicode)]
    private static extern int InitializeXamlDiagnosticsEx(string endPointName, uint processId,
        string xamlDiagnosticsDll, string componentDll, Guid componentClass, string? initializationData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr window, out uint processId);
}
