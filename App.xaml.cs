using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using DotNetEnv;
using Turn_One_Link.Services;
using Application = System.Windows.Application;

namespace Turn_One_Link;

public partial class App : Application
{
    private System.Windows.Forms.NotifyIcon _trayIcon = null!;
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

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "Turn One Link",
            Icon = LoadTrayIcon(),
            Visible = false
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => ShowMainWindow());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    public void MinimizeToTray()
    {
        MainWindow?.Hide();
        _trayIcon.Visible = true;
    }

    public void ShowMainWindow()
    {
        if (MainWindow == null) return;
        _trayIcon.Visible = false;
        MainWindow.Show();
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    public void ExitApp()
    {
        ((MainWindow)MainWindow!).PrepareExit();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _instance?.Dispose();
        Shutdown();
    }

    /// <summary>Windows is shutting down or signing out: no time for questions, only to end the session.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) (MainWindow as MainWindow)?.PrepareExit();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIcon?.Dispose();
        if (_highResTimerActive)
        {
            try { TimeEndPeriod(1); } catch { }
            _highResTimerActive = false;
        }
        base.OnExit(e);
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Content/logo32.png");
            var stream = GetResourceStream(uri)?.Stream;
            if (stream != null)
            {
                var bmp = new System.Drawing.Bitmap(stream);
                return System.Drawing.Icon.FromHandle(bmp.GetHicon());
            }
        }
        catch { }
        return System.Drawing.SystemIcons.Application;
    }
}
