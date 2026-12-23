using FluentAssertions;
using Turn_One_Link.Services;
using Xunit;

namespace Turn_One_Link.Tests.App;

/// <summary>The live gap on the phone: against the driver's own best lap, as soon as there is one.</summary>
public class DeltaEngineTests
{
    private const int LapMs = 100_000;

    /// <param name="lateFrames">Frames in which ACC's clock has restarted and its lap counter hasn't.</param>
    private static void Drive(DeltaEngine engine, int completedBefore, int lapMs, int previousLapMs, int lateFrames = 0, float until = 1f)
    {
        var frame = 0;
        for (var ms = 5; ms < lapMs * until; ms += 20, frame++)
            engine.OnSample((float)ms / lapMs, ms, frame < lateFrames ? completedBefore - 1 : completedBefore, previousLapMs, true, false, 7, true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    public void The_Best_Lap_Is_Used_Also_When_The_Lap_Counter_Is_Late(int lateFrames)
    {
        var engine = new DeltaEngine();
        Drive(engine, 0, LapMs, 0);
        Drive(engine, 1, LapMs, LapMs, lateFrames);
        Drive(engine, 2, LapMs + 2_000, LapMs, lateFrames, until: 0.5f);

        var delta = engine.GetSnapshot()!;
        (delta.Source, delta.HasBestTrace).Should().Be(("trace", true));
        delta.DeltaMs.Should().BeCloseTo(1_000, 60);
    }

    [Fact]
    public void An_Out_Lap_Is_Not_The_Best_Lap()
    {
        var engine = new DeltaEngine();
        Drive(engine, 0, LapMs + 40_000, 0); // the clock restarts after it, the counter doesn't move
        Drive(engine, 0, LapMs, 0);
        engine.GetSnapshot()!.HasBestTrace.Should().BeFalse();

        Drive(engine, 1, LapMs, LapMs, until: 0.5f);
        engine.GetSnapshot()!.HasBestTrace.Should().BeTrue("the lap after it was driven from the line");
        engine.GetSnapshot()!.DeltaMs.Should().BeCloseTo(0, 60);
    }
}
