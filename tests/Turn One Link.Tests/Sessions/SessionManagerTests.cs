using FluentAssertions;
using Turn_One_Link.Services;
using Turn_One_Link.Services.Telemetry;
using Xunit;

namespace Turn_One_Link.Tests.Sessions;

/// <summary>L-P0-07 / L-P0-08: one session_start and one session_end per session.</summary>
public class SessionManagerTests
{
    private static T1GraphicsFrame Graphics(T1SimStatus status, int sessionIndex = 0, int completedLaps = 0) => new(
        PacketId: 1, Status: status, SessionType: T1SessionType.Practice, SessionIndex: sessionIndex,
        CurrentTimeText: null, LastTimeText: null, BestTimeText: null, CompletedLaps: completedLaps,
        Position: 1, CurrentLapMs: 0, LastLapMs: 0, BestLapMs: 0, NativeDeltaMs: 0,
        FuelEstimatedLaps: null, FuelPerLapNative: null, NormalizedCarPosition: 0,
        IsValidLap: true, IsInPitLane: false);

    private static readonly T1StaticFrame Static = new("paul_ricard", "ferrari_296_gt3", "Test", "Driver", 8000, 120);

    [Fact]
    public void Session_Start_Fires_Once_When_Static_Data_Is_Already_Cached()
    {
        var sm = new SessionManager();
        var starts = 0;
        sm.SessionStarted += _ => starts++;
        sm.StaticRefreshRequested += () => sm.OnStatic(Static); // the adapter re-reads static on request

        sm.OnStatic(Static);
        sm.OnGraphics(Graphics(T1SimStatus.Live));
        sm.OnStatic(Static);
        sm.OnGraphics(Graphics(T1SimStatus.Live));

        starts.Should().Be(1);
    }

    [Fact]
    public void Session_Start_Waits_For_Static_Data_When_None_Is_Cached()
    {
        var sm = new SessionManager();
        var starts = new List<SessionInfo>();
        sm.SessionStarted += starts.Add;

        sm.OnGraphics(Graphics(T1SimStatus.Live));
        starts.Should().BeEmpty();

        sm.OnStatic(Static);
        sm.OnStatic(Static);

        starts.Should().ContainSingle().Which.Track.Should().Be("paul_ricard");
    }

    [Fact]
    public void Disconnect_Ends_The_Open_Session_Once()
    {
        var sm = new SessionManager();
        var ends = new List<SessionEndInfo>();
        sm.SessionEnded += ends.Add;

        sm.OnStatic(Static);
        sm.OnGraphics(Graphics(T1SimStatus.Live, completedLaps: 3));
        sm.OnSimDisconnected();
        sm.OnSimDisconnected();

        ends.Should().ContainSingle();
        sm.ActiveSessionId.Should().BeNull();
    }

    [Fact]
    public void New_Session_Index_Ends_The_Old_Session_And_Starts_A_New_One()
    {
        var sm = new SessionManager();
        var ids = new List<string>();
        var ends = 0;
        sm.SessionStarted += s => ids.Add(s.SessionId);
        sm.SessionEnded += _ => ends++;

        sm.OnStatic(Static);
        sm.OnGraphics(Graphics(T1SimStatus.Live, sessionIndex: 0));
        sm.OnGraphics(Graphics(T1SimStatus.Live, sessionIndex: 1));

        ids.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        ends.Should().Be(1);
    }

    /// <summary>ACC goes live for a tenth of a second while it loads, before it knows the track or the car.</summary>
    [Fact]
    public void A_Session_Without_A_Track_Is_Announced_Once_The_Sim_Names_It()
    {
        var now = DateTimeOffset.UnixEpoch;
        var sm = new SessionManager(() => now);
        var log = new List<string>();
        var asked = 0;
        sm.SessionStarted += s => log.Add($"start {s.Track}");
        sm.SessionEnded += _ => log.Add("end");
        sm.SessionInfoReadyV2 += i => log.Add($"info {i.TrackId}");
        sm.StaticRefreshRequested += () => asked++;

        sm.OnStatic(new T1StaticFrame("", "", "", "", 0, 0));
        sm.OnGraphics(Graphics(T1SimStatus.Live));
        sm.OnSessionInfoV2(Info(""));
        now += TimeSpan.FromMilliseconds(300);
        sm.OnGraphics(Graphics(T1SimStatus.Live));
        log.Should().BeEmpty();
        asked.Should().Be(2, "the sim is asked again until it knows");

        sm.OnStatic(Static);
        sm.OnSessionInfoV2(Info("paul_ricard"));
        sm.OnGraphics(Graphics(T1SimStatus.Live));

        log.Should().StartWith("start paul_ricard").And.NotContain("end");
        log.Should().Contain("info paul_ricard");
        log.Count(l => l.StartsWith("start")).Should().Be(1);
    }

    [Fact]
    public void A_Sim_That_Closes_While_Loading_Leaves_No_Session()
    {
        var sm = new SessionManager();
        var events = 0;
        sm.SessionStarted += _ => events++;
        sm.SessionEnded += _ => events++;

        sm.OnGraphics(Graphics(T1SimStatus.Live));
        sm.OnSimDisconnected();

        events.Should().Be(0);
    }

    [Fact]
    public void A_Sim_That_Never_Names_Its_Track_Still_Gets_A_Session()
    {
        var now = DateTimeOffset.UnixEpoch;
        var sm = new SessionManager(() => now);
        var log = new List<string>();
        sm.SessionStarted += _ => log.Add("start");
        sm.SessionInfoReadyV2 += _ => log.Add("info");

        sm.OnGraphics(Graphics(T1SimStatus.Live));
        sm.OnSessionInfoV2(Info(""));
        now += SessionManager.TrackPatience + TimeSpan.FromSeconds(1);
        sm.OnGraphics(Graphics(T1SimStatus.Live));

        log.Should().Equal("start", "info");
    }

    private static T1SessionInfo Info(string trackId) => new(
        Source: "acc", SimVersion: null, TrackId: trackId, TrackName: trackId, TrackLengthM: 5842, SectorCount: 3, SectorBoundariesM: null,
        CarId: "car", CarName: "car", CarClass: null, SessionType: T1SessionType.Practice, SessionTypeRaw: "AC_PRACTICE", Driver: "T", TickRateHz: 20);
}
