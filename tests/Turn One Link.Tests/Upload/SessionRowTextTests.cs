using FluentAssertions;
using Turn_One_Link.Services;
using Turn_One_Link.Services.Upload;
using Xunit;

namespace Turn_One_Link.Tests.Upload;

/// <summary>LF-13: what a recent-session row says.</summary>
public class SessionRowTextTests
{
    private static SessionHistoryEntry Entry(string track = "Paul_Ricard", int laps = 3, bool ended = true,
        UploadState upload = UploadState.Uploaded, int? best = 125570) => new()
    {
        SessionId = "s1", Sim = "ACC", Track = track, Laps = laps, Ended = ended, Upload = upload, BestLapMs = best,
    };

    [Theory]
    [InlineData("Paul_Ricard", "Paul Ricard")]
    [InlineData("monza", "Monza")]
    [InlineData("red_bull_ring", "Red Bull Ring")]
    [InlineData("", "ACC")]
    public void Title_Is_A_Readable_Track_Or_The_Sim(string track, string expected) =>
        SessionRowText.Title(Entry(track)).Should().Be(expected);

    [Fact]
    public void Detail_Has_Sim_Laps_And_Best()
    {
        SessionRowText.Detail(Entry()).Should().Be("ACC · 3 laps · best 2:05.570");
        SessionRowText.Detail(Entry(laps: 1, best: null)).Should().Be("ACC · 1 lap");
        SessionRowText.Detail(Entry(track: "", laps: 0, best: null)).Should().Be("0 laps");
    }

    [Fact]
    public void A_Finished_Session_Without_Laps_Says_So_Instead_Of_Waiting_Forever()
    {
        SessionRowText.State(Entry(laps: 0, upload: UploadState.Waiting)).Text.Should().Be("No laps");
        SessionRowText.HasWebPage(Entry(laps: 0, upload: UploadState.Waiting)).Should().BeFalse();
    }

    [Fact]
    public void States()
    {
        SessionRowText.State(Entry(ended: false, laps: 0)).Text.Should().Be("Recording");
        SessionRowText.State(Entry(upload: UploadState.Waiting)).Text.Should().Be("Queued");
        SessionRowText.State(Entry(upload: UploadState.Failed)).Text.Should().Be("Retrying");
        SessionRowText.State(Entry()).Text.Should().Be("Uploaded");
        SessionRowText.HasWebPage(Entry()).Should().BeTrue();
        SessionRowText.HasWebPage(Entry(upload: UploadState.Uploading)).Should().BeFalse();
    }

    [Fact]
    public void Refused_Laps_Are_Not_Called_Uploaded()
    {
        var entry = Entry();
        entry.Refused = 1;
        SessionRowText.State(entry).Should().Be(("1 lap refused", SessionRowText.Tone.Problem));
        SessionRowText.HasWebPage(entry).Should().BeTrue("the other laps are there");
        entry.Refused = 2;
        SessionRowText.State(entry).Text.Should().Be("2 laps refused");

        SessionRowText.State(Entry(upload: UploadState.NotAccepted)).Text.Should().Be("Not uploaded");
        SessionRowText.HasWebPage(Entry(upload: UploadState.NotAccepted)).Should().BeFalse();
    }

    [Fact]
    public void The_Card_Says_What_Keeps_Laps_On_This_Pc_Before_Anything_Else()
    {
        ServerCardText.For(null, default).Label.Should().Be("Connecting", "nobody has asked the Hub yet");
        ServerCardText.For(null, UploadHealth.Ok).Label.Should().Be("Uploads on");
        ServerCardText.For(null, UploadHealth.Waiting).Light.Should().Be(ServerCardText.Tone.Busy);
        ServerCardText.For(TelemetryConnectionState.Connected, UploadHealth.Ok).Title.Should().Be("Streaming live");

        foreach (var live in new TelemetryConnectionState?[] { null, TelemetryConnectionState.Connected, TelemetryConnectionState.Disconnected })
        {
            var signIn = ServerCardText.For(live, UploadHealth.SignInNeeded);
            signIn.Title.Should().Be("Sign in again");
            signIn.AskToSignIn.Should().BeTrue();
            ServerCardText.For(live, UploadHealth.UpdateNeeded).Title.Should().Be("Update Turn One Link");
        }
    }
}
