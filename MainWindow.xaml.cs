using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Turn_One_Link.Services;
using Turn_One_Link.Services.Now;
using Turn_One_Link.Services.Telemetry;
using Turn_One_Link.Services.Upload;
using Turn_One_Link.Views;

namespace Turn_One_Link;

/// <summary>
/// Connects the parts: the sim that is running, the session being recorded, the laps on their way to Turn One, and
/// the pages that show them.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly ActivityLog _log = new(ActivityLog.DefaultPath);
    private readonly TrayIcon _tray;
    private readonly AuthService _auth = new();
    private readonly ConnectionService _connection;
    private readonly PhoneLink _phone;
    private readonly SessionManager _sessionManager = new();
    private readonly CurrentSession _current = new();
    private readonly DeltaEngine _deltaEngine = new();
    private readonly FuelManager _fuelManager = new();
    private readonly SessionLoggingService _sessionLogger = new();
    private readonly LapRecorder _recorder;
    private readonly UploadQueue _uploads;
    private readonly SessionHistory _history = new(SessionHistory.DefaultPath);
    private readonly UpdateService _updates;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private ITelemetrySource? _telemetry;
    private TelemetryStreamingService? _streaming;
    private string _activeSourceName = "ACC";
    private bool _telemetryActive;

    private string? _game;
    private DateTime _gameSince;
    private DateTime? _lastTickAt;
    private UploadHealth _uploadHealth;
    private int _waitingLaps;
    private bool _isLive;

    private LoginView? _loginView;
    private DashboardView? _dashboard;
    private LogWindow? _logWindow;
    private CancellationTokenSource? _pairingCts;
    private PairingCode? _pairingCode;
    private bool _isExiting;
#if DEBUG
    private DateTime _lastSample = DateTime.MinValue;
