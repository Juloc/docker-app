using Microsoft.Extensions.Configuration;

namespace DockerApp.Demo;

/// <summary>
/// The demonstration on an invented machine (demo/README.md, decision 235): switched on only by <c>DOCKER_DEMO_MACHINE=1</c>, which no normal install sets. The app then speaks to the stand-in engine and the stand-in Compose that the demo
/// image starts at fixed places, and to nothing else: it refuses to start when a Docker socket or an engine address is configured, or a real socket is there, so no key can reach a real engine.
/// </summary>
public static class DemoMachine
{
    public const string Switch = "DOCKER_DEMO_MACHINE";
    public const string Folder = "/tmp/docker-demo-machine";
    public const string Socket = Folder + "/docker.sock", Compose = Folder + "/cli/docker", Seed = Folder + "/seed.sql";

    private static readonly string[] EngineSettings = ["DOCKER_SOCKET", "DOCKER_HOST", "DOCKER_CLI"];
    private static readonly string[] RealSockets = ["/var/run/docker.sock", "/run/docker.sock"];

    public static bool On(IConfiguration configuration) => configuration[Switch] == "1";

    /// <summary>With the switch on: refuses a configured engine or a socket that is there, then points the app at the stand-ins. Without it nothing changes.</summary>
    public static void Apply(IConfiguration configuration, Func<string, bool> exists)
    {
        if (!On(configuration)) return;
        if (EngineSettings.FirstOrDefault(name => !string.IsNullOrEmpty(configuration[name])) is { } set)
            throw new InvalidOperationException(Switch + " is for an invented machine only: " + set + " must not be set.");
        if (RealSockets.FirstOrDefault(exists) is { } socket)
            throw new InvalidOperationException(Switch + " is for an invented machine only: there is a Docker socket at " + socket + ".");
        configuration["DOCKER_SOCKET"] = Socket;
        configuration["DOCKER_CLI"] = Compose;
    }
}
