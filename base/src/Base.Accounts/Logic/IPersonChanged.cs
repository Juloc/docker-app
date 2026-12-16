using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>What happened to a person (<see cref="PersonChange"/>).</summary>
public enum PersonChangeKind
{
    /// <summary>An administrator blocked the person (their sessions and remembered devices are gone).</summary>
    Blocked,
    /// <summary>An administrator unblocked the person.</summary>
    Unblocked,
    /// <summary>An administrator gave the person another role; <see cref="PersonChange.OldRole"/> and <see cref="PersonChange.NewRole"/> say which.</summary>
    RoleChanged,
    /// <summary>The person changed their password (every other device is signed out). Not told for the silent new hash at sign-in, and not for the first password of an invitation or a registration (that is the person joining).</summary>
    PasswordChanged,
    /// <summary>The person ended all their other devices ("sign out everywhere"; the device they did it on stays).</summary>
    SignedOutEverywhere,
}

/// <summary>What the hook is told: who, what kind, and for <see cref="PersonChangeKind.RoleChanged"/> the old and the new role (null for the other kinds).</summary>
public sealed record PersonChange(Guid PersonId, PersonChangeKind Kind, string? OldRole = null, string? NewRole = null);

/// <summary>
/// What an app registers to react when a person is blocked, unblocked, gets another role, changes the password or signs out everywhere (for example to drop its own caches or live connections of that person).
/// Register it as a singleton: <c>services.AddSingleton&lt;IPersonChanged, MyHook&gt;()</c>; any number may be registered, called in the order of registration, each once per change.
/// <para>
/// It is called AFTER the change was committed (and outside the lock that serialises changes of people, so a hook may call a change of a person itself). The change cannot be undone by the hook:
/// an exception is logged and neither undoes the change nor stops the other hooks nor changes the answer to the person who made it. The hook must be able to run again for the same change.
/// A change that failed or was refused (the last administrator, yourself) calls nothing; a role set to the one the person has calls nothing.
/// </para>
/// </summary>
public interface IPersonChanged
{
    Task ChangedAsync(PersonChange change, CancellationToken ct);
}

/// <summary>The one place that tells the hooks (so the services cannot differ).</summary>
public static class PersonChangedHooks
{
    /// <summary>
    /// Tells each hook once, in order. The change is done, so the request's token is NOT passed on (a client that left must neither fail the answer nor skip the later hooks): the hooks get <see cref="CancellationToken.None"/>.
    /// Any fault of a hook is logged and does not stop the others.
    /// </summary>
    public static async Task NotifyAsync(IEnumerable<IPersonChanged>? hooks, PersonChange change, ILogger log, CancellationToken ct = default)
    {
        if (hooks is null) return;
        foreach (var hook in hooks)
        {
            try { await hook.ChangedAsync(change, CancellationToken.None); }
            catch (Exception e) { log.LogWarning(e, "A hook of a person's change failed ({Hook}, {Kind}); the change stays.", hook.GetType().Name, change.Kind); }
        }
    }
}
