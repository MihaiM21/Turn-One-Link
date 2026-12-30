using System.IO;
using System.Windows;
using Turn_One_Link.Services;
using UserControl = System.Windows.Controls.UserControl;

namespace Turn_One_Link.Views;

public partial class SettingsView : UserControl
{
    private readonly AppSettings _settings;

    public event Action<bool>? ConsoleModeChanged;
    public event Action? ReportPressed;
    public event Action? LogPressed;
    public event Action? SignOutPressed;

    public SettingsView(AppSettings settings, string driver)
    {
        InitializeComponent();
        _settings = settings;
        StartSwitch.IsChecked = Autostart.IsOn;
        (settings.CloseToTray ? KeepChoice : QuitChoice).IsChecked = true;
        LiveSwitch.IsChecked = settings.LiveStreaming;
        ConsoleSwitch.IsChecked = settings.F1ConsoleMode;
        CrashSwitch.IsChecked = settings.SendCrashReports;
        RecordingSwitch.IsChecked = settings.EnableSessionLogging;
        AccountSetting.Header = driver;
        VersionText.Text = $"Turn One Link {AppInfo.Version}";
        ShowConsoleHelp();
    }

    private void ShowConsoleHelp() => ConsoleSetting.Tag = _settings.F1ConsoleMode
        ? "Get on track with it. The main page says what to set in the game."
        : "For PlayStation and Xbox on your network.";

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        try { Autostart.Set(StartSwitch.IsChecked == true); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
        StartSwitch.IsChecked = Autostart.IsOn; // what Windows kept, not what was asked
    }

    private void Closing_Click(object sender, RoutedEventArgs e) => Save(s => s.CloseToTray = KeepChoice.IsChecked == true);

    private void Live_Click(object sender, RoutedEventArgs e) => Save(s => s.LiveStreaming = LiveSwitch.IsChecked == true);

    private void Crash_Click(object sender, RoutedEventArgs e) => Save(s => s.SendCrashReports = CrashSwitch.IsChecked == true);

    private void Recording_Click(object sender, RoutedEventArgs e) => Save(s => s.EnableSessionLogging = RecordingSwitch.IsChecked == true);

    private void Console_Click(object sender, RoutedEventArgs e)
    {
        Save(s => s.F1ConsoleMode = ConsoleSwitch.IsChecked == true);
        ShowConsoleHelp();
        ConsoleModeChanged?.Invoke(_settings.F1ConsoleMode);
    }

    private void Save(Action<AppSettings> change)
    {
        change(_settings);
        _settings.Save();
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            System.Diagnostics.Process.Start("explorer.exe", $"\"{AppPaths.DataDir}\"")?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }

    private void Report_Click(object sender, RoutedEventArgs e) => ReportPressed?.Invoke();

    private void Log_Click(object sender, RoutedEventArgs e) => LogPressed?.Invoke();

    private void SignOut_Click(object sender, RoutedEventArgs e) => SignOutPressed?.Invoke();
}
