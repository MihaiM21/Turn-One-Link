using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Turn_One_Link.Services.Upload;

public enum UploadState { Waiting, Uploading, Uploaded, Failed, NotAccepted }

/// <summary>Whether laps get to the Hub. Anything but <see cref="Ok"/> means they are waiting on this PC.</summary>
public enum UploadHealth { NotCheckedYet, Ok, Waiting, SignInNeeded, UpdateNeeded }

/// <summary>Where a session's laps are: on the Hub, still in the outbox, or refused by the Hub and kept aside.</summary>
public sealed record UploadProgress(string SessionId, UploadState State, int Sent, int Waiting, int Refused)
{
    public string ShortId => SessionId.Length > 8 ? SessionId[..8] : SessionId;
}

/// <summary>
/// Sends the outbox to the Hub (HCR-007, LF-12): each lap file as soon as it lands, then the session's
/// <c>end.json</c>. Survives restarts (the outbox is on disk), retries with back-off while offline,
/// and treats every response deliberately:
/// 2xx → done · 400/409/413/422 → refused (kept in <c>refused</c> next to the outbox, never sent again) ·
/// 401 → renew the token, or wait for sign-in · 426 → wait for the update · no answer or a Hub in trouble →
/// try everything later · any other error → try this lap later, after the ones that do get through.
/// </summary>
public sealed class UploadQueue : IDisposable
{
    private static readonly TimeSpan MinBackoff = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    /// <summary>Errors in a row, in a session or over sessions, after which a pass leaves the rest for later.</summary>
    private const int GiveUpAfter = 3;

    /// <summary>Sessions whose refused laps are kept.</summary>
    private const int MaxRefusedSessions = 10;

    private readonly string _outboxDir;
    private readonly string _refusedDir;
    // Sessions and laps the Hub had an error with. They go last, so they never hold up the others.
    private readonly HashSet<string> _troubled = new();
    private readonly AuthService _auth;
    private readonly HttpClient _http;
    private readonly Func<bool> _uploadsAllowed;
    private readonly Action<string>? _log;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;
    private TimeSpan _backoff = MinBackoff;

    /// <summary>Whenever a session's upload state changes.</summary>
    public event Action<UploadProgress>? SessionStateChanged;

    /// <summary>The Hub's answer to a lap: session id, lap number, and whether it took it.</summary>
    public event Action<string, int, bool>? LapAnswered;

    /// <summary>After every pass over the outbox, also when nothing changed.</summary>
    public event Action<UploadHealth>? HealthChecked;

