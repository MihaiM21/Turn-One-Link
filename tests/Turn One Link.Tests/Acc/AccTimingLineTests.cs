using FluentAssertions;
using Turn_One_Link.Services;
using Xunit;

namespace Turn_One_Link.Tests.Acc;

/// <summary>Positions count from the timing line, also where ACC's own spline begins somewhere else.</summary>
public class AccTimingLineTests
{
    private const float Length = 5891;
    private const float Line = 0.979f; // Silverstone

    /// <summary>Feeds one lap at a steady speed and gives back what came out, with how far the car had really gone.</summary>
    private static List<(float Driven, float Position)> Drive(AccTimingLine line, float lineAt, float speedKmh = 212)
    {
        var result = new List<(float, float)>();
        for (var ms = 5; ; ms += 50)
        {
            var driven = speedKmh / 3.6f * ms / 1000f / Length;
            if (driven >= 1) return result;
            result.Add((driven, line.FromLine((lineAt + driven) % 1f, ms, speedKmh, isInPit: false, Length)));
        }
    }

    [Theory]
    [InlineData(Line)]
    [InlineData(0.02f)]
    public void From_The_Second_Crossing_On_A_Lap_Runs_From_Zero_To_One(float lineAt)
    {
        var line = new AccTimingLine();
        Drive(line, lineAt);

        Drive(line, lineAt).Should().OnlyContain(p => MathF.Abs(p.Driven - p.Position) < 0.001f);
    }

    [Fact]
    public void Where_The_Two_Agree_Nothing_Is_Changed()
    {
        var line = new AccTimingLine();
        Drive(line, 0.9998f);
        Drive(line, 0.9998f);

        line.Offset.Should().Be(0);
        line.FromLine(0.5f, 60_000, 200, false, Length).Should().Be(0.5f);
    }

    [Theory]
    [InlineData(132_000, 200, true)] // through the pits
    [InlineData(132_000, 0, false)] // put back on the grid
    [InlineData(9_000, 200, false)] // not after a lap
    public void A_Clock_That_Restarts_For_Another_Reason_Moves_Nothing(int before, float speedKmh, bool isInPit)
    {
        var line = new AccTimingLine();
        line.FromLine(0.97f, before, 200, false, Length);
        line.FromLine(Line, 10, speedKmh, isInPit, Length);
        line.Offset.Should().Be(0);
    }
}
