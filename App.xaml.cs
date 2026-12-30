using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using DotNetEnv;
using Turn_One_Link.Services;
using Application = System.Windows.Application;

namespace Turn_One_Link;

public partial class App : Application
{
    private Services.TrayIcon? _tray;
    private bool _highResTimerActive;
    private SingleInstance? _instance;

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")] private static extern uint TimeBeginPeriod(uint uMilliseconds);
    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")] private static extern uint TimeEndPeriod(uint uMilliseconds);

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            if (TimeBeginPeriod(1) == 0) _highResTimerActive = true;
        }
        catch { }

        // Production defaults are compiled in. Debug builds also read .env / .env.local next to
        // the exe (developer settings); every build reads the per-user overrides file last.
        try
        {
#if DEBUG
            foreach (var name in new[] { ".env", ".env.local" })
            {
                var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name);
                if (File.Exists(path)) Env.Load(path);
            }
#endif
            if (File.Exists(Services.AppPaths.OverridesEnv))
                Env.Load(Services.AppPaths.OverridesEnv);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load environment overrides: {ex.Message}");
        }

        base.OnStartup(e);

        // Only one per user. After "change the port" the old one is still closing, so give it a moment.
        var patience = e.Args.Contains(SingleInstance.AfterExit) ? TimeSpan.FromSeconds(15) : TimeSpan.Zero;
        _instance = SingleInstance.TryClaim(AppPaths.DataFolder, patience);
        if (_instance == null)
        {
            Shutdown();
            return;
        }
        _instance.OnAskedToShow(() => Dispatcher.InvokeAsync(ShowMainWindow));

        DispatcherUnhandledException += (_, args) => CrashReporting.Capture(args.Exception);

        _tray = new TrayIcon();
        _tray.Opened += ShowMainWindow;
        _tray.QuitPressed += () => Quit();

        var window = new MainWindow(_tray);
        MainWindow = window;
        if (!e.Args.Contains(Autostart.InTray)) window.Show();
        _ = window.StartAsync();
    }

    public void ShowMainWindow()
    {
        if (MainWindow == null) return;
        MainWindow.Show();
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    /// <param name="restart">Come back after a waiting update is installed.</param>
    public void Quit(bool restart = false)
    {
        (MainWindow as MainWindow)?.PrepareExit(restart);
        _instance?.Dispose();
        Shutdown();
    }

    /// <summary>Windows is shutting down or signing out: no time for questions, only to end the session.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) (MainWindow as MainWindow)?.PrepareExit(restart: null);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        if (_highResTimerActive)
        {
            try { TimeEndPeriod(1); } catch { }
            _highResTimerActive = false;
        }
        base.OnExit(e);
    }
}
