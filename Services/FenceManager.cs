using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using System.Windows.Threading;
using DeskFences.Models;
using DeskFences.Views;

namespace DeskFences.Services;

public class FenceManager
{
    private readonly List<FenceConfig> _fences = new();
    private readonly Dictionary<string, FenceWindow> _windows = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _shellTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private IntPtr _desktop;
    private SettingsWindow? _settingsWindow;

    public IReadOnlyList<FenceConfig> Fences => _fences;

    public FenceWindow? WindowFor(FenceConfig fence) => _windows.GetValueOrDefault(fence.Id);

    public FenceManager()
    {
        _saveTimer.Tick += (_, _) => Save();
    }

    public void Start()
    {
        _fences.AddRange(ConfigStore.Load() ?? DefaultFences());
        RecoverOrphanFolders();

        foreach (var fence in _fences)
            Show(fence);

        Save();

        _desktop = NativeMethods.FindWindow("Progman", null);
        _shellTimer.Tick += (_, _) => RecoverFromShellRestart();
        _shellTimer.Start();
    }

    public void ShowSettings()
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }

        _settingsWindow.WindowState = WindowState.Normal;
        // Briefly on top, so it also appears when asked for from outside the app.
        _settingsWindow.Topmost = true;
        _settingsWindow.Activate();
        _settingsWindow.Topmost = false;
    }

    /// <summary>Replaces the layout with a backup; files in the fences are not touched.</summary>
    public bool Restore(string backup)
    {
        if (ConfigStore.Read(backup) is not { } restored)
            return false;

        Save();
        ConfigStore.Backup(force: true);

        CloseWindows();
        _fences.Clear();
        _fences.AddRange(restored);
        RecoverOrphanFolders();
        foreach (var fence in _fences)
            Show(fence);
        Save();
        return true;
    }

    // The fences belong to the Explorer desktop, so they are built again when Explorer restarts.
    private void RecoverFromShellRestart()
    {
        var desktop = NativeMethods.FindWindow("Progman", null);
        if (desktop == IntPtr.Zero)
            return;

        var lost = _windows.Values.Any(w => !NativeMethods.IsWindow(new WindowInteropHelper(w).Handle));
        if (desktop == _desktop && !lost)
            return;

        _desktop = desktop;
        CrashLog.Write("O Explorador reiniciou; as fences foram recriadas", null);
        CloseWindows();
        foreach (var fence in _fences)
            Show(fence);
    }

    private void CloseWindows()
    {
        // Saving waits, so that closing does not record positions of windows being torn down.
        _saveTimer.Stop();
        foreach (var window in _windows.Values)
        {
            try
            {
                window.CloseForReal();
            }
            catch (InvalidOperationException ex)
            {
                CrashLog.Write("Falha ao fechar uma fence", ex);
            }
        }

        _windows.Clear();
    }

    public void CreateFence()
    {
        Add(new FenceConfig());
    }

    public void CreatePortal()
    {
        var dialog = new OpenFolderDialog { Title = "Escolha a pasta do portal" };
        if (dialog.ShowDialog() != true)
            return;

        var path = dialog.FolderName;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        Add(new FenceConfig { Title = name.Length > 0 ? name : path, PortalPath = path });
    }

    public void CreateRecycleBin()
    {
        if (_fences.Any(f => f.IsRecycleBin))
        {
            MessageBox.Show("A fence da Lixeira já existe.", "DeskFences");
            return;
        }

        Add(new FenceConfig { Title = "Lixeira", IsRecycleBin = true });
    }

    /// <summary>Screen area each fence takes up; a collapsed one counts as its title bar even while peeking.</summary>
    public List<Int32Rect> FenceBounds()
    {
        var bounds = new List<Int32Rect>();
        foreach (var (id, window) in _windows)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (!NativeMethods.GetWindowRect(handle, out var r))
                continue;

            var height = r.Bottom - r.Top;
            if (_fences.First(f => f.Id == id).Collapsed)
                height = Math.Min(height, (int)(30 * System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleY));
            bounds.Add(new Int32Rect(r.Left, r.Top, r.Right - r.Left, height));
        }

        return bounds;
    }

    public List<Int32Rect> OtherFenceBounds(FenceWindow current)
    {
        var bounds = new List<Int32Rect>();
        foreach (var window in _windows.Values.Where(w => w != current))
        {
            if (NativeMethods.GetWindowRect(new WindowInteropHelper(window).Handle, out var r))
                bounds.Add(new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
        }

        return bounds;
    }

    // Fences always sit below normal windows, so raising one means lowering the others.
    public void BringAboveOtherFences(FenceWindow current)
    {
        foreach (var window in _windows.Values.Where(w => w != current))
            NativeMethods.SetWindowPos(new WindowInteropHelper(window).Handle, NativeMethods.HWND_BOTTOM,
                0, 0, 0, 0, NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    private void Add(FenceConfig fence)
    {
        var offset = _fences.Count % 8 * 30;
        fence.X = 120 + offset;
        fence.Y = 120 + offset;
        _fences.Add(fence);
        Show(fence);
        Save();
    }

    public void RemoveFence(FenceConfig fence)
    {
        // A portal or the bin only mirrors something else: nothing is touched.
        if (fence.PortalPath != null || fence.IsRecycleBin)
        {
            Forget(fence);
            return;
        }

        var folder = FileOps.FenceFolder(fence.Id);
        var failed = ReturnToDesktop(Directory.GetFileSystemEntries(folder));
        if (failed > 0)
        {
            MessageBox.Show($"{failed} item(ns) não puderam voltar para a área de trabalho. A fence foi mantida.",
                "DeskFences");
            return;
        }

        Forget(fence);
        Directory.Delete(folder);
    }

    private void Forget(FenceConfig fence)
    {
        _windows[fence.Id].CloseForReal();
        _windows.Remove(fence.Id);
        _fences.Remove(fence);
        Save();
    }

    /// <returns>Number of items that could not be moved.</returns>
    public int ReturnToDesktop(IEnumerable<string> paths)
    {
        var failed = 0;
        foreach (var path in paths)
        {
            try
            {
                var isDirectory = Directory.Exists(path);
                var target = FileOps.UniquePath(FileOps.Desktop, Path.GetFileName(path), isDirectory);
                if (isDirectory)
                    Directory.Move(path, target);
                else
                    File.Move(path, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }

        return failed;
    }

    public void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void Save()
    {
        _saveTimer.Stop();
        ConfigStore.Save(_fences);
    }

    private void Show(FenceConfig fence)
    {
        var window = new FenceWindow(fence, this);
        _windows[fence.Id] = window;
        window.Show();
    }

    // A lost or damaged config must not leave files hidden with no fence to show them.
    private void RecoverOrphanFolders()
    {
        if (!Directory.Exists(FileOps.FencesRoot))
            return;

        foreach (var folder in Directory.GetDirectories(FileOps.FencesRoot))
        {
            var id = Path.GetFileName(folder);
            if (_fences.Any(f => f.Id == id) || !Directory.EnumerateFileSystemEntries(folder).Any())
                continue;

            _fences.Add(new FenceConfig { Id = id, Title = "Recuperada" });
        }
    }

    private static List<FenceConfig> DefaultFences() =>
        new() { new FenceConfig { Title = "Minha fence", X = SystemParameters.WorkArea.Right - 360, Y = 20 } };
}
