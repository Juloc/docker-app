using DockerApp.Demo;
using Microsoft.Extensions.Configuration;

namespace DockerApp.Tests;

/// <summary>The switch of the demonstration (decision 242): off in a normal install, and no way to a real engine when it is on.</summary>
public class DemoMachineTests
{
    private static IConfiguration Settings(params (string Name, string Value)[] pairs) =>
        new ConfigurationBuilder().AddInMemoryCollection(pairs.ToDictionary(p => p.Name, p => (string?)p.Value)).Build();

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("true")]
    public void Without_the_switch_nothing_changes_even_with_a_socket(string value)
    {
        var settings = Settings((DemoMachine.Switch, value), ("DOCKER_SOCKET", "/var/run/docker.sock"));
        DemoMachine.Apply(settings, _ => true);
        Assert.False(DemoMachine.On(settings));
        Assert.Equal("/var/run/docker.sock", settings["DOCKER_SOCKET"]);
        Assert.Null(settings["DOCKER_CLI"]);
    }

    [Fact]
    public void With_the_switch_the_app_speaks_to_the_stand_ins()
    {
        var settings = Settings((DemoMachine.Switch, "1"));
        DemoMachine.Apply(settings, _ => false);
        Assert.Equal(DemoMachine.Socket, settings["DOCKER_SOCKET"]);
        Assert.Equal(DemoMachine.Compose, settings["DOCKER_CLI"]);
    }

    [Theory]
    [InlineData("DOCKER_SOCKET", "/somewhere/docker.sock")]
    [InlineData("DOCKER_HOST", "tcp://192.0.2.7:2375")]
    [InlineData("DOCKER_CLI", "/usr/local/bin/docker")]
    public void With_the_switch_a_configured_engine_is_refused(string name, string value)
    {
        var settings = Settings((DemoMachine.Switch, "1"), (name, value));
        var refused = Assert.Throws<InvalidOperationException>(() => DemoMachine.Apply(settings, _ => false));
        Assert.Contains(name, refused.Message);
    }

    [Theory]
    [InlineData("/var/run/docker.sock")]
    [InlineData("/run/docker.sock")]
    public void With_the_switch_a_socket_that_is_there_is_refused(string socket)
    {
        var settings = Settings((DemoMachine.Switch, "1"));
        Assert.Throws<InvalidOperationException>(() => DemoMachine.Apply(settings, path => path == socket));
    }
}
