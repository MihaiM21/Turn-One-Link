using System.Net.Http;
using System.Text.Json;
using Velopack;
using Velopack.Sources;

namespace Turn_One_Link.Services;

/// <summary>
/// Checks GitHub Releases for a newer build of the installed channel (stable / beta), downloads it in
/// the background and applies it when Turn One Link closes — never in the middle of a session.
/// Does nothing when running from a dev build (not installed by Velopack).
/// Also asks the Hub whether this build is still supported (HCR-014 <c>compat</c>) — that check runs
/// for every build, installed or not.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private const string RepoUrl = "https://github.com/MihaiM21/Turn-One-Link";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    // prerelease: true so beta installs see beta releases; Velopack only offers packages of the
    // channel the app was installed from, so stable installs still only get stable builds.
    private readonly UpdateManager _manager = new(new GithubSource(RepoUrl, null, prerelease: true));
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly Action<string> _log;
    private readonly string? _apiBaseUrl;
    private System.Threading.Timer? _timer;
    private UpdateInfo? _ready;

    public UpdateService(Action<string> log, string? apiBaseUrl = null)
    {
        _log = log;
        _apiBaseUrl = apiBaseUrl;
    }

    /// <summary>False once the Hub says this version may no longer upload laps (until updated).</summary>
    public bool UploadsAccepted { get; private set; } = true;

    /// <summary>The version that is downloaded and installs when Link closes.</summary>
    public string? ReadyVersion => _ready?.TargetFullRelease.Version.ToString();

    /// <summary>A version is ready, or the Hub said whether it still takes laps from this one.</summary>
    public event Action? Changed;

    public void Start()
    {
        _ = CheckCompatAsync();
        if (!_manager.IsInstalled) return;
        _timer = new System.Threading.Timer(_ => _ = CheckAsync(), null, TimeSpan.FromSeconds(30), CheckInterval);
    }

    private async Task CheckAsync()
    {
        if (_ready != null) return;
        try
        {
            var update = await _manager.CheckForUpdatesAsync();
            if (update == null) return;

            var version = update.TargetFullRelease.Version.ToString();
            _log($"[UPDATE] Downloading version {version}...");
            await _manager.DownloadUpdatesAsync(update);

            _ready = update;
            _log($"[UPDATE] Version {version} is ready. It installs when you close Turn One Link.");
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            _log($"[UPDATE] Update check failed: {ex.Message}");
        }
    }

    /// <summary>Called on the way out: Velopack's updater waits for this process to end, then installs.</summary>
    public void InstallOnExit(bool restart)
    {
        if (_ready == null) return;
        try { _manager.WaitExitThenApplyUpdates(_ready, silent: true, restart: restart); }
        catch (Exception ex) { _log($"[UPDATE] Couldn't start the installer: {ex.Message}"); } // it is tried again at the next start
    }

    private async Task CheckCompatAsync()
    {
        if (string.IsNullOrWhiteSpace(_apiBaseUrl)) return;
        try
        {
            var url = $"{_apiBaseUrl}/simracing/link/compat?version={Uri.EscapeDataString(AppInfo.Version)}";
            using var response = await Http.GetAsync(url);
            if (!response.IsSuccessStatusCode) return; // older Hub without the endpoint: assume fine

            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var root = json.RootElement;
            UploadsAccepted = !root.TryGetProperty("uploadsAccepted", out var u) || u.GetBoolean();
            if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
            {
                _log($"[UPDATE] {m.GetString()}");
            }
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            // Offline or unexpected body: never block the app on this check.
        }
    }

    public void Dispose() => _timer?.Dispose();
}
