using System.Diagnostics;
using System.Windows;

namespace DeskFences.Services;

/// <summary>
/// Keeps a local record of failures: a text log for ordinary errors and, for crashes the app cannot
/// catch, a memory dump written by the .NET runtime. Nothing is sent anywhere.
/// </summary>
public static class CrashLog
{
    private const int MaxDumps = 3;

    private static readonly (string Name, string Value)[] DumpVariables =
    {
        ("DOTNET_DbgEnableMiniDump", "1"),
        // 1 is the small dump: stacks, without the whole memory of the app.
        ("DOTNET_DbgMiniDumpType", "1"),
        ("DOTNET_DbgMiniDumpName", "")
    };

    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFences", "logs");

    private static readonly string LogFile = Path.Combine(Folder, "erros.log");
    private static readonly string RunningFile = Path.Combine(Folder, "em-execucao.txt");

    /// <summary>
    /// The runtime only reads the dump settings when a process starts, so the app starts itself again with them.
    /// </summary>
    /// <returns>True when a new process took over and this one must exit.</returns>
    public static bool RestartWithDumps(string[] args)
    {
        if (Environment.GetEnvironmentVariable(DumpVariables[0].Name) == "1")
        {
            // Programs opened from a fence must not inherit the settings.
            foreach (var (name, _) in DumpVariables)
                Environment.SetEnvironmentVariable(name, null);
            return false;
        }

        if (Debugger.IsAttached || Environment.ProcessPath is not { } executable)
            return false;

        try
        {
            Directory.CreateDirectory(Folder);
            DeleteOldDumps();

            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            foreach (var argument in args)
                start.ArgumentList.Add(argument);
            foreach (var (name, value) in DumpVariables)
                start.Environment[name] = value;
            // %d becomes the process id.
            start.Environment["DOTNET_DbgMiniDumpName"] = Path.Combine(Folder, "falha-%d.dmp");
            Process.Start(start);
            return true;
        }
        catch (Exception ex)
        {
            Write("Não foi possível ativar o relatório de falhas", ex);
            return false;
        }
    }

    public static void Attach(Application app)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            Write("Erro na interface (o app continuou aberto)", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write("Erro que encerrou o app", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write("Erro em tarefa de segundo plano", e.Exception);
            e.SetObserved();
        };
    }

    public static void SessionStarted()
    {
        Try(() =>
        {
            Directory.CreateDirectory(Folder);
            if (File.Exists(RunningFile))
                Write($"A sessão iniciada em {File.ReadAllText(RunningFile)} terminou sem o app ser fechado", null);
            File.WriteAllText(RunningFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        });
    }

    public static void SessionEnded() => Try(() => File.Delete(RunningFile));

    public static void Write(string what, Exception? error)
    {
        Try(() =>
        {
            Directory.CreateDirectory(Folder);
            // Starts over instead of growing forever.
            if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 1_000_000)
                File.Move(LogFile, LogFile + ".antigo", true);
            File.AppendAllText(LogFile,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {what}{Environment.NewLine}{error}{Environment.NewLine}");
        });
    }

    private static void DeleteOldDumps()
    {
        foreach (var dump in new DirectoryInfo(Folder).GetFiles("falha-*.dmp")
                     .OrderByDescending(f => f.LastWriteTime).Skip(MaxDumps))
            Try(dump.Delete);
    }

    // Logging must never be the reason the app fails.
    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
