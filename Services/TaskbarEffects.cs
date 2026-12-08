using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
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
/// Repaints only the backgrounds of the taskbar, the Start menu and the notification panels, leaving
/// their contents as they are. Windows 11 draws them inside its own processes, so a small native
/// component (native\TaskbarBackdrop.cpp) is loaded there to do it.
/// </summary>
public static class TaskbarEffects
{
    private static readonly Guid Component = new("7c0b3c7a-5b0e-4c3e-9c55-2e0d5b6a9f41");
    private const int ElementNotFound = unchecked((int)0x80070490);

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskFences", "shell");

    // The component reads what to paint from here, and undoes everything when it stops being refreshed.
    private static readonly string RequestFile = Path.Combine(Folder, "request.bin");

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(1) };

    // Processes that already have the component, and those it is being loaded into.
    private static readonly HashSet<int> Loaded = new();
    private static readonly HashSet<int> Pending = new();

    // Failed attempts, and when each process may be tried again.
    private static readonly Dictionary<int, (int Failures, long Next)> Retries = new();

    private static readonly int Session = Process.GetCurrentProcess().SessionId;

    private static string? _componentPath;
    private static int _tick;
    private static int _explorer;
    private static DateTime _explorerLoadedAt;
    private static int _quickRestarts;

    static TaskbarEffects() => Timer.Tick += (_, _) => Refresh();

    public static bool Available => Assembly.GetExecutingAssembly().GetManifestResourceInfo("TaskbarBackdrop.dll") != null;

    /// <summary>Applies the current settings; call it again after changing them.</summary>
    public static void Apply()
    {
        if (Surfaces() == 0 || !Available)
        {
            Restore();
            return;
        }

        try
        {
            _componentPath ??= Extract();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("Não foi possível preparar o efeito da barra de tarefas", ex);
            return;
        }

        Timer.Start();
        _tick = 0;
        Refresh();
    }

    public static void Restore()
    {
        Timer.Stop();
        if (_componentPath != null)
            WriteRequest(TaskbarEffect.None);
    }

    // Same bits as the Surface enum of the component.
    private static uint Surfaces()
    {
        var settings = Settings.Current;
        if (settings.TaskbarEffect == TaskbarEffect.None)
            return 0;

        return (settings.EffectOnTaskbar ? 1u : 0) | (settings.EffectOnStart ? 2u : 0) |
               (settings.EffectOnTray ? 4u : 0) | (settings.EffectOnNotifications ? 8u : 0) |
               (settings.EffectOnSearch ? 16u : 0);
    }

    private static void Refresh()
    {
        WriteRequest(Settings.Current.TaskbarEffect);

        // Listing processes is the costly part, so it is done once for all and not on every tick.
        if (_tick++ % 3 != 0)
            return;

        var surfaces = Surfaces();
        var wanted = new List<string>();
        if ((surfaces & (1 | 4)) != 0)
            wanted.Add("explorer");
        if ((surfaces & 2) != 0)
            wanted.Add("StartMenuExperienceHost");
        if ((surfaces & 8) != 0)
        {
            wanted.Add("ShellExperienceHost");
            wanted.Add("ShellHost"); // quick settings
        }
        if ((surfaces & 16) != 0)
            wanted.Add("SearchHost");

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (wanted.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase))
                    Connect(process);
            }
        }
    }

    private static void WriteRequest(TaskbarEffect effect)
    {
        var settings = Settings.Current;

        // A blurred background keeps only part of the chosen colour, so the blur stays visible.
        var strength = Math.Clamp(settings.TaskbarStrength, 0, 100) / 100.0;
        if (effect == TaskbarEffect.Blur)
            strength *= 0.7;

        var data = new byte[152];
        using (var writer = new BinaryWriter(new MemoryStream(data)))
        {
            writer.Write((uint)effect);
            writer.Write((uint)Math.Round(strength * 255) << 24 | ParseColor(settings.TaskbarColor));
            writer.Write(18u);
            writer.Write(Surfaces());
            writer.Write((ulong)Environment.TickCount64);
            writer.Write(System.Text.Encoding.Unicode.GetBytes(Path.GetFileName(_componentPath!)));
        }

        try
        {
            using var file = new FileStream(RequestFile, FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete);
            file.Write(data);
        }
        catch (IOException)
        {
            // Written again in a second.
        }
    }

    private static uint ParseColor(string color) =>
        uint.TryParse(color.TrimStart('#'), System.Globalization.NumberStyles.HexNumber, null, out var value)
            ? value & 0xFFFFFF
            : 0;

    // Loads the component into a process, again whenever Windows restarts that process.
    private static void Connect(Process process)
    {
        var id = process.Id;
        if (Loaded.Contains(id) || Pending.Contains(id) || process.SessionId != Session)
            return;

        // Windows freezes panels that are not on screen; they cannot be connected to until they wake up.
        if (Retries.GetValueOrDefault(id).Next > Environment.TickCount64 || IsSuspended(process))
            return;

        if (HasComponent(process))
        {
            Loaded.Add(id);
            return;
        }

        var processName = process.ProcessName;
        if (processName.Equals("explorer", StringComparison.OrdinalIgnoreCase) && !ExplorerIsSafe(id))
            return;

        Pending.Add(id);
        var dispatcher = Timer.Dispatcher;
        var path = _componentPath!;
        Task.Run(() =>
        {
            var done = false;
            try
            {
                done = Load((uint)id, path);
            }
            catch (Exception ex)
            {
                CrashLog.Write($"Falha ao aplicar o efeito em {processName}", ex);
            }

            // A panel not opened yet has nothing to connect to, so it is tried again later.
            dispatcher.BeginInvoke(() =>
            {
                Pending.Remove(id);
                if (done)
                {
                    Loaded.Add(id);
                    Retries.Remove(id);
                    return;
                }

                var failures = Retries.GetValueOrDefault(id).Failures + 1;
                Retries[id] = (failures, Environment.TickCount64 + Math.Min(3000 * failures, 15000));
            });
        });
    }

    private static bool IsSuspended(Process process) =>
        process.Threads.Cast<ProcessThread>().All(t =>
            t.ThreadState == System.Diagnostics.ThreadState.Wait && t.WaitReason == ThreadWaitReason.Suspended);

    private static bool HasComponent(Process process)
    {
        try
        {
            var name = Path.GetFileName(_componentPath!);
            return process.Modules.Cast<ProcessModule>()
                .Any(m => string.Equals(m.ModuleName, name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    // Explorer closing right after receiving the component, twice, means it is not safe here.
    private static bool ExplorerIsSafe(int explorer)
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        GetWindowThreadProcessId(taskbar, out var shell);
        if (shell != explorer || _explorer == explorer)
            return true;

        if (_explorer != 0 && DateTime.Now - _explorerLoadedAt < TimeSpan.FromMinutes(1) && ++_quickRestarts >= 2)
        {
            CrashLog.Write("Efeito da barra de tarefas desligado: o Explorador reiniciou logo após aplicá-lo", null);
            Settings.Current.TaskbarEffect = TaskbarEffect.None;
            Settings.Current.Save();
            Restore();
            return false;
        }

        _explorer = explorer;
        _explorerLoadedAt = DateTime.Now;
        return true;
    }

    private static bool Load(uint processId, string path)
    {
        var result = ElementNotFound;

        // Each connection name serves a single client, so the first free one is used.
        for (var i = 1; i <= 100 && result == ElementNotFound; i++)
            result = InitializeXamlDiagnosticsEx($"VisualDiagConnection{i}", processId, "", path, Component, null);

        if (result < 0 && result != ElementNotFound)
            CrashLog.Write($"O efeito não pôde ser aplicado (0x{result:X8})", null);
        return result >= 0;
    }

    // The file name carries its contents' hash: a copy still loaded somewhere cannot be overwritten.
    private static string Extract()
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("TaskbarBackdrop.dll")!;
        using var bytes = new MemoryStream();
        resource.CopyTo(bytes);

        // The Start menu and the notification panel run isolated and need permission to read this folder.
        var folder = Directory.CreateDirectory(Folder);
        var security = folder.GetAccessControl();
        foreach (var packages in new[] { "S-1-15-2-1", "S-1-15-2-2" })
        {
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(packages),
                FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        }
        folder.SetAccessControl(security);

        var path = Path.Combine(Folder,
            $"ShellBackdrop-{Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..8]}.dll");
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
