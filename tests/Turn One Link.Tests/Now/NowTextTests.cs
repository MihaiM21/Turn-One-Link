using FluentAssertions;
using Turn_One_Link.Services;
using Turn_One_Link.Services.Now;
using Turn_One_Link.Services.Telemetry;
using Turn_One_Link.Services.Upload;
using Xunit;

namespace Turn_One_Link.Tests.Now;

/// <summary>Every state the window can be in, and what it says.</summary>
public class NowTextTests
{
    private const string Acc = "Assetto Corsa Competizione";
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30), Short = TimeSpan.FromSeconds(1);

    private static NowText Say(string? game = null, TimeSpan? gameFor = null, TimeSpan? sinceData = null, SessionView? session = null,
        UploadHealth uploads = UploadHealth.Ok, int waiting = 0, string? ready = null) =>
        NowText.For(new(game, gameFor ?? Long, sinceData, session, uploads, waiting, ready, 20777, () => "192.168.1.20"));

    private static SessionView Session(bool isPaused = false, params LapFate[] laps) =>
        new("Silverstone, Ferrari 488 GT3", laps.Length + 1, .4, isPaused, laps.Select((f, i) => new LapView(i + 1, 121_000 - i, true, f)).ToList());

    private static readonly LapFate Sent = LapFate.Sent, Here = LapFate.Waiting, Refused = LapFate.Refused;

    [Fact]
    public void Nothing_Running_Is_Not_A_Problem()
    {
        var now = Say();
        now.Title.Should().Be("Ready. Start your sim.");
        now.Notice.Should().BeNull();
        now.Settings.Should().BeEmpty();
    }

    [Theory]
    [InlineData(Acc, "ACC is open", "in the car")]
    [InlineData("acs", "Assetto Corsa is open", "in the car")]
    [InlineData("iRacing", "iRacing is open", "in the car")]
    [InlineData("F1 24", "F1 24 is open", "F1 25, with or without the 2026 Season Pack")]
    [InlineData("RaceRoom", "RaceRoom is open", "doesn’t record it yet")]
    public void A_Game_That_Is_Open_Says_What_Comes_Next(string game, string title, string text)
    {
        var now = Say(game);
        now.Title.Should().Be(title);
        now.Text.Should().Contain(text);
    }

    [Fact]
    public void F1_Gets_A_Moment_Before_Link_Says_What_To_Set()
    {
        Say("F1 25", gameFor: Short).Settings.Should().BeEmpty();
        Say("F1 25", sinceData: Long).Settings.Should().BeEmpty("it has sent something, so its telemetry is on");

        var silent = Say("F1 25");
        silent.Title.Should().Be("Nothing from F1 25 yet");
        silent.Settings.Should().Contain(new GameSetting("UDP Telemetry", "On")).And.Contain(new GameSetting("UDP Port", "20777"));
    }

    [Fact]
    public void A_Console_Needs_The_Address_Of_This_Pc()
    {
        Say(ConnectionService.F1ConsoleGameName, gameFor: Short).Settings.Should()
            .Contain(new GameSetting("UDP IP Address", "192.168.1.20")).And.Contain(new GameSetting("UDP Port", "20777"));
        Say(ConnectionService.F1ConsoleGameName, sinceData: Short).Settings.Should().BeEmpty();
    }

    [Fact]
    public void Recording_Names_The_Lap_And_The_Place()
    {
        var now = Say(Acc, sinceData: Short, session: Session(false, Sent, Sent, Sent, Sent));
        now.Title.Should().Be("Recording lap 5");
        now.Text.Should().Be("Silverstone, Ferrari 488 GT3");
        now.Laps.Should().Be("4 laps, all on Turn One");
        now.Tip.Should().Be("Recording lap 5, Silverstone, Ferrari 488 GT3");
    }

    [Fact]
    public void A_Paused_Or_Silent_Session_Is_Not_Called_Recording()
    {
        Say(Acc, sinceData: Short, session: Session(isPaused: true)).Title.Should().Be("Paused on lap 1");
        Say(Acc, sinceData: Long, session: Session()).Title.Should().Be("Paused on lap 1");
        Say(Acc, sinceData: null, session: Session()).Title.Should().Be("Recording lap 1", "its first data is on the way");
    }

    [Fact]
    public void The_Line_Under_The_Bars_Counts_Where_The_Laps_Are()
    {
        string? Line(params LapFate[] laps) => Say(Acc, sinceData: Short, session: Session(false, laps)).Laps;
        Line().Should().BeNull();
        Line(Sent).Should().Be("1 lap, on Turn One");
        Line(Here).Should().Be("1 lap on this PC");
        Line(Sent, Sent, Here, Here).Should().Be("2 on Turn One, 2 here");
        Line(Sent, Refused, Sent).Should().Be("2 of 3 on Turn One");
        Line(LapFate.NotKept, Sent).Should().Be("1 lap, on Turn One");
    }

    [Fact]
    public void Whatever_Needs_The_Driver_Comes_First()
    {
        var session = Session(false, Sent, Refused);

        var signIn = Say(Acc, sinceData: Short, session: session, uploads: UploadHealth.SignInNeeded, waiting: 2, ready: "1.3.1");
        signIn.Notice.Should().Be(new Notice("Your sign-in has ended", "2 laps wait on this PC until you sign in.", NoticeKey.SignIn));
        signIn.Title.Should().Be("Recording lap 3", "recording goes on");
        signIn.Tip.Should().Be("Your sign-in has ended");

        Say(uploads: UploadHealth.UpdateNeeded).Notice!.Key.Should().Be(NoticeKey.Download);
        Say(uploads: UploadHealth.UpdateNeeded, ready: "1.3.1").Notice!.Key.Should().Be(NoticeKey.Restart);
        Say(Acc, sinceData: Short, session: session, uploads: UploadHealth.Waiting).Notice!.Title.Should().Be("Lap 2 wasn’t accepted");
        Say(uploads: UploadHealth.Waiting, waiting: 1).Notice!.Text.Should().Be("1 lap waits on this PC and goes up by itself.");
        Say(uploads: UploadHealth.Waiting, waiting: 3).Notice!.Text.Should().Be("3 laps wait on this PC and go up by themselves.");
        Say(uploads: UploadHealth.NotCheckedYet).Notice.Should().BeNull();
    }

    [Fact]
    public void A_New_Version_Can_Wait_And_Never_Offers_To_Restart_While_Driving()
    {
        var idle = Say(ready: "1.3.1");
        idle.Notice.Should().Be(new Notice("Version 1.3.1 is ready", "It installs when you close Link.", NoticeKey.Restart, IsCalm: true));
        idle.Tip.Should().Be("Ready. Start your sim.");
        Say(Acc, sinceData: Short, session: Session(), ready: "1.3.1").Notice!.Key.Should().Be(NoticeKey.None);
    }
}

