using Base.Core;
using Base.Data;

namespace Base.Accounts;

/// <summary>How a person came into the app (decision 401): the invitation was finished, the registration was finished (and, in the mode "approval", waits), an administrator approved it, or a person of the hub signed in for the first time and was made (<see cref="Hub"/>).</summary>
public enum JoinKind { InviteFinished, Registered, Approved, Hub }

/// <summary>
/// What the hook is told. <paramref name="Hint"/> is the short text the registration page carried (<c>/register?for=calendar</c>), checked only for its shape; the base gives it no meaning. <paramref name="InvitedBy"/> is the name of the person who made the invitation
/// (<see cref="JoinKind.InviteFinished"/>). <paramref name="Pending"/>: the person cannot sign in yet (registered, waiting for approval).
/// </summary>
public sealed record PersonJoined(Guid UserId, string Name, string Role, JoinKind Kind, string? InvitedBy, string? Hint, bool Pending);

/// <summary>
/// What an app registers to write its own rows when a person joins (decision 401; JulOS: the apps and the role of the person at the centre). It runs INSIDE the transaction of the change, so the person and the app's rows commit or roll back together:
/// <see cref="JoinedAsync"/> gets a view of that transaction (<see cref="SqlTx.Over"/>: it is never committed or disposed there), is called after the person's own rows changed and before the history line, and a failure (a throw, or an error it returns) undoes everything.
/// A throw is a bug and answers as one (500); an error result is a refusal with its words. Register it as a singleton: <c>services.AddSingleton&lt;IRegistrationHook, MyHook&gt;()</c>.
/// </summary>
public interface IRegistrationHook
{
    /// <summary>Asked before a registration begins (nothing is made yet): the app may refuse it, for example because the switch of the thing the person asks for is off. Null: go on. Not asked for an invitation.</summary>
    ValueTask<Error?> CanRegisterAsync(string? hint, CancellationToken ct) => ValueTask.FromResult<Error?>(null);

    /// <summary>The person joined; inside the transaction. Null: fine; an error: nothing of it is kept.</summary>
    ValueTask<Error?> JoinedAsync(SqlTx tx, PersonJoined joined, CancellationToken ct);
}
