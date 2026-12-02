using System.Collections.Frozen;

namespace Base.Service;

/// <summary>
/// The app's one table from role to permissions, frozen at start. A person has one role; the role `admin` has every permission.
/// A lookup is in memory and never asks the database.
/// </summary>
public sealed class Permissions
{
    public const string AdminRole = "admin";

    /// <summary>
    /// The permission of a service or page for which a session is all that is asked (sign-out, the person's own account): every signed-in person has it,
    /// whatever the role. No role can name it; it is not in the app's table.
    /// </summary>
    public const string Session = "session";

    private readonly FrozenDictionary<string, FrozenSet<string>> _byRole;

    public Permissions(IReadOnlyDictionary<string, string[]> byRole) =>
        _byRole = byRole.ToFrozenDictionary(p => p.Key, p => p.Value.ToFrozenSet(StringComparer.Ordinal), StringComparer.Ordinal);

    public bool Has(string role, string permission) =>
        role == AdminRole || permission == Session || (_byRole.TryGetValue(role, out var set) && set.Contains(permission));
}