#endif

    public MainWindow(TrayIcon tray)
    {
        InitializeComponent();
        _tray = tray;
        MaxHeight = SystemParameters.WorkArea.Height;
        SourceInitialized += (_, _) => WindowLook.Apply(this);
        SizeChanged += (_, _) => KeepOnScreen();

        _connection = new ConnectionService(_log.Add) { F1ConsoleMode = _settings.F1ConsoleMode };
        _connection.SimStatusChanged += state => Dispatcher.Invoke(() => OnSimChanged(state));

        // Local-first (D3): every lap is written to the outbox and uploaded from there, so a dropped
        // connection or a closed app never loses it.
        _recorder = new LapRecorder(LapRecorder.DefaultOutboxDir, _log.Add);
        _updates = new UpdateService(_log.Add, _auth.ApiBaseUrl);
        _uploads = new UploadQueue(LapRecorder.DefaultOutboxDir, _auth, () => _updates.UploadsAccepted, _log.Add);
        _recorder.OutboxChanged += _ => _uploads.Kick();
        _recorder.LapSaved += (id, lap) => _current.LapIs(id, lap, LapFate.Waiting);
        _recorder.EndLeftOpen(_history.Entries);
        _history.EndLeftOpen();
        _history.Changed += () => Dispatcher.InvokeAsync(ShowSessions);
        _uploads.LapAnswered += (id, lap, isTaken) => _current.LapIs(id, lap, isTaken ? LapFate.Sent : LapFate.Refused);
        _uploads.SessionStateChanged += p => _history.UploadChanged(p.SessionId, p.State, p.Refused, p.Waiting);
        _uploads.SessionStateChanged += p => _log.Add(
            $"[UPLOAD] Session {p.ShortId}: {p.Sent} uploaded, {p.Waiting} waiting" +
            (p.Refused > 0 ? $", {p.Refused} refused" : "") +
            (p.State == UploadState.Failed ? ". Trying again later." : "."));
        _uploads.HealthChecked += health =>
        {
            var waiting = _uploads.CountWaitingLaps();
            Dispatcher.InvokeAsync(() => (_uploadHealth, _waitingLaps) = (health, waiting));
        };
        _auth.SignInNeeded += _uploads.Kick; // the next pass says so in the window; recording goes on
        _updates.Changed += _uploads.Kick;

        _phone = new PhoneLink(_settings, PhoneLink.DefaultCodePath, _log.Add);
        _phone.Changed += () => Dispatcher.InvokeAsync(() => _dashboard?.ShowPhone());

        _clock.Tick += (_, _) => ShowNow();
    }

    /// <summary>Everything that runs without the window too: Windows can start Link next to the clock.</summary>
    public async Task StartAsync()
    {
        _uploads.Start();
        _updates.Start();
        _clock.Start();

        var (isSignedIn, error) = await _auth.TryRestoreSessionAsync();
        if (!isSignedIn)
        {
            ShowLogin(error);
            return;
        }
        OnSignedIn();
        await _auth.CheckSignInAsync();
        _uploads.Kick(); // send whatever an earlier run left in the outbox, or say why not
    }

    /// <summary>Ends what is open. <paramref name="restart"/>: null when Windows is shutting down, which is no time to install.</summary>
    public void PrepareExit(bool? restart = false)
    {
        if (_isExiting) return;
        _isExiting = true;
        _clock.Stop();
        if (restart is { } again) _updates.InstallOnExit(again);
        _updates.Dispose();
        _uploads.Dispose(); // anything not sent stays in the outbox for the next launch
        _connection.Dispose();

        // Close an open session and give its session_end a moment to reach the server.
        _sessionManager.OnSimDisconnected();
        if (_streaming is { } streaming)
        {
            // Off the UI thread: StopAsync's continuations must not need the dispatcher we're blocking.
            try { Task.Run(() => streaming.StopAsync()).Wait(TimeSpan.FromSeconds(4)); } catch (AggregateException) { }
        }

        _telemetry?.Dispose();
        _streaming?.Dispose();
        _phone.Dispose();
        _sessionLogger.FlushOnShutdown();
        _sessionLogger.Dispose();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_isExiting) return;
        e.Cancel = true;
        if (!_settings.CloseToTray)
        {
            ((App)System.Windows.Application.Current).Quit();
            return;
        }

        Hide();
        if (_settings.TrayExplained) return;
        _tray.Explain();
        _settings.TrayExplained = true;
        _settings.Save();
    }

    // ── What the window says ──────────────────────────────────────────────────

    private void ShowNow()
    {
        if (!_auth.IsAuthenticated)
        {
            _tray.Show("Sign in to record your laps", isRecording: false, TrayIcon.Dot.Attention);
            return;
        }

        var session = _current.View();
        var now = NowText.For(new NowFacts(
            _game, DateTime.UtcNow - _gameSince, _lastTickAt is { } t ? DateTime.UtcNow - t : null, session,
            _uploadHealth, _waitingLaps, _updates.ReadyVersion, F1Port(), LanAddress.Find));
        _tray.Show(now.Tip, session != null, now.Notice switch
        {
            null => TrayIcon.Dot.None,
            { IsCalm: true } => TrayIcon.Dot.Update,
            _ => TrayIcon.Dot.Attention,
        });
        if (IsVisible) _dashboard?.Show(now, session, _isLive);
    }

    private void ShowSessions()
    {
        _dashboard?.ShowSessions(_history.Entries.Where(SessionRowText.IsListed).Take(3).Select(e => new DashboardView.SessionRow(
            SessionRowText.Title(e), SessionRowText.Detail(e), SessionRowText.Best(e), SessionRowText.Status(e),
            SessionRowText.HasWebPage(e) ? Hub.SessionPage(e.SessionId) : null)).ToList());
    }

    /// <param name="title">Null for the main page.</param>
    private void ShowPage(System.Windows.Controls.UserControl page, string? title = null)
    {
        MainContent.Content = page;
        Scroller.ScrollToTop();
        PageTitle.Text = title ?? "Turn One Link";
        Logo.Visibility = title == null ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = title == null ? Visibility.Collapsed : Visibility.Visible;
        SettingsButton.Visibility = page == _dashboard ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowDashboard()
    {
        if (_dashboard == null) return;
        ShowPage(_dashboard);
        ShowNow();
    }

    private void ShowSettings()
    {
        var view = new SettingsView(_settings, _auth.CurrentSession?.DisplayName ?? "Driver");
        view.ConsoleModeChanged += isOn => _connection.F1ConsoleMode = isOn;
        view.ReportPressed += ShowReport;
        view.LogPressed += ShowLog;
        view.SignOutPressed += SignOut;
        ShowPage(view, "Settings");
    }

    private void ShowReport() => ShowPage(new ReportView(() => string.Join(Environment.NewLine,
        $"Sim: {_game ?? "none"} (source {_activeSourceName})",
        $"Last telemetry: {(_lastTickAt is { } t ? $"{(DateTime.UtcNow - t).TotalSeconds:0}s ago" : "never")}",
        $"Uploads: {_uploadHealth}, {_waitingLaps} laps waiting",
        $"Live streaming: {_settings.LiveStreaming}, connected: {_isLive}",
        $"F1 console mode: {_settings.F1ConsoleMode}, F1 UDP port: {F1Port()}")), "Report a problem");

    private void ShowLog()
    {
        if (_logWindow == null)
        {
            _logWindow = new LogWindow(_log);
            _logWindow.Closed += (_, _) => _logWindow = null;
            _logWindow.Show();
        }
        _logWindow.Activate();
    }

    private void OnNoticePressed(NoticeKey key)
    {
        switch (key)
        {
            case NoticeKey.SignIn:
                SignOut();
                OnPairRequested();
                break;
            case NoticeKey.Restart:
                ((App)System.Windows.Application.Current).Quit(restart: true);
                break;
            case NoticeKey.Download:
                Browser.Open(Hub.DownloadPage);
                break;
            case NoticeKey.Report:
                ShowReport();
                break;
        }
    }

    // ── Signing in and out ────────────────────────────────────────────────────

    private void OnSignedIn()
    {
        _loginView = null;
        _uploadHealth = UploadHealth.NotCheckedYet;
        if (_settings.PhoneInUse) _phone.Start();
        _dashboard = new DashboardView(_phone);
        _dashboard.NoticePressed += OnNoticePressed;
        ShowSessions();
        ShowDashboard();
        _connection.Start();
    }

    private void ShowLogin(string? error = null)
    {
        _connection.Stop();
        StopTelemetry();
        _phone.Stop();
        _game = null;
        _dashboard = null;

        _loginView = new LoginView();
        _loginView.LoginRequested += OnLoginRequested;
        _loginView.PairRequested += OnPairRequested;
        _loginView.PairCancelRequested += CancelPairing;
        _loginView.OpenBrowserRequested += () => { if (_pairingCode != null) Browser.Open(new Uri(_pairingCode.VerifyUrl)); };
        ShowPage(_loginView);
        if (!string.IsNullOrWhiteSpace(error)) _loginView.ShowError(error);
    }

    private void SignOut()
    {
        _sessionManager.OnSimDisconnected(); // end the open session while still authenticated
        _auth.Logout();
        ShowLogin();
    }

    private async void OnLoginRequested(string email, string password)
    {
        _loginView!.SetLoading(true);
        var (success, error) = await _auth.LoginAsync(email, password);
        _loginView?.SetLoading(false);
        if (!success)
        {
            _loginView?.ShowError(error ?? "Signing in didn’t work. Try again.");
            return;
        }
        OnSignedIn();
        _uploads.Kick();
    }

    /// <summary>Device pairing (HCR-006): a code here, approved in the browser.</summary>
    private async void OnPairRequested()
    {
        CancelPairing();
        _loginView!.SetPairingStarting(true);
        var (code, error) = await _auth.StartPairingAsync();
        if (code == null)
        {
            _loginView.SetPairingStarting(false);
            _loginView.ShowError(error ?? "Couldn’t start signing in. Try again.");
            return;
        }

        _pairingCode = code;
        var cts = _pairingCts = new CancellationTokenSource();
        _loginView.ShowPairingCode(code.UserCode);
        Browser.Open(new Uri(code.VerifyUrl));

        while (!cts.IsCancellationRequested)
        {
            try { await Task.Delay(code.Interval, cts.Token); }
            catch (TaskCanceledException) { return; }

            var status = await _auth.PollPairingAsync(code);
            if (cts.IsCancellationRequested) return;

            switch (status)
            {
                case PairingPollStatus.Approved:
                    _pairingCode = null;
                    OnSignedIn();
                    _uploads.Kick();
                    return;
                case PairingPollStatus.Expired:
                    _pairingCode = null;
                    _loginView.ShowPairingStart();
                    _loginView.ShowError("The code ran out. Press the button for a new one.");
                    return;
                case PairingPollStatus.Failed:
                    _pairingCode = null;
                    _loginView.ShowPairingStart();
                    _loginView.ShowError("Signing in didn’t work. Try again.");
                    return;
            }
        }
    }

    private void CancelPairing()
    {
        _pairingCts?.Cancel();
        _pairingCts = null;
        _pairingCode = null;
        _loginView?.ShowPairingStart();
    }

    // ── The sim ───────────────────────────────────────────────────────────────

    private void OnSimChanged(SimConnectionState state)
    {
        _game = state.Status == SimStatus.Connected ? state.GameName : null;
        _gameSince = DateTime.UtcNow;
        _lastTickAt = null;
        if (_game == null)
        {
            _sessionManager.OnSimDisconnected();
            StopTelemetry();
        }
        else if (!_telemetryActive && CreateSourceFor(_game, _log.Add, out var sourceName) is { } source)
        {
            StartTelemetry(source, sourceName);
        }
        ShowNow();
    }

    private int F1Port() =>
        (_telemetry as Services.F1.F1UdpTelemetrySource)?.Port
        ?? (int.TryParse(Environment.GetEnvironmentVariable("F1_UDP_PORT"), out var p) ? p : 20777);

    /// <summary>Resolves which telemetry source to use for a detected sim process name.
    /// Returns null for sims Turn One Link doesn't have telemetry support for yet.</summary>
    private static ITelemetrySource? CreateSourceFor(string? gameName, Action<string>? log, out string sourceName)
    {
        // "Assetto Corsa Competizione" and original "Assetto Corsa" (acs.exe) share the same shared-memory struct
        // family and one adapter class, but need distinct v2 `source` wire values
        // (docs/telemetry/backend_contract_v2.md §2: "acc" vs "ac").
        switch (gameName)
        {
            case "Assetto Corsa Competizione":
                sourceName = "ACC";
                return new AccTelemetrySourceAdapter("acc");
            case "acs":
                sourceName = "AC";
                return new AccTelemetrySourceAdapter("ac");
            case "iRacing":
                sourceName = "iRacing";
                return new IRacingTelemetryService();
            // EA F1 25 broadcasts telemetry over UDP; the format (2025, or 2026 with the Season Pack) is resolved
            // from the packet header's packetFormat once the first packet arrives (Services/F1/F1UdpTelemetrySource.cs).
            case "F1 25" or ConnectionService.F1ConsoleGameName:
                sourceName = "F1";
                return new Services.F1.F1UdpTelemetrySource(log);
            default:
                sourceName = "ACC";
                return null; // detected so the window can say so, but not recorded
        }
    }

    private void StartTelemetry(ITelemetrySource source, string sourceName)
    {
        if (_telemetryActive) return;
        _telemetryActive = true;
        _telemetry = source;
        _activeSourceName = sourceName;
        T1TelemetryMapper.Reset(); // the last sim's values must not show for this one

        _streaming?.Dispose();
        var streaming = _streaming = new TelemetryStreamingService(_auth.ApiBaseUrl, _auth, m => _log.Add($"[LIVE] {m}"));
        streaming.ConnectionStateChanged += s => Dispatcher.InvokeAsync(() =>
            _isLive = streaming == _streaming && s == TelemetryConnectionState.Connected);

        WireSessionManager(streaming, source);
        WireTelemetryEvents(streaming, source);

        // Live streaming is opt-in (LF-14); recording and upload run either way. A stopped streaming
        // service drops whatever is handed to it, so the wiring above stays the same.
        _ = _settings.LiveStreaming ? streaming.StartAsync() : streaming.StopAsync();
        source.Start();
    }

    private void StopTelemetry()
    {
        if (!_telemetryActive) return;
        _telemetryActive = false;
        _isLive = false;

        _telemetry?.Stop();
        _telemetry?.Dispose();
        _telemetry = null;
        _ = _streaming?.StopAsync();
    }

    private void WireSessionManager(TelemetryStreamingService streaming, ITelemetrySource telemetry)
    {
        // Detach any prior subscriptions defensively
        _sessionManager.SessionStarted       -= OnSessionStarted;
        _sessionManager.SessionEnded         -= OnSessionEnded;
        _sessionManager.SessionPaused        -= OnSessionPaused;
        _sessionManager.SessionResumed       -= OnSessionResumed;
        _sessionManager.StaticRefreshRequested -= OnStaticRefreshRequested;
        _sessionManager.SessionInfoReadyV2   -= OnSessionInfoReadyV2;

        _sessionManager.SessionStarted       += OnSessionStarted;
        _sessionManager.SessionEnded         += OnSessionEnded;
        _sessionManager.SessionPaused        += OnSessionPaused;
        _sessionManager.SessionResumed       += OnSessionResumed;
        _sessionManager.StaticRefreshRequested += OnStaticRefreshRequested;
        _sessionManager.SessionInfoReadyV2   += OnSessionInfoReadyV2;

        void OnSessionStarted(SessionInfo info)
        {
            _history.Started(info.SessionId, _activeSourceName, info.Track, info.CarModel);
            _current.Started(info.SessionId, _activeSourceName, info.Track, info.CarModel);
            _deltaEngine.Reset();
            _fuelManager.Reset();
            _sessionLogger.OnSessionStarted(info);
            _recorder.OnSessionStarted(info.SessionId);
            _uploads.Kick(); // finds out now, not after the first lap, that the sign-in or the connection is gone
            streaming.SetActiveSession(info.SessionId);
            // v1 session_start (ACC-shaped) only goes out under PROTOCOL_V1; the v2 shape is
            // emitted separately from SessionInfoReadyV2 once the richer T1SessionInfo arrives.
            if (TelemetryEnv.ProtocolV1Enabled) streaming.EmitSessionStart(info);
            _log.Add($"[SESSION] Start {info.SessionType} on {info.Track} ({info.CarModel})");
        }
        void OnSessionEnded(SessionEndInfo info)
        {
            _current.Ended();
            _history.Ended(info.SessionId);
            _deltaEngine.Reset();
            _fuelManager.Reset();
            _sessionLogger.OnSessionEnded(info);
            _recorder.OnSessionEnded(info.SessionId, info.EndedAt, info.CompletedLaps, info.BestLapMs);
            if (TelemetryEnv.ProtocolV1Enabled)
                streaming.EmitSessionEnd(info);
            else
                streaming.EmitSessionEndV2(info.SessionId, info.EndedAt, info.CompletedLaps, info.BestLapMs);
            streaming.SetActiveSession(null);
            _log.Add($"[SESSION] End — laps:{info.CompletedLaps} best:{info.BestLapMs}ms");
        }
        void OnSessionPaused(string id)
        {
            _current.Paused(true);
            if (TelemetryEnv.ProtocolV1Enabled)
            {
                streaming.EmitSessionPause(id);
                streaming.SetStreamingFilters(physicsEnabled: false, graphicsEnabled: true);
            }
            else
            {
                streaming.EmitSessionPauseV2(id);
                streaming.SetTickStreamingEnabled(false);
            }
            _log.Add("[SESSION] Paused");
        }
        void OnSessionResumed(string id)
        {
            _current.Paused(false);
            if (TelemetryEnv.ProtocolV1Enabled)
            {
                streaming.EmitSessionResume(id);
                streaming.SetStreamingFilters(physicsEnabled: true, graphicsEnabled: true);
            }
            else
            {
                streaming.EmitSessionResumeV2(id);
                streaming.SetTickStreamingEnabled(true);
            }
            _log.Add("[SESSION] Resumed");
        }
        void OnStaticRefreshRequested() => telemetry.RequestStaticRefresh();
        void OnSessionInfoReadyV2(T1SessionInfo info)
        {
            _current.TrackLength(info.TrackLengthM);
            if (TelemetryEnv.ProtocolV1Enabled) return;
            streaming.OnSessionInfo(info);
            _recorder.OnSessionInfo(info);
            _log.Add($"[SESSION] v2 info: {info.Source} {info.TrackId} ({info.CarId}) {info.SessionType}");
        }
    }

    private void WireTelemetryEvents(TelemetryStreamingService streaming, ITelemetrySource telemetry)
    {
        telemetry.OnError           += Telemetry_OnError;

        // Session manager runs first so sessionId is current before frames are enqueued.
        telemetry.GraphicsUpdated     += _sessionManager.OnGraphics;
        telemetry.StaticInfoUpdated   += _sessionManager.OnStatic;
        telemetry.SessionInfoUpdated  += _sessionManager.OnSessionInfoV2;

        // Cloud protocol v2 (docs/telemetry/backend_contract_v2.md): every source's
        // tick/lap_complete stream to the backend the same way, sim-neutral.
        telemetry.TickUpdated    += streaming.OnTick;
        telemetry.LapCompleted   += streaming.OnLapComplete;
        telemetry.TickUpdated    += _recorder.OnTick;
        telemetry.TickUpdated    += _current.Tick;
        telemetry.TickUpdated    += _ => _lastTickAt = DateTime.UtcNow;
        telemetry.LapCompleted   += lap =>
        {
            _current.LapCompleted(lap.Lap, lap.LapTimeMs, lap.Valid == true);
            if (_sessionManager.ActiveSessionId is { } id) _history.LapCompleted(id, lap.Lap, lap.LapTimeMs, lap.Valid == true);
        };
        telemetry.LapCompleted   += _recorder.OnLapComplete;

        // Legacy v1 cloud stream speaks ACC's raw shared-memory struct shape (see
        // docs/telemetry/backend_contract.md). Only wired when PROTOCOL_V1=true; v2 is the
        // default for every source, ACC/AC included.
        if (TelemetryEnv.ProtocolV1Enabled && telemetry is AccTelemetrySourceAdapter accAdapter)
        {
            accAdapter.Inner.PhysicsUpdated    += streaming.OnPhysicsUpdated;
            accAdapter.Inner.GraphicsUpdated   += streaming.OnGraphicsUpdated;
            accAdapter.Inner.StaticInfoUpdated += streaming.OnStaticUpdated;
        }

        // ── T1 Protocol: update mapper + broadcast to local clients ──────────
        telemetry.PhysicsUpdated += p =>
        {
            _fuelManager.OnPhysics(p.Fuel);
            T1TelemetryMapper.UpdatePhysics(p);
            BroadcastT1Frame();
            _sessionLogger.OnPhysics(p);

            LogSample($"[PHYSICS] Spd:{p.SpeedKmh:F1} | RPM:{p.Rpm} | Gear:{p.Gear} | Gas:{p.Gas:F2} | Brake:{p.Brake:F2}");
        };

        telemetry.GraphicsUpdated += g =>
        {
            // SessionManager.OnGraphics is subscribed first, so Phase is current here.
            _deltaEngine.OnGraphics(g, _sessionManager.Phase);
            _fuelManager.OnGraphics(g, _sessionManager.Phase);
            T1TelemetryMapper.UpdateProMetrics(_deltaEngine.GetSnapshot(), _fuelManager.GetSnapshot());
            T1TelemetryMapper.UpdateGraphics(g);
            BroadcastT1Frame();
            _sessionLogger.OnGraphics(g, _deltaEngine.GetSnapshot(), _fuelManager.GetSnapshot());

            LogSample($"[GRAPHICS] Lap:{g.CompletedLaps} | Pos:{g.Position} | Status:{g.Status} | Time:{g.CurrentTimeText}");
        };

        telemetry.StaticInfoUpdated += s =>
        {
            T1TelemetryMapper.UpdateStatic(s);
            _log.Add($"[STATIC] Track:{s.Track} | Car:{s.CarModel} | Driver:{s.PlayerName} {s.PlayerSurname}");
        };
    }

    /// <summary>What the sim is sending, four times a second. For developers only: it would bury everything else.</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private void LogSample(string line)
    {
#if DEBUG
        if (DateTime.UtcNow - _lastSample < TimeSpan.FromMilliseconds(250)) return;
        _lastSample = DateTime.UtcNow;
        _log.Add(line);
#endif
    }

    private void BroadcastT1Frame() => _phone.Broadcast(() =>
        T1TelemetryMapper.BuildFrame(_sessionManager.ActiveSessionId, _activeSourceName) is { } frame ? T1TelemetryMapper.Serialize(frame) : null);

    private void Telemetry_OnError(Exception ex) =>
        _log.Add($"[SIM] {ex.Message}{(ex.InnerException is { } inner ? $" ({inner.Message})" : "")}");

    // ── The window itself ─────────────────────────────────────────────────────

    /// <summary>It grows downwards; near the bottom of the screen it moves up instead.</summary>
    private void KeepOnScreen()
    {
        var area = SystemParameters.WorkArea;
        // On another monitor these numbers mean nothing.
        if (Left < area.Left || Left > area.Right || Top < area.Top || Top > area.Bottom) return;
        if (Top + ActualHeight > area.Bottom) Top = Math.Max(area.Top, area.Bottom - ActualHeight);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ShowSettings();

    private void BackButton_Click(object sender, RoutedEventArgs e) => ShowDashboard();

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == System.Windows.Input.Key.Escape && BackButton.Visibility == Visibility.Visible) ShowDashboard();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        ShowNow();
    }
}
