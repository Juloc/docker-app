using DockerApp.Actions;
using DockerApp.History;
using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>The plain reason of a failed start (decision 240).</summary>
public class FailureReasonTests
{
    [Theory]
    [InlineData("failed to create network demo_default: Error response from daemon: all predefined address pools have been fully subnetted", "no_address_range")]
    [InlineData("could not find an available, non-overlapping IPv4 address pool among the defaults to assign to the network", "no_address_range")]
    [InlineData("Error response from daemon: port is already allocated", null)]
    public void A_machine_without_a_free_address_range_is_named(string line, string? code) => Assert.Equal(code, FailureReason.Of([" Network demo_default  Creating", line]));

    [Fact]
    public void The_log_never_holds_a_value_of_the_environment()
    {
        var lines = FailureReason.Safe(["cannot use abc-not-real-value here", "url postgres://u:pw@db/x and 4711"], "PLAIN=abc-not-real-value\nPORT=4711\n", null);
        Assert.DoesNotContain("abc-not-real-value", string.Join(' ', lines));
        Assert.DoesNotContain("4711", string.Join(' ', lines));
        Assert.DoesNotContain("u:pw", string.Join(' ', lines));
    }

    [Fact]
    public void The_history_and_the_job_keep_the_code()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal("no_address_range", HistoryRules.Word("failed:no_address_range", now, now));
        Assert.Equal("no_address_range", ActionPlan.Word("no_address_range"));
        Assert.Equal("failed", HistoryRules.Word("failed:whatever", now, now));
    }
}
