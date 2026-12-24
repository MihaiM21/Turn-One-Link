namespace Turn_One_Link.Services;

/// <summary>
/// One Turn One Link per Windows user: two would record every lap twice. The second one asks the first to show
/// its window and leaves. A restart (<see cref="AfterExit"/>) waits for the old one to finish instead.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    /// <summary>Passed to the copy that is started just before this one exits.</summary>
    public const string AfterExit = "--after-exit";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private RegisteredWaitHandle? _wait;

    private SingleInstance(Mutex mutex, EventWaitHandle show) => (_mutex, _show) = (mutex, show);

    /// <summary>Null when another one is already running; it has been asked to come forward.</summary>
    public static SingleInstance? TryClaim(string name, TimeSpan patience)
    {
        var mutex = new Mutex(false, $@"Local\{name}");
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Show");
        bool isOurs;
        try { isOurs = mutex.WaitOne(patience); }
        catch (AbandonedMutexException) { isOurs = true; } // the last one crashed

        if (isOurs) return new SingleInstance(mutex, show);
        show.Set();
        show.Dispose();
        mutex.Dispose();
        return null;
    }

    public void OnAskedToShow(Action show) =>
        _wait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _wait?.Unregister(null);
        try { _mutex.ReleaseMutex(); } catch (ApplicationException) { /* not on the thread that claimed it; Windows frees it on exit */ }
        _mutex.Dispose();
        _show.Dispose();
    }
}
