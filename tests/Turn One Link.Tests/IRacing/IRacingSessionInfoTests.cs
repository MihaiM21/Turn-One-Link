using System.IO.MemoryMappedFiles;
using System.Text;
using FluentAssertions;
using IRSDKSharper;
using Xunit;

namespace Turn_One_Link.Tests.IRacing;

/// <summary>
/// iRacing describes a session as YAML in shared memory. IRSDKSharper reads it with a YamlDotNet newer than the
/// one it was built with (see the csproj), so this goes through the library itself, for every field Link uses.
/// </summary>
public class IRacingSessionInfoTests
{
    private const string Session = """
        ---
        WeekendInfo:
         TrackName: spa up
         TrackID: 163
         TrackLength: 6.93 km
         TrackDisplayName: Circuit de Spa-Francorchamps
         TrackConfigName: Grand Prix Pits
         BuildVersion: 2026.12.08.01
         SomethingAddedLater: 1
         WeekendOptions:
          NumStarters: 24
        SessionInfo:
         CurrentSessionNum: 1
         Sessions:
         - SessionNum: 0
           SessionLaps: unlimited
           SessionType: Practice
         - SessionNum: 1
           SessionLaps: 12
           SessionType: Race
           ResultsPositions:
           - Position: 1
             CarIdx: 3
             FastestTime: 138.2041
        DriverInfo:
         DriverCarIdx: 3
         DriverCarRedLine: 9250.000
         DriverCarFuelMaxLtr: 104.000
         Drivers:
         - CarIdx: 0
           UserName: Pace Car
           CarID: 1
         - CarIdx: 3
           UserName: Zoë Test: Driver
           CarID: 156
           CarClassShortName: GT3 Class
           CarScreenName: Mercedes-AMG GT3 2020
        SplitTimeInfo:
         Sectors:
         - SectorNum: 0
           SectorStartPct: 0.000000
         - SectorNum: 1
           SectorStartPct: 0.330251
         - SectorNum: 2
           SectorStartPct: 0.741846
        ...

        """;

    [Fact]
    public void Session_Info_Is_Read_From_Shared_Memory()
    {
        var data = Read(Session);

        var weekend = data.SessionInfo!.WeekendInfo;
        weekend.TrackID.Should().Be(163);
        weekend.TrackName.Should().Be("spa up");
        weekend.TrackLength.Should().Be("6.93 km");
        weekend.TrackDisplayName.Should().Be("Circuit de Spa-Francorchamps");
        weekend.TrackConfigName.Should().Be("Grand Prix Pits");
        weekend.BuildVersion.Should().Be("2026.12.08.01");

        data.SessionInfo.SessionInfo.CurrentSessionNum.Should().Be(1);
        data.SessionInfo.SessionInfo.Sessions.Select(s => (s.SessionNum, s.SessionType))
            .Should().Equal((0, "Practice"), (1, "Race"));

        var drivers = data.SessionInfo.DriverInfo;
        drivers.DriverCarRedLine.Should().Be(9250f);
        drivers.DriverCarFuelMaxLtr.Should().Be(104f);
        var driver = drivers.Drivers.Single(d => d.CarIdx == drivers.DriverCarIdx);
        driver.UserName.Should().Be("Zoë Test: Driver");
        driver.CarID.Should().Be(156);
        driver.CarClassShortName.Should().Be("GT3 Class");
        driver.CarScreenName.Should().Be("Mercedes-AMG GT3 2020");

        data.SessionInfo.SplitTimeInfo.Sectors.Select(s => s.SectorStartPct)
            .Should().Equal(0f, 0.330251f, 0.741846f);
    }

    /// <summary>Lays the text out the way iRacing does: a header that says where it starts and how long it is.</summary>
    private static IRacingSdkData Read(string yaml)
    {
        const int headerSize = 112;
        var text = Encoding.Latin1.GetBytes(yaml.ReplaceLineEndings("\n") + "\0");
        using var memory = MemoryMappedFile.CreateNew(null, headerSize + text.Length);
        using var view = memory.CreateViewAccessor();
        view.Write(0, 2);                // version
        view.Write(4, 1);                // connected
        view.Write(8, 60);               // ticks a second
        view.Write(12, 1);               // session info, first version
        view.Write(16, text.Length);
        view.Write(20, headerSize);
        view.WriteArray(headerSize, text, 0, text.Length);

        // Fields it does not know are skipped, as in Link. Link also carries on after an error; here it has to show.
        var data = new IRacingSdkData(throwYamlExceptions: true, ignoreUnmatchedYamlProperties: true);
        data.SetMemoryMappedViewAccessor(view);
        data.UpdateSessionInfo().Should().BeTrue();
        return data;
    }
}
