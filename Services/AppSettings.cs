using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Turn_One_Link.Services;

/// <summary>
/// Persists the driver's choices to settings.json in
/// <see cref="AppPaths.DataDir"/> (the install folder is replaced on every update).
/// </summary>
public sealed class AppSettings
{
    private static readonly string SettingsPath = Path.Combine(AppPaths.DataDir, "settings.json");

    // Builds before 1.2 kept settings next to the exe; read them once if nothing newer exists.
    private static readonly string LegacySettingsPath = Path.Combine(
        AppDomain.CurrentDomain.BaseDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>For tests, which must not write into anyone's settings.</summary>
    internal static bool IsReadOnly { get; set; }

    // ── Defaults ──────────────────────────────────────────────────────────────

    /// <summary>Closing the window keeps Link recording, next to the clock. Off: closing it quits. Default: on.</summary>
    [JsonPropertyName("closeToTray")]
    public bool CloseToTray { get; set; } = true;

    /// <summary>The driver has been told once where Link goes when its window closes.</summary>
    [JsonPropertyName("trayExplained")]
    public bool TrayExplained { get; set; }

    /// <summary>The phone display was opened at least once, so it runs from the start. Until then Windows has no reason to ask about the network.</summary>
    [JsonPropertyName("phoneInUse")]
    public bool PhoneInUse { get; set; }

    /// <summary>The port that was free last time, kept so that the phone's address stays the same.</summary>
    [JsonPropertyName("phonePort")]
    public int? PhonePort { get; set; }

    /// <summary>Keep a full telemetry log of each session on this PC, about 10 MB a minute. Default: off, except in Debug builds.</summary>
    [JsonPropertyName("enableSessionLogging")]
    public bool EnableSessionLogging { get; set; } =
#if DEBUG
        true;
#else
        false;
#endif

    /// <summary>
    /// Stream telemetry live while driving (spectators, OBS overlays). Laps are recorded and uploaded
    /// regardless (plan D3), so this is off by default.
    /// </summary>
    [JsonPropertyName("liveStreaming")]
    public bool LiveStreaming { get; set; } = false;

    /// <summary>F1 25 on PlayStation / Xbox: listen for its UDP telemetry without a game on this PC. Default: off.</summary>
    [JsonPropertyName("f1ConsoleMode")]
    public bool F1ConsoleMode { get; set; } = false;

    /// <summary>Send anonymous crash reports (no telemetry, no account data). Default: on.</summary>
    [JsonPropertyName("sendCrashReports")]
    public bool SendCrashReports { get; set; } = true;

    // ── Persistence ───────────────────────────────────────────────────────────

    /// <summary>
    /// Loads settings from disk. Returns defaults if the file is missing or corrupt.
    /// </summary>
    public static AppSettings Load()
    {
        try
        {
            var path = File.Exists(SettingsPath) ? SettingsPath : LegacySettingsPath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch { /* silently use defaults */ }

        return new AppSettings();
    }

    /// <summary>
    /// Saves current settings to disk. Silently ignores IO errors.
    /// </summary>
    public void Save()
    {
        if (IsReadOnly) return;
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch { }
    }
}
