using System.Windows;
using System.Windows.Threading;

namespace VatisSync.App.Tests;

/// <summary>
/// A UI thread for view models that update from background work, as the window's do. It runs a WPF dispatcher with a
/// plain <see cref="Application"/> (never the app's own App, whose startup reads the user's settings and reaches vATIS),
/// so <c>Application.Current.Dispatcher</c> exists and background updates are handed to this thread, as in the app.
/// Everything a test does with such a view model goes through <see cref="Run"/> or <see cref="Get{T}"/>.
/// </summary>
internal static class UiThread
{
    private static readonly Lazy<Dispatcher> Dispatcher = new(Start);

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ready.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            System.Windows.Threading.Dispatcher.Run();
        })
        { IsBackground = true, Name = "test UI thread" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    }

    public static Task Run(Action action) => Dispatcher.Value.InvokeAsync(action).Task;

    public static Task<T> Get<T>(Func<T> read) => Dispatcher.Value.InvokeAsync(read).Task;

    /// <summary>Runs async work that starts on the UI thread, such as a command, and waits for all of it.</summary>
    public static Task RunAsync(Func<Task> action) => Dispatcher.Value.InvokeAsync(action).Task.Unwrap();
}
