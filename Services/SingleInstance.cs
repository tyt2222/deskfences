using System.Runtime.InteropServices;
using System.Windows;

namespace DeskFences.Services;

/// <summary>Messages from a newly started copy to the one already running.</summary>
public static class SingleInstance
{
    private const string ShowName = "DeskFences.Show";
    private const string QuitName = "DeskFences.Quit";

    // Kept alive for as long as the app runs.
    private static readonly List<object> Listeners = new();

    public static void Listen(Application app, Action show)
    {
        Register(ShowName, () => app.Dispatcher.BeginInvoke(show));
        Register(QuitName, () => app.Dispatcher.BeginInvoke(new Action(app.Shutdown)));
    }

    /// <returns>False when no copy is running.</returns>
    public static bool RequestShow()
    {
        // Lets the running copy bring its window to the front.
        AllowSetForegroundWindow(-1);
        return Signal(ShowName);
    }

    public static bool RequestQuit() => Signal(QuitName);

    private static void Register(string name, Action action)
    {
        var handle = new EventWaitHandle(false, EventResetMode.AutoReset, name);
        var registration = ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => action(), null, -1, false);
        Listeners.Add(handle);
        Listeners.Add(registration);
    }

    private static bool Signal(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var handle))
            return false;

        using (handle)
            return handle.Set();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
