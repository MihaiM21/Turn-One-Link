using System.IO;

namespace Turn_One_Link.Services;

/// <summary>
/// Where Turn One Link keeps per-user state: <c>%LOCALAPPDATA%\TurnOneLinkData</c>, or <c>TurnOneLink</c> for Debug
/// builds. Never the install folder (<see cref="InstallFolder"/>): the installer deletes whatever is in there when
/// it runs again, and so does uninstalling.
/// </summary>
public static class AppPaths
{
    /// <summary>Velopack's pack id, which is also the folder it installs into. build_installer.ps1 passes the same one.</summary>
    public const string InstallFolder = "TurnOneLinkApp";

#if DEBUG
    public const string DataFolder = "TurnOneLink";
#else
    public const string DataFolder = "TurnOneLinkData";
#endif

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolder);

    public static string SessionLogsDir => Path.Combine(DataDir, "sessions");

    /// <summary>
    /// Optional KEY=VALUE overrides (e.g. <c>LOCAL_WS_PORT</c>, <c>F1_UDP_PORT</c>). Release builds read
    /// only this file; production defaults are compiled in, so no .env ships with the installer.
    /// </summary>
    public static string OverridesEnv => Path.Combine(DataDir, "overrides.env");
}
