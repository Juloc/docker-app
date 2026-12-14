using System.Text.RegularExpressions;

namespace DockerApp;

/// <summary>
/// The external network on which apps reach the shared database server (decision 153), from <c>DOCKER_DB_NETWORK</c> (default <c>db-apps</c>; empty turns the allowance off). A value that is not a network name is off, with one warning in the log.
/// Only a stack the installer gave a database of the shared server may join it (<c>stacks.shared_db</c>); the check reads this name only for such a stack.
/// </summary>
public sealed partial class SharedDbNetwork
{
    public const string Default = "db-apps";

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]{0,62}\z")] private static partial Regex NamePattern();

    /// <summary>The name, or null when the allowance is off.</summary>
    public string? Name { get; }

    public SharedDbNetwork(IConfiguration configuration, ILogger<SharedDbNetwork> log)
    {
        var value = configuration["DOCKER_DB_NETWORK"];
        if (value is null) Name = Default;
        else if (value.Length == 0) Name = null;
        else if (NamePattern().IsMatch(value)) Name = value;
        else { Name = null; log.LogWarning("DOCKER_DB_NETWORK is not a network name; a stack with a shared database may join no network of it"); }
    }
}
