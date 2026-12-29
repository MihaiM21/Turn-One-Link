using Microsoft.Win32;

namespace Turn_One_Link.Services;

/// <summary>Start with Windows: this user's Run key, without administrator rights.</summary>
public static class Autostart
{
    /// <summary>Started by Windows: no window, only the icon by the clock.</summary>
    public const string InTray = "--tray";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // Debug builds have their own data folder; their own entry too, so they never replace the installed app's.
    private const string Entry = AppPaths.DataFolder;

    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Entry) is string;
        }
    }

    public static void Set(bool isOn)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (isOn) key.SetValue(Entry, $"\"{Environment.ProcessPath}\" {InTray}");
        else key.DeleteValue(Entry, throwOnMissingValue: false);
    }
}
