using DockerApp.Machine;

namespace DockerApp.Stacks;

/// <summary>The times of a deploy (the deployer's limits, DEPLOY-TOOLS 5): how long a new version has to become good and stay good, how often it is looked at, how many good looks in a row count, how long the way back may take. A test makes them small.</summary>
public sealed record GuardTiming(TimeSpan FirstGood, TimeSpan Every, int Need, TimeSpan BackWait, TimeSpan RollbackFirstGood, TimeSpan PlainWait, TimeSpan PlainEvery, long MinFreeBytes)
{
    public static readonly GuardTiming Default = new(TimeSpan.FromSeconds(420), TimeSpan.FromSeconds(10), 6, TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(180), TimeSpan.FromSeconds(3), 2L << 30);
}

/// <summary>What "good" is for the containers of a stack (the deployer's health rule, pure).</summary>
public static class GuardWatch
{
    /// <summary>A container is fine when it runs and, where it has a health check, is healthy; or when it is a one-shot (an init or a migration) that ended with exit code 0.</summary>
    public static bool Fine(ContainerFacts c) =>
        c.State == "running" && c.Health is "none" or "healthy" || c.State == "exited" && c.ExitCode == 0;

    /// <summary>Good: there are containers and every one is fine, and the services that changed run exactly the reference they should. (The check through the proxy is asked after this.)</summary>
    public static bool IsGood(IReadOnlyList<ContainerFacts> rows, IReadOnlyDictionary<string, string> expected) =>
        rows.Count > 0 && rows.All(Fine) && expected.All(e => rows.Any(r => r.Service == e.Key && r.Image == e.Value) && rows.Where(r => r.Service == e.Key).All(r => r.Image == e.Value));

    /// <summary>A container that has failed (dead, or exited with a code but 0) or restarts again and again will not become good.</summary>
    public static bool BrokenForGood(IReadOnlyList<ContainerFacts> rows) => rows.Any(r => r.State == "dead" || r.State == "exited" && r.ExitCode != 0 || r.Restarts > 3);
}