public class CurrentSessionTests
{
    private static T1TickFrame Tick(int lap, int timeMs, float? distance) => new T1TickFrame() with { Lap = lap, LapTimeMs = timeMs, LapDistM = distance };

    [Fact]
    public void Follows_Each_Lap_Until_It_Is_On_Turn_One()
    {
        var current = new CurrentSession();
        current.View().Should().BeNull();
        current.Started("s1", "ACC", "Paul_Ricard", "ferrari_488_gt3");
        current.TrackLength(5000);
        current.Tick(Tick(1, 60_000, 2500));
        current.View()!.Should().BeEquivalentTo(new { Place = "Paul Ricard, Ferrari 488 GT3", Lap = 1, Progress = .5, BestMs = (int?)null });

        current.LapCompleted(1, 121_000, isValid: true);
        current.LapIs("s1", 1, LapFate.Waiting);
        current.LapIs("another session", 1, LapFate.Refused);
        current.View()!.Laps.Single().Fate.Should().Be(LapFate.Waiting);

        current.LapIs("s1", 2, LapFate.Sent); // heard of before the sim's own event
        current.LapCompleted(2, 119_000, isValid: false);
        var view = current.View()!;
        view.Laps[1].Fate.Should().Be(LapFate.Sent);
        view.BestMs.Should().Be(121_000, "the quicker one was invalid");

        current.Ended();
        current.View().Should().BeNull();
        current.Started("s2", "F1", "Monza", "F1 25 car");
        current.View()!.Laps.Should().BeEmpty();
        current.View()!.Place.Should().Be("Monza, F1 25");
    }

    [Fact]
    public void Without_A_Distance_The_Last_Lap_Is_The_Measure()
    {
        var current = new CurrentSession();
        current.Started("s1", "iRacing", "spa", "");
        current.Tick(Tick(2, 60_000, null));
        current.View()!.Progress.Should().Be(0);
        current.LapCompleted(1, 120_000, true);
        current.View()!.Progress.Should().Be(.5);
        current.Tick(Tick(2, 150_000, null));
        current.View()!.Progress.Should().Be(1);
    }

    [Theory]
    [InlineData("ferrari_488_gt3", "Ferrari 488 GT3")]
    [InlineData("mclaren_720s_gt3_evo", "McLaren 720S GT3 Evo")]
    [InlineData("bmw_m4_gt3", "BMW M4 GT3")]
    [InlineData("amr_v8_vantage_gt3", "Amr V8 Vantage GT3")]
    [InlineData("Dallara P217", "Dallara P217")]
    [InlineData("", "")]
    public void Cars_Are_Written_As_Drivers_Write_Them(string id, string name) => Names.Car(id).Should().Be(name);

    [Theory]
    [InlineData("Paul_Ricard", "Paul Ricard")]
    [InlineData("monza", "Monza")]
    [InlineData("red_bull_ring", "Red Bull Ring")]
    [InlineData("nurburgring", "Nürburgring")]
    public void So_Are_Tracks(string id, string name) => Names.Track(id).Should().Be(name);
}
