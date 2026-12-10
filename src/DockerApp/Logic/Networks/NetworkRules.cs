using System.Text.RegularExpressions;
using DockerApp.Machine;

namespace DockerApp.Networks;

/// <summary>The rules of a network, pure (decision 87): which names are Docker's own, which name a person may give, and the words of a row.</summary>
public static partial class NetworkRules
{
    /// <summary>The networks Docker makes itself and never lets go: they cannot be removed.</summary>
    public static readonly string[] Predefined = ["bridge", "host", "none"];

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]{0,62}\z")] private static partial Regex NamePattern();

    public static bool IsPredefined(string name) => Predefined.Contains(name, StringComparer.Ordinal);

    /// <summary>A name a person may give a new network: lower case letters, digits, dot, dash and underscore, at most 63 characters, and none of Docker's own names.</summary>
    public static bool ValidName(string? name) => name is not null && NamePattern().IsMatch(name) && !IsPredefined(name) && name != "new" && EngineNames.IsPlain(name);

    /// <summary>How many container names a row writes before "+N".</summary>
    public const int ShownUsers = 3;

    /// <summary>The first names of the users and how many are left over ("a, b, c" and 2).</summary>
    public static (IReadOnlyList<string> Names, int More) FirstUsers(IReadOnlyList<NetworkUser> users) =>
        ([.. users.Take(ShownUsers).Select(u => u.Name)], Math.Max(0, users.Count - ShownUsers));

    /// <summary>Whether a person may delete the network now: not one of Docker's, no container on it, and not one of the shielded stacks' (the core's, the app's own).</summary>
    public static bool CanDelete(NetworkFacts n, bool shielded) => !IsPredefined(n.Name) && n.Members.Count == 0 && !shielded;
}
