using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Turn_One_Link.Services;
using Turn_One_Link.Services.Telemetry;
using Turn_One_Link.Services.Upload;
using Xunit;

namespace Turn_One_Link.Tests.Upload;

/// <summary>LF-11 / LF-12: laps written to the outbox in the HCR-007 format and uploaded reliably.</summary>
public sealed class LocalFirstUploadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "t1-outbox-tests", Guid.NewGuid().ToString("N"));
    private string _outbox => Path.Combine(_root, "outbox");
    private const string SessionId = "0123456789abcdef0123456789abcdef";

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static T1SessionInfo Info() => new(
        Source: "acc", SimVersion: null, TrackId: "spa", TrackName: "Spa", TrackLengthM: 7004, SectorCount: 3,
        SectorBoundariesM: null, CarId: "ferrari_296_gt3", CarName: "Ferrari 296 GT3", CarClass: null,
        SessionType: T1SessionType.Practice, SessionTypeRaw: "AC_PRACTICE", Driver: "Test Driver", TickRateHz: 20);

    private static T1TickFrame Tick(int lap, int lapTimeMs) => new(
        Lap: lap, LapTimeMs: lapTimeMs, LapDistM: lapTimeMs / 20f, Sector: 0, Speed: 200, Rpm: 7000, Gear: 4,
        Throttle: 1, Brake: 0, Clutch: 0, Steer: 0, SteerDeg: null, GLat: 0, GLong: 0, GVert: 0,
        PosX: null, PosY: null, PosZ: null, Heading: 0, Valid: true, Pit: 0, DriverStatus: null, Fuel: 50,
        Tc: null, Abs: null, BrakeBias: null, Drs: null, Ers: null, ErsMode: null, TyreCompound: null, TyreAgeLaps: null,
        TyreTemp: null, TyrePress: null, TyreWear: null, BrakeTemp: null, Slip: null, Frame: lapTimeMs);

    private static T1LapComplete Complete(int lap) => new(
        Lap: lap, LapTimeMs: 139_512, SectorsMs: new[] { 42_000, 51_000, 46_512 }, Valid: true, Pit: false,
        LapDistM: 7004, FuelUsedL: 2.1f, TyreCompound: null);

    private LapRecorder RecordLap(int lap)
    {
        var recorder = new LapRecorder(_outbox);
        recorder.OnSessionStarted(SessionId);
        recorder.OnSessionInfo(Info());
        for (int t = 0; t < 30; t++) recorder.OnTick(Tick(lap - 1, 130_000 + t * 50));
        for (int t = 0; t < 30; t++) recorder.OnTick(Tick(lap, t * 50));
        recorder.OnTick(Tick(lap + 1, 10));
        recorder.OnLapComplete(Complete(lap));
        return recorder;
    }

    [Fact]
    public void Recorder_Writes_The_Lap_In_The_Upload_Format()
    {
        RecordLap(3);

        var file = Path.Combine(_outbox, SessionId, "lap-0003.ndjson");
        File.Exists(file).Should().BeTrue();
        var frames = File.ReadAllLines(file).Select(l => JsonDocument.Parse(l).RootElement).ToList();

        frames.First().GetProperty("type").GetString().Should().Be("session_start");
        frames.Last().GetProperty("type").GetString().Should().Be("lap_complete");
        frames.Should().OnlyContain(f => f.GetProperty("v").GetInt32() == 2 && f.GetProperty("sessionId").GetString() == SessionId);
        frames.Count(f => f.GetProperty("type").GetString() == "tick" && f.GetProperty("data").GetProperty("lap").GetInt32() == 3)
            .Should().Be(30);
        frames.First().GetProperty("data").GetProperty("trackId").GetString().Should().Be("spa");
    }

    [Fact]
    public void Recorder_Writes_Each_Lap_Once_And_The_Session_End()
    {
        var recorder = RecordLap(3);
        recorder.OnLapComplete(Complete(3));
        recorder.OnSessionEnded(SessionId, DateTimeOffset.UtcNow, 3, 139_512);

        Directory.GetFiles(Path.Combine(_outbox, SessionId)).Select(Path.GetFileName)
            .Should().BeEquivalentTo("lap-0003.ndjson", "end.json");
    }

    // ── Queue ────────────────────────────────────────────────────────────────

    private sealed class FakeHub : HttpMessageHandler
    {
        public Func<HttpRequestMessage, byte[], HttpResponseMessage> Respond { get; set; } = (_, _) => new(HttpStatusCode.Accepted);
        public List<(string Path, string? Key, byte[] Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var raw = request.Content == null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(ct);
            if (request.Content?.Headers.ContentEncoding.Contains("br") == true)
            {
                using var br = new BrotliStream(new MemoryStream(raw), CompressionMode.Decompress);
                using var ms = new MemoryStream();
                await br.CopyToAsync(ms, ct);
                raw = ms.ToArray();
            }
            request.Headers.TryGetValues("Idempotency-Key", out var keys);
            Requests.Add((request.RequestUri!.AbsolutePath, keys?.FirstOrDefault(), raw));
            return Respond(request, raw);
        }
    }

    private static async Task<AuthService> SignedInAuthAsync(PairingServer? server = null)
    {
        server ??= new PairingServer();
        var auth = new AuthService("https://api.test/api", server) { SaveState = _ => Task.CompletedTask, ClearState = () => { } };
        var code = new PairingCode("dev", "K7QF-2M9D", "https://x", TimeSpan.FromSeconds(5), DateTimeOffset.UtcNow.AddMinutes(5));
        (await auth.PollPairingAsync(code)).Should().Be(PairingPollStatus.Approved);
        return auth;
    }

    private sealed class PairingServer : HttpMessageHandler
    {
        /// <summary>What a renewal answers; null is no connection.</summary>
        public HttpStatusCode? Renewal { get; set; } = HttpStatusCode.OK;
        public int Renewals { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var status = HttpStatusCode.OK;
            if (path.EndsWith("/refresh"))
            {
                Renewals++;
                status = Renewal ?? throw new HttpRequestException("offline");
            }
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(path.EndsWith("/poll") || path.EndsWith("/refresh")
                    ? $"{{\"accessToken\":\"a{Renewals}\",\"deviceToken\":\"d\",\"accessTokenExpiresAt\":\"{DateTimeOffset.UtcNow.AddMinutes(15):O}\"}}"
                    : "{\"username\":\"driver\"}", Encoding.UTF8, "application/json"),
            });
        }
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string json = "{\"missing\":[]}") =>
        new(status) { Content = new StringContent(json) };

    /// <summary>Puts a session with these laps in the outbox, as if it had been driven.</summary>
    private void Drive(string sessionId, bool ended, params int[] laps)
    {
        var dir = Path.Combine(_outbox, sessionId);
        Directory.CreateDirectory(dir);
        foreach (var lap in laps) File.WriteAllText(Path.Combine(dir, $"lap-{lap:D4}.ndjson"), $"{sessionId} {lap}");
        if (ended) File.WriteAllText(Path.Combine(dir, "end.json"), "{\"end\":{\"endedAt\":1,\"lapsCompleted\":1,\"bestLapMs\":1}}");
    }

    private static (List<UploadProgress> Progress, List<UploadHealth> Health) Watch(UploadQueue queue)
    {
        var progress = new List<UploadProgress>();
        var health = new List<UploadHealth>();
        queue.SessionStateChanged += progress.Add;
        queue.HealthChecked += health.Add;
        return (progress, health);
    }

    [Fact]
    public async Task Queue_Uploads_Laps_Then_Closes_The_Session_And_Clears_The_Outbox()
    {
        var recorder = RecordLap(3);
        recorder.OnSessionEnded(SessionId, DateTimeOffset.UtcNow, 3, 139_512);
        var hub = new FakeHub();
        hub.Respond = (r, _) => r.RequestUri!.AbsolutePath.EndsWith("/end")
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"missing\":[]}") }
            : new HttpResponseMessage(HttpStatusCode.Accepted);
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);

        (await queue.DrainOnceAsync()).Should().BeTrue();

        hub.Requests.Select(r => r.Path).Should().Equal(
            "/api/simracing/uploads/laps", $"/api/simracing/uploads/sessions/{SessionId}/end");
        hub.Requests[0].Key.Should().StartWith($"{SessionId}:3:");
        Encoding.UTF8.GetString(hub.Requests[0].Body).Should().Contain("\"lap_complete\"");
        Encoding.UTF8.GetString(hub.Requests[1].Body).Should().Contain("\"lapNumber\":3");
        Directory.Exists(Path.Combine(_outbox, SessionId)).Should().BeFalse();
    }

    [Fact]
    public async Task Offline_Keeps_The_Lap_For_Later()
    {
        RecordLap(3);
        var hub = new FakeHub { Respond = (_, _) => throw new HttpRequestException("offline") };
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);

        (await queue.DrainOnceAsync()).Should().BeFalse();

        File.Exists(Path.Combine(_outbox, SessionId, "lap-0003.ndjson")).Should().BeTrue();
    }

    [Fact]
    public async Task Refused_Lap_Is_Set_Aside_And_Not_Retried()
    {
        RecordLap(3);
        var hub = new FakeHub { Respond = (_, _) => new HttpResponseMessage(HttpStatusCode.Conflict) };
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);

        await queue.DrainOnceAsync();
        await queue.DrainOnceAsync();

        hub.Requests.Should().ContainSingle();
        File.Exists(Path.Combine(_root, "refused", SessionId, "lap-0003.ndjson")).Should().BeTrue();
    }

    [Fact]
    public async Task A_Refused_Lap_Is_Kept_And_The_Session_Says_So()
    {
        Drive(SessionId, ended: true, 1, 2);
        var hub = new FakeHub { Respond = (_, body) => Answer(Encoding.UTF8.GetString(body).EndsWith(" 1") ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.OK) };
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);
        var (progress, _) = Watch(queue);

        (await queue.DrainOnceAsync()).Should().BeTrue();

        progress.Last().Should().Be(new UploadProgress(SessionId, UploadState.Uploaded, Sent: 1, Waiting: 0, Refused: 1));
        File.ReadAllText(Path.Combine(_root, "refused", SessionId, "lap-0001.ndjson")).Should().Be($"{SessionId} 1");
        Directory.Exists(Path.Combine(_outbox, SessionId)).Should().BeFalse();
    }

    [Fact]
    public async Task A_Session_The_Hub_Took_Nothing_Of_Is_Not_Called_Uploaded()
    {
        Drive(SessionId, ended: true, 1);
        var hub = new FakeHub { Respond = (r, _) => Answer(r.RequestUri!.AbsolutePath.EndsWith("/end") ? HttpStatusCode.NotFound : HttpStatusCode.UnprocessableEntity) };
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);
        var (progress, _) = Watch(queue);

        (await queue.DrainOnceAsync()).Should().BeTrue();

        progress.Last().State.Should().Be(UploadState.NotAccepted);
        progress.Last().Refused.Should().Be(1);
    }

    [Fact]
    public async Task Only_The_Newest_Refused_Sessions_Are_Kept()
    {
        for (var i = 0; i < 12; i++)
        {
            var old = Directory.CreateDirectory(Path.Combine(_root, "refused", $"old-{i:D2}"));
            File.WriteAllText(Path.Combine(old.FullName, "lap-0001.ndjson"), "");
            Directory.SetLastWriteTimeUtc(old.FullName, DateTime.UtcNow.AddDays(-1 - i));
        }
        Drive(SessionId, ended: false, 1);
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: new FakeHub { Respond = (_, _) => Answer(HttpStatusCode.BadRequest) });

        await queue.DrainOnceAsync();

        var kept = Directory.GetDirectories(Path.Combine(_root, "refused")).Select(Path.GetFileName).ToList();
        kept.Should().HaveCount(10).And.Contain(SessionId).And.Contain("old-08").And.NotContain("old-09");
    }

    // ── Nothing holds up the rest ────────────────────────────────────────────

    [Fact]
    public async Task A_Lap_The_Hub_Has_An_Error_With_Does_Not_Hold_Up_The_Others()
    {
        Drive("first", ended: true, 1, 2);
        await Task.Delay(30);
        Drive("second", ended: true, 1);
        var hub = new FakeHub { Respond = (_, body) => Answer(Encoding.UTF8.GetString(body) == "first 1" ? HttpStatusCode.InternalServerError : HttpStatusCode.OK) };
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);
        var (progress, health) = Watch(queue);

        (await queue.DrainOnceAsync()).Should().BeFalse("the lap is tried again later");

        progress.Last(p => p.SessionId == "first").Should().Be(new UploadProgress("first", UploadState.Failed, Sent: 1, Waiting: 1, Refused: 0));
        progress.Last(p => p.SessionId == "second").State.Should().Be(UploadState.Uploaded);
        health.Should().Equal(UploadHealth.Ok);
        File.Exists(Path.Combine(_outbox, "first", "lap-0001.ndjson")).Should().BeTrue();
        hub.Requests.Should().NotContain(r => r.Path.EndsWith("first/end"), "the session isn't complete yet");

        hub.Respond = (_, _) => Answer(HttpStatusCode.OK);
        (await queue.DrainOnceAsync()).Should().BeTrue();
        Directory.GetDirectories(_outbox).Should().BeEmpty();
    }

    [Fact]
    public async Task Even_Many_Laps_With_Errors_Only_Delay_The_Others_Once()
    {
        for (var i = 0; i < 4; i++) { Drive($"bad-{i}", ended: true, 1, 2, 3, 4, 5); await Task.Delay(20); }
        Drive("good", ended: true, 1);
        var hub = new FakeHub { Respond = (_, body) => Answer(Encoding.UTF8.GetString(body).StartsWith("bad") ? HttpStatusCode.InternalServerError : HttpStatusCode.OK) };
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);
        var (progress, health) = Watch(queue);

        await queue.DrainOnceAsync();
        hub.Requests.Should().HaveCount(9, "three laps of three sessions are enough to see that something is wrong");
        health.Should().Equal(UploadHealth.Waiting);

        await queue.DrainOnceAsync();
        progress.Should().Contain(p => p.SessionId == "good" && p.State == UploadState.Uploaded);
    }

    [Fact]
    public async Task A_Broken_File_Is_Only_Its_Own_Session_Problem()
    {
        Drive("first", ended: true);
        File.WriteAllText(Path.Combine(_outbox, "first", "end.json"), "not json");
        await Task.Delay(30);
        Drive("second", ended: true, 1);
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: new FakeHub { Respond = (_, _) => Answer(HttpStatusCode.OK) });
        var (progress, _) = Watch(queue);

        await queue.DrainOnceAsync();

        progress.Last().Should().Be(new UploadProgress("second", UploadState.Uploaded, 1, 0, 0));
    }

    // ── Signed in, or not ────────────────────────────────────────────────────

    [Fact]
    public async Task A_Sign_In_That_Ended_Is_Reported_And_The_Laps_Stay()
    {
        RecordLap(3);
        var server = new PairingServer();
        var auth = await SignedInAuthAsync(server);
        var hub = new FakeHub { Respond = (_, _) => Answer(HttpStatusCode.Unauthorized) };
        using var queue = new UploadQueue(_outbox, auth, handler: hub);
        var (_, health) = Watch(queue);
        server.Renewal = HttpStatusCode.Unauthorized; // removed on the website

        (await queue.DrainOnceAsync()).Should().BeTrue("the driver has to do something first");

        health.Should().Equal(UploadHealth.SignInNeeded);
        File.Exists(Path.Combine(_outbox, SessionId, "lap-0003.ndjson")).Should().BeTrue();
    }

    [Fact]
    public async Task A_Refused_Token_Is_Renewed_And_The_Lap_Sent()
    {
        RecordLap(3);
        var server = new PairingServer();
        var auth = await SignedInAuthAsync(server);
        var hub = new FakeHub { Respond = (r, _) => Answer(r.Headers.Authorization!.Parameter == "a1" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized) };
        using var queue = new UploadQueue(_outbox, auth, handler: hub);

        (await queue.DrainOnceAsync()).Should().BeTrue();

        File.Exists(Path.Combine(_outbox, SessionId, "sent", "lap-0003.ndjson")).Should().BeTrue();
    }

    [Fact]
    public async Task A_Hub_That_Refuses_Every_Token_Is_Not_Asked_Over_And_Over()
    {
        RecordLap(3);
        var hub = new FakeHub { Respond = (_, _) => Answer(HttpStatusCode.Unauthorized) };
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);
        var (_, health) = Watch(queue);

        (await queue.DrainOnceAsync()).Should().BeFalse();

        hub.Requests.Should().HaveCount(2);
        health.Should().Equal(UploadHealth.Waiting);
    }

    [Fact]
    public async Task Without_A_Connection_The_Queue_Keeps_Trying_Even_When_The_Token_Ran_Out()
    {
        RecordLap(3);
        var server = new PairingServer { Renewal = null };
        var auth = await SignedInAuthAsync(server);
        auth.RejectAccessToken();
        using var queue = new UploadQueue(_outbox, auth, handler: new FakeHub());
        var (_, health) = Watch(queue);

        (await queue.DrainOnceAsync()).Should().BeFalse();
        server.Renewal = HttpStatusCode.OK;
        (await queue.DrainOnceAsync()).Should().BeTrue();

        health.Should().Equal(UploadHealth.Waiting, UploadHealth.Ok);
    }

    // ── What the last run left open ──────────────────────────────────────────

    [Fact]
    public async Task A_Session_Cut_Short_Is_Ended_On_The_Next_Start()
    {
        RecordLap(3);
        var hub = new FakeHub { Respond = (_, _) => Answer(HttpStatusCode.OK) };
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);
        await queue.DrainOnceAsync(); // the lap went out, then the PC lost power
        var drivenAt = File.GetLastWriteTimeUtc(Path.Combine(_outbox, SessionId, "sent", "lap-0003.ndjson"));

        new LapRecorder(_outbox).EndLeftOpen([new SessionHistoryEntry { SessionId = SessionId, Laps = 3, BestLapMs = 139_512 }]);
        (await queue.DrainOnceAsync()).Should().BeTrue();

        hub.Requests.Last().Path.Should().Be($"/api/simracing/uploads/sessions/{SessionId}/end");
        var end = JsonDocument.Parse(hub.Requests.Last().Body).RootElement.GetProperty("end");
        end.GetProperty("lapsCompleted").GetInt32().Should().Be(3);
        end.GetProperty("bestLapMs").GetInt32().Should().Be(139_512);
        end.GetProperty("endedAt").GetInt64().Should().Be(new DateTimeOffset(drivenAt).ToUnixTimeMilliseconds());
        Directory.Exists(Path.Combine(_outbox, SessionId)).Should().BeFalse();
    }

    [Fact]
    public async Task Laps_The_Server_Reports_Missing_Are_Sent_Again()
    {
        var recorder = RecordLap(3);
        recorder.OnSessionEnded(SessionId, DateTimeOffset.UtcNow, 3, 139_512);
        var endCalls = 0;
        var hub = new FakeHub();
        hub.Respond = (r, _) => r.RequestUri!.AbsolutePath.EndsWith("/end")
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(++endCalls == 1 ? "{\"missing\":[3]}" : "{\"missing\":[]}") }
            : new HttpResponseMessage(HttpStatusCode.Accepted);
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), handler: hub);

        (await queue.DrainOnceAsync()).Should().BeFalse();  // lap 3 re-queued
        (await queue.DrainOnceAsync()).Should().BeTrue();

        hub.Requests.Count(r => r.Path.EndsWith("/laps")).Should().Be(2);
        Directory.Exists(Path.Combine(_outbox, SessionId)).Should().BeFalse();
    }

    [Fact]
    public async Task Nothing_Is_Sent_While_Uploads_Are_Paused_For_An_Update()
    {
        RecordLap(3);
        var hub = new FakeHub();
        using var queue = new UploadQueue(_outbox, await SignedInAuthAsync(), uploadsAllowed: () => false, handler: hub);

        await queue.DrainOnceAsync();

        hub.Requests.Should().BeEmpty();
    }
}
