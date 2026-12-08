using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace DeskFences.Services;

public static class ItemActions
{
    private static readonly string[] Executables = { ".exe", ".bat", ".cmd", ".com", ".lnk" };

    public static bool CanRunAsAdmin(string path) =>
        File.Exists(path) && Executables.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static void RunAsAdmin(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" });

    public static void OpenTerminal(string path)
    {
        var target = ResolveShortcut(path);
        var folder = Directory.Exists(target) ? target : Path.GetDirectoryName(target)!;

        try
        {
            var windowsTerminal = new ProcessStartInfo("wt.exe") { UseShellExecute = false };
            windowsTerminal.ArgumentList.Add("-d");
            // Windows Terminal treats a bare ";" as the start of another command.
            windowsTerminal.ArgumentList.Add(folder.Replace(";", "\\;"));
            Process.Start(windowsTerminal);
        }
        catch (Win32Exception)
        {
            Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = folder });
        }
    }

    public static string? FindVsCode()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Programs\Microsoft VS Code\Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Microsoft VS Code\Code.exe")
        };

        // Custom install locations keep "code.cmd" in a bin folder next to Code.exe.
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (File.Exists(Path.Combine(folder, "code.cmd")))
                candidates.Add(Path.GetFullPath(Path.Combine(folder, "..", "Code.exe")));
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    public static void OpenInVsCode(string vsCode, IEnumerable<string> paths)
    {
        var start = new ProcessStartInfo(vsCode) { UseShellExecute = false };
        // When closed, VS Code brings back the last window and would open a second one for the path.
        var running = Process.GetProcessesByName("Code");
        if (running.Length == 0)
            start.ArgumentList.Add("--reuse-window");
        foreach (var path in paths)
            start.ArgumentList.Add(ResolveShortcut(path));
        Process.Start(start);
    }

    /// <summary>Sends to the Recycle Bin; Windows asks first when that is not possible.</summary>
    public static void Delete(string path)
    {
        if (Directory.Exists(path))
            FileSystem.DeleteDirectory(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin);
        else
            FileSystem.DeleteFile(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin);
    }

    /// <summary>True for folders and for shortcuts that point to one.</summary>
    public static bool IsFolder(string path) => Directory.Exists(ResolveShortcut(path));

    // A shortcut stands for its target when opening a terminal or an editor.
    private static string ResolveShortcut(string path)
    {
        if (!Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            return path;

        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell")!;
            var shell = Activator.CreateInstance(type)!;
            var link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                new object[] { path })!;
            var target = link.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null) as string;
            return Path.Exists(target) ? target! : path;
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException)
        {
            return path;
        }
    }
}
