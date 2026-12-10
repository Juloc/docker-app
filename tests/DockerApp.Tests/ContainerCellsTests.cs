using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>The small rules behind the cells of the containers list (pure).</summary>
public class ContainerCellsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(30, "uptime.s", 30)]
    [InlineData(90, "uptime.m", 1)]
    [InlineData(8 * 3600 + 5, "uptime.h", 8)]
    [InlineData(3 * 86400 + 7200, "uptime.d", 3)]
    public void Uptime_is_the_biggest_unit_that_is_at_least_one(int seconds, string key, long n) =>
        Assert.Equal((key, n), ContainerCells.Uptime(true, Now.AddSeconds(-seconds), Now));

    [Fact]
    public void A_container_that_does_not_run_has_no_uptime()
    {
        Assert.Null(ContainerCells.Uptime(false, Now.AddDays(-1), Now));
        Assert.Null(ContainerCells.Uptime(true, null, Now));
    }

    [Fact]
    public void A_start_in_the_future_counts_as_now() => Assert.Equal(("uptime.s", 0L), ContainerCells.Uptime(true, Now.AddMinutes(5), Now));

    [Theory]
    [InlineData(0, 0, "B")]
    [InlineData(1023, 1023, "B")]
    [InlineData(2048, 2, "kB")]
    [InlineData(5 * 1024 * 1024, 5, "MB")]
    [InlineData(3L * 1024 * 1024 * 1024, 3, "GB")]
    [InlineData(-5, 0, "B")]
    public void A_size_is_scaled_for_a_narrow_cell(double bytes, double value, string unit) => Assert.Equal((value, unit), ContainerCells.Scale(bytes));

    [Fact]
    public void A_published_port_counts_once_and_the_tcp_ones_come_first()
    {
        PortMap[] ports = [new(null, 8080, 80, "tcp"), new("::", 8080, 80, "tcp"), new(null, 53, 53, "udp"), new(null, 0, 99, "tcp"), new(null, 443, 443, "tcp")];
        Assert.Equal([443, 8080, 53], ContainerCells.Published(ports).Select(p => p.HostPort));
        Assert.Empty(ContainerCells.Published(null));
    }
}
