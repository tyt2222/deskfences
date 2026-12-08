using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;

namespace DeskFences.Services;

/// <summary>Per-user install: no administrator rights needed.</summary>
public static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DeskFences";

    // Written next to the app so that crash reports keep working in the single file build.
    private static readonly string[] SupportFiles = { "createdump.exe", "mscordaccore.dll" };

    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DeskFences");

    public static readonly string Executable = Path.Combine(Folder, "DeskFences.exe");

    // Windows search lists whatever has a shortcut here.
    private static readonly string Shortcut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "DeskFences.lnk");

    /// <summary>The downloaded installer is the app itself, recognised by its file name.</summary>
    public static bool IsSetup =>
        Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "")
            .Contains("Setup", StringComparison.OrdinalIgnoreCase);

    public static void Install(bool startWithWindows)
    {
        StopRunning();
        Directory.CreateDirectory(Folder);
        Retry(() => File.Copy(Environment.ProcessPath!, Executable, true));

        foreach (var name in SupportFiles)
        {
            using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (resource == null)
                continue;

            using var file = File.Create(Path.Combine(Folder, name));
            resource.CopyTo(file);
        }

        CreateShortcut(Executable);
        AutoStart.Set(startWithWindows, Executable);

        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "DeskFences");
        key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version!.ToString(3));
        key.SetValue("DisplayIcon", Executable);
        key.SetValue("InstallLocation", Folder);
        key.SetValue("UninstallString", $"\"{Executable}\" --uninstall");
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
    }

    /// <returns>Number of items that could not go back to the desktop; nothing is removed in that case.</returns>
    public static int Uninstall()
    {
        StopRunning();

        // Files must not stay hidden once there is no app to show them.
        if (Directory.Exists(FileOps.FencesRoot))
        {
            var manager = new FenceManager();
            var failed = 0;
            foreach (var folder in Directory.GetDirectories(FileOps.FencesRoot))
            {
                failed += manager.ReturnToDesktop(Directory.GetFileSystemEntries(folder));
                if (!Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }

            if (failed > 0)
                return failed;

            if (!Directory.EnumerateFileSystemEntries(FileOps.FencesRoot).Any())
            {
                new DirectoryInfo(FileOps.FencesRoot).Attributes = FileAttributes.Directory;
                Directory.Delete(FileOps.FencesRoot);
            }
        }

        File.Delete(Shortcut);
        AutoStart.Set(false, Executable);
        Registry.CurrentUser.DeleteSubKey(UninstallKey, false);

        // A running program cannot delete itself, so a hidden command does it after the app exits.
        if (FileOps.SamePath(Path.GetDirectoryName(Environment.ProcessPath)!, Folder))
        {
            Process.Start(new ProcessStartInfo("cmd.exe",
                $"/c ping 127.0.0.1 -n 4 >nul & rmdir /s /q \"{Folder}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath()
            });
        }

        return 0;
    }

    /// <summary>Makes sure the app can be found by searching Windows.</summary>
    public static void EnsureShortcut()
    {
        if (!File.Exists(Shortcut))
            CreateShortcut(Environment.ProcessPath!);
    }

    private static void CreateShortcut(string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")!;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(Shortcut);
        link.TargetPath = target;
        link.WorkingDirectory = Path.GetDirectoryName(target);
        link.Description = "Fences na área de trabalho";
        link.Save();
    }

    // Asks the running app to close, which saves the layout, and insists if it does not.
    private static void StopRunning()
    {
        SingleInstance.RequestQuit();

        foreach (var process in Process.GetProcessesByName("DeskFences"))
        {
            if (process.Id == Environment.ProcessId)
                continue;

            if (!process.WaitForExit(4000))
            {
                process.Kill();
                process.WaitForExit(4000);
            }
        }
    }

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(300);
            }
        }
    }
}
