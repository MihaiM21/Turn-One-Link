using FluentAssertions;
using Turn_One_Link.Services;
using Turn_One_Link.Services.AccTelemetry;
using Xunit;

namespace Turn_One_Link.Tests.Acc;

/// <summary>
/// BUG-010: the player's coordinates sit in the slot whose CarIDs entry equals PlayerCarID, not at
/// index PlayerCarID. BUG-011: wear the sim does not fill is omitted instead of sent as zeros.
/// </summary>
public class AccPositionAndWearTests
{
    private static SPageFileGraphic Graphics(int activeCars, int playerCarId, int[] ids)
    {
        var g = new SPageFileGraphic
        {
            ActiveCars = activeCars,
            PlayerCarID = playerCarId,
            CarIDs = new int[60],
            CarCoordinates = new Coordinates[60],
        };
        for (int i = 0; i < ids.Length; i++)
        {
            g.CarIDs[i] = ids[i];
            g.CarCoordinates[i] = new Coordinates { X = i * 10f, Y = 0f, Z = i * 100f };
        }
        return g;
    }

    [Fact]
    public void Player_Position_Is_Found_By_Car_Id_Not_By_Index()
    {
        // Online: the player's car id is 1007 and it sits in slot 3 of 5.
        var g = Graphics(activeCars: 5, playerCarId: 1007, ids: [1001, 1002, 1005, 1007, 1009]);

        var pos = AccTelemetrySourceAdapter.SafeCarCoordinates(g);

        pos.Should().NotBeNull();
        pos!.Value.X.Should().Be(30f);
        pos.Value.Z.Should().Be(300f);
    }

    [Fact]
    public void Offline_Player_In_Slot_Zero_Still_Works()
    {
        var g = Graphics(activeCars: 1, playerCarId: 0, ids: [0]);

        AccTelemetrySourceAdapter.SafeCarCoordinates(g)!.Value.X.Should().Be(0f);
    }

    [Fact]
    public void Player_Beyond_Active_Cars_Is_Not_Reported()
    {
        // Slot 3 holds the player's id, but only 3 cars are active: stale memory, not a real position.
        var g = Graphics(activeCars: 3, playerCarId: 1007, ids: [1001, 1002, 1005, 1007]);

        AccTelemetrySourceAdapter.SafeCarCoordinates(g).Should().BeNull();
    }

    [Fact]
    public void Missing_Arrays_Give_No_Position()
    {
        AccTelemetrySourceAdapter.SafeCarCoordinates(new SPageFileGraphic()).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new float[] { 0f, 0f, 0f, 0f })]
    [InlineData(new float[] { 0f, 0f })]
    public void Unfilled_Tyre_Wear_Is_Omitted(float[]? wear)
    {
        AccTelemetrySourceAdapter.WearOrNull(wear).Should().BeNull();
    }

    [Fact]
    public void Real_Tyre_Wear_Is_Kept_Per_Corner()
    {
        var wear = AccTelemetrySourceAdapter.WearOrNull([98.5f, 98.1f, 97.9f, 0f]);

        wear.Should().NotBeNull();
        wear!.Value.Fl.Should().Be(98.5f);
        wear.Value.Fr.Should().Be(98.1f);
        wear.Value.Rl.Should().Be(97.9f);
        wear.Value.Rr.Should().Be(0f);
    }
}