    public UploadQueue(string outboxDir, AuthService auth, Func<bool>? uploadsAllowed = null,
        Action<string>? log = null, HttpMessageHandler? handler = null)
    {
        _outboxDir = outboxDir;
        _refusedDir = RefusedDir(outboxDir);
        _auth = auth;
        _uploadsAllowed = uploadsAllowed ?? (() => true);
        _log = log;
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    /// <summary>Where refused laps are kept for a problem report.</summary>
    public static string RefusedDir(string outboxDir) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outboxDir))!, "refused");

    public void Start() => _loop ??= Task.Run(() => LoopAsync(_cts.Token));

    /// <summary>Something new is in the outbox (or sign-in changed): upload now rather than at the next retry.</summary>
    public void Kick()
    {
        _backoff = MinBackoff;
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    private async Task LoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            bool idle;
            try
            {
                idle = await DrainOnceAsync(token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                _log?.Invoke($"[UPLOAD] {ex.Message}");
                idle = false;
            }

            if (!idle) _backoff = TimeSpan.FromSeconds(Math.Min(_backoff.TotalSeconds * 2, MaxBackoff.TotalSeconds));
            try { await _wake.WaitAsync(idle ? Timeout.InfiniteTimeSpan : _backoff, token); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One pass over the outbox. True when there is nothing left to try by itself.</summary>
    public Task<bool> DrainOnceAsync(CancellationToken token = default) => DrainOnceAsync(tokenIsNew: false, token);

    private async Task<bool> DrainOnceAsync(bool tokenIsNew, CancellationToken token)
    {
        if (!_auth.IsAuthenticated) return true; // resumes on Kick after sign-in
        if (!_uploadsAllowed()) return Report(UploadHealth.UpdateNeeded, done: true); // keep the files until then
        switch (await _auth.EnsureFreshTokenAsync())
        {
            case TokenState.SignInNeeded: return Report(UploadHealth.SignInNeeded, done: true);
            case TokenState.Unreachable: return Report(UploadHealth.Waiting, done: false);
        }
        if (!Directory.Exists(_outboxDir)) return Report(UploadHealth.Ok, done: true);

        var allDone = true;
        var errorsInARow = 0;
        var sessions = Directory.GetDirectories(_outboxDir)
            .OrderBy(d => _troubled.Contains(d)).ThenBy(Directory.GetCreationTimeUtc).ToList();
        foreach (var dir in sessions)
        {
            token.ThrowIfCancellationRequested();
            DrainResult result;
            try
            {
                result = await DrainSessionAsync(dir, token);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // A file that can't be read is this session's problem only.
                _log?.Invoke($"[UPLOAD] Session {Short(dir)}: {ex.Message}");
                result = DrainResult.Trouble;
            }

            switch (result)
            {
                case DrainResult.Offline: return Report(UploadHealth.Waiting, done: false);
                case DrainResult.UpdateNeeded: return Report(UploadHealth.UpdateNeeded, done: false);
                case DrainResult.TokenRefused:
                    if (tokenIsNew) return Report(UploadHealth.Waiting, done: false);
                    _auth.RejectAccessToken(); // starting again renews it, or finds out that it can't
                    return await DrainOnceAsync(tokenIsNew: true, token);
                case DrainResult.Trouble:
                    _troubled.Add(dir);
                    allDone = false;
                    if (++errorsInARow == GiveUpAfter) return Report(UploadHealth.Waiting, done: false);
                    break;
                default:
                    _troubled.Remove(dir);
                    errorsInARow = 0;
                    if (result == DrainResult.Pending) allDone = false;
                    break;
            }
        }
        return Report(UploadHealth.Ok, allDone);
    }

    private bool Report(UploadHealth health, bool done)
    {
        HealthChecked?.Invoke(health);
        return done;
    }

    private enum DrainResult { Done, Pending, Trouble, Offline, TokenRefused, UpdateNeeded }

    /// <summary>What an answer that isn't a success means for whatever was sent. Null: refused for good.</summary>
    private static DrainResult? Meaning(int status) => status switch
    {
        400 or 409 or 413 or 422 => null,
        401 => DrainResult.TokenRefused,
        426 => DrainResult.UpdateNeeded,
        0 or 408 or 429 or 502 or 503 or 504 => DrainResult.Offline,
        _ => DrainResult.Trouble,
    };

    private async Task<DrainResult> DrainSessionAsync(string dir, CancellationToken token)
    {
        var sessionId = Path.GetFileName(dir);
        var sentDir = Path.Combine(dir, "sent");
        var refusedDir = Path.Combine(_refusedDir, sessionId);
        var laps = Directory.GetFiles(dir, "lap-*.ndjson").OrderBy(_troubled.Contains).ThenBy(f => f).ToList();
        var waiting = laps.Count;

        if (laps.Count > 0) Tell(UploadState.Uploading);

        var errorsInARow = 0;
        foreach (var lapFile in laps)
        {
            var status = await PostLapAsync(lapFile, token);
            if (status is >= 200 and < 300)
            {
                MoveInto(lapFile, sentDir);
                LapAnswered?.Invoke(sessionId, LapNumber(lapFile), true);
            }
            else if (Meaning(status) is not { } problem)
            {
                MoveInto(lapFile, refusedDir);
                ForgetOldestRefused();
                LapAnswered?.Invoke(sessionId, LapNumber(lapFile), false);
                _log?.Invoke($"[UPLOAD] {Path.GetFileName(lapFile)} of session {Short(dir)} was refused ({status}). It is kept in {refusedDir}.");
            }
            else if (problem == DrainResult.Trouble)
            {
                _troubled.Add(lapFile);
                if (++errorsInARow == GiveUpAfter) break;
                continue;
            }
            else
            {
                Tell(problem == DrainResult.Offline ? UploadState.Failed : UploadState.Waiting);
                return problem;
            }
            _troubled.Remove(lapFile);
            errorsInARow = 0;
            waiting--;
        }

        if (waiting > 0)
        {
            Tell(UploadState.Failed);
            return DrainResult.Trouble;
        }

        var endFile = Path.Combine(dir, "end.json");
        if (!File.Exists(endFile))
        {
            if (laps.Count > 0) Tell(UploadState.Waiting);
            return DrainResult.Done; // session still running; more laps will come
        }

        var (endStatus, missing) = await PostEndAsync(sessionId, endFile, sentDir, token);
        if (endStatus is >= 200 and < 300)
        {
            // Laps the server reports missing go back into the outbox for the next pass.
            var requeued = 0;
            foreach (var lap in missing)
            {
                var name = $"lap-{lap:D4}.ndjson";
                var inSent = Path.Combine(sentDir, name);
                if (File.Exists(inSent)) { File.Move(inSent, Path.Combine(dir, name), overwrite: true); requeued++; }
            }
            if (requeued > 0) return DrainResult.Pending;

            return Finish(Count(sentDir) > 0 || Count(refusedDir) == 0 ? UploadState.Uploaded : UploadState.NotAccepted);
        }
        if (endStatus == 404 || Meaning(endStatus) is null)
        {
            // The Hub doesn't have this session: nothing of it was accepted, it was deleted there, or it is
            // another account's. A session without laps is one of these too.
            _log?.Invoke($"[UPLOAD] Session {Short(dir)} isn't on Turn One ({endStatus}).");
            return Finish(UploadState.NotAccepted);
        }

        var trouble = Meaning(endStatus)!.Value;
        if (trouble is DrainResult.Offline or DrainResult.Trouble) Tell(UploadState.Failed);
        return trouble;

        void Tell(UploadState state) =>
            SessionStateChanged?.Invoke(new(sessionId, state, Count(sentDir), waiting, Count(refusedDir)));

        DrainResult Finish(UploadState state)
        {
            Tell(state);
            try { Directory.Delete(dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return DrainResult.Done;
        }
    }

    /// <summary>Laps of every session that are still to be sent.</summary>
    public int CountWaitingLaps()
    {
        try { return Directory.Exists(_outboxDir) ? Directory.GetDirectories(_outboxDir).Sum(Count) : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static int LapNumber(string file) =>
        int.TryParse(Path.GetFileNameWithoutExtension(file).Split('-')[^1], out var n) ? n : 0;

    private static int Count(string dir) => Directory.Exists(dir) ? Directory.GetFiles(dir, "lap-*.ndjson").Length : 0;

    private static string Short(string dir) => Path.GetFileName(dir) is { Length: > 8 } id ? id[..8] : Path.GetFileName(dir);

    private void ForgetOldestRefused()
    {
        foreach (var old in Directory.GetDirectories(_refusedDir).OrderByDescending(Directory.GetLastWriteTimeUtc).Skip(MaxRefusedSessions))
        {
            try { Directory.Delete(old, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<int> PostLapAsync(string path, CancellationToken token)
    {
        var body = await File.ReadAllBytesAsync(path, token);
        var hash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        var lapNumber = LapNumber(path);
        var sessionId = Path.GetFileName(Path.GetDirectoryName(path)!);

        using var compressed = new MemoryStream();
        await using (var br = new BrotliStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            await br.WriteAsync(body, token);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_auth.ApiBaseUrl}/simracing/uploads/laps")
        {
            Content = new ByteArrayContent(compressed.ToArray()),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-ndjson");
        request.Content.Headers.ContentEncoding.Add("br");
        request.Headers.Add("Idempotency-Key", $"{sessionId}:{lapNumber}:{hash}");
        request.Headers.Add("X-Client-Version", AppInfo.Version);
        return await SendAsync(request, token);
    }

    private async Task<(int Status, List<int> Missing)> PostEndAsync(string sessionId, string endFile, string sentDir, CancellationToken token)
    {
        using var end = JsonDocument.Parse(await File.ReadAllTextAsync(endFile, token));
        var laps = Directory.Exists(sentDir)
            ? Directory.GetFiles(sentDir, "lap-*.ndjson")
                .Select(LapNumber)
                .Where(n => n > 0).Select(n => new { lapNumber = n }).ToList<object>()
            : new List<object>();

        var payload = JsonSerializer.Serialize(new { end = end.RootElement.GetProperty("end"), laps });
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_auth.ApiBaseUrl}/simracing/uploads/sessions/{sessionId}/end")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };

        var missing = new List<int>();
        var status = await SendAsync(request, token, async response =>
        {
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token), cancellationToken: token);
            if (json.RootElement.TryGetProperty("missing", out var m) && m.ValueKind == JsonValueKind.Array)
                missing.AddRange(m.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Number).Select(e => e.GetInt32()));
        });
        return (status, missing);
    }

    private async Task<int> SendAsync(HttpRequestMessage request, CancellationToken token, Func<HttpResponseMessage, Task>? onSuccess = null)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _auth.AccessToken);
        try
        {
            using var response = await _http.SendAsync(request, token);
            if (response.IsSuccessStatusCode && onSuccess != null) await onSuccess(response);
            return (int)response.StatusCode;
        }
        catch (HttpRequestException) { return 0; }
        catch (TaskCanceledException) when (!token.IsCancellationRequested) { return 0; } // timeout
    }

    private static void MoveInto(string file, string dir)
    {
        Directory.CreateDirectory(dir);
        File.Move(file, Path.Combine(dir, Path.GetFileName(file)), overwrite: true);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _http.Dispose();
    }
}
