using FluentAssertions;
using Turn_One_Link.Services.Upload;
using Xunit;

namespace Turn_One_Link.Tests.Upload;

/// <summary>LF-13: what a row of the last sessions says.</summary>
public class SessionRowTextTests
{
    private static SessionHistoryEntry Entry(string track = "Paul_Ricard", int laps = 3, bool ended = true,
        UploadState upload = UploadState.Uploaded, int? best = 125570, int refused = 0, int waiting = 0) => new()
    {
        SessionId = "s1", Sim = "ACC", Track = track, Laps = laps, Ended = ended, Upload = upload, BestLapMs = best, Refused = refused, Waiting = waiting,
    };

    [Fact]
    public void Says_Where_In_What_And_How_Quick()
    {
        SessionRowText.Title(Entry()).Should().Be("Paul Ricard");
        SessionRowText.Detail(Entry()).Should().Be("ACC, 3 laps");
        SessionRowText.Best(Entry()).Should().Be("2:05.570");
        SessionRowText.Detail(Entry(laps: 1)).Should().Be("ACC, 1 lap");
        SessionRowText.Best(Entry(best: null)).Should().BeEmpty();
        SessionRowText.Title(Entry(track: "")).Should().Be("ACC");
        SessionRowText.Detail(Entry(track: "")).Should().Be("3 laps");
    }

    [Fact]
    public void Only_Says_Something_When_A_Lap_Is_Not_On_Turn_One()
    {
        SessionRowText.Status(Entry()).Should().BeEmpty();
        SessionRowText.Status(Entry(upload: UploadState.Failed, waiting: 2)).Should().Be("2 laps waiting");
        SessionRowText.Status(Entry(upload: UploadState.Waiting)).Should().Be("Waiting");
        SessionRowText.Status(Entry(refused: 1)).Should().Be("1 lap not accepted");
        SessionRowText.Status(Entry(upload: UploadState.NotAccepted, refused: 3)).Should().Be("Not on Turn One");
    }

    [Fact]
    public void Lists_Finished_Sessions_With_Laps_And_Opens_The_Ones_That_Are_There()
    {
        SessionRowText.IsListed(Entry()).Should().BeTrue();
        SessionRowText.IsListed(Entry(ended: false)).Should().BeFalse();
        SessionRowText.IsListed(Entry(laps: 0)).Should().BeFalse();
        SessionRowText.HasWebPage(Entry(refused: 1)).Should().BeTrue("the other laps are there");
        SessionRowText.HasWebPage(Entry(upload: UploadState.Uploading)).Should().BeFalse();
        SessionRowText.HasWebPage(Entry(upload: UploadState.NotAccepted)).Should().BeFalse();
    }
}
