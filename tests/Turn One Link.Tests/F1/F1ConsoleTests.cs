using FluentAssertions;
using Turn_One_Link.Services;
using Turn_One_Link.Services.F1;
using Xunit;

namespace Turn_One_Link.Tests.F1;

/// <summary>L-P1-03 driver status mapping, and a UDP port that is taken.</summary>
public class F1ConsoleTests
{
    [Theory]
    [InlineData(0, 3)] // garage
    [InlineData(1, 0)] // flying lap
    [InlineData(2, 2)] // in lap
    [InlineData(3, 1)] // out lap
    [InlineData(4, 0)] // on track, not timed → flying
    public void F1_Driver_Status_Is_Mapped_To_The_Contract(byte f1, int expected) =>
        F1UdpTelemetrySource.MapDriverStatus(f1).Should().Be(expected);

    [Fact]
    public void Busy_Udp_Port_Is_Reported_Not_Thrown()
    {
        using var blocker = new System.Net.Sockets.UdpClient(0);
        var port = ((System.Net.IPEndPoint)blocker.Client.LocalEndPoint!).Port;
        var messages = new List<string>();
        using var source = new F1UdpTelemetrySource(messages.Add, port);
        Exception? error = null;
        source.OnError += e => error = e;

        var start = () => source.Start();

        start.Should().NotThrow();
        error.Should().NotBeNull();
        messages.Should().Contain(m => m.Contains($"port {port}"));
    }
}
