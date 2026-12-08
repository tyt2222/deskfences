using System.Windows.Threading;

namespace DeskFences.Services;

/// <summary>
/// Background thread for slow shell calls (icons, thumbnails, Recycle Bin), so the windows stay responsive.
/// The shell requires a single threaded apartment, which the thread pool does not offer.
/// </summary>
public static class ShellWorker
{
    private static readonly Lazy<Dispatcher> Worker = new(() =>
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    });

    public static Task<T> Run<T>(Func<T> work) => Worker.Value.InvokeAsync(work).Task;
}
