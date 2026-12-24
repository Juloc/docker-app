using Base.Core;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>
/// The one way an app brings the people it already has into the base, once (decision 757): a name, the old password hash of ASP.NET Core Identity (the Base64 text of its table), a role and whether the person is blocked. There is no way back to a hash
/// and no setup link: the person's first sign-in with the old password moves the account over (<see cref="AccountService.BeginLoginAsync"/>: the hash becomes Argon2id, the authenticator is set up in the same sign-in). The name goes through the base's own check and a name that is
/// taken is refused, never changed on the way; so are a role the app does not know and a hash that is not an ASP.NET Core Identity version 3 hash. Nothing is created for a refused person. A blocked person is stored blocked and cannot sign in. The import is valid for <see cref="AccountOptions.ImportWindow"/> (<c>BaseAppOptions.ImportValidFor</c>): after that the person needs an invitation.
/// An app calls this from its own code (a start step, a tool), never from a page.
/// </summary>
public sealed class PeopleImport(UserStore users, AppRoles roles, AuditStore audit, TimeProvider clock, ILogger<PeopleImport> log)
{
    private static Error Field(string field, string code, string message) => new(ErrorKind.Invalid, code, message, new Dictionary<string, string> { [field] = code });

    /// <returns>The id of the new person, or the refusal: <c>account.name</c> (not a name the base allows), <c>people.name_taken</c>, <c>people.role</c>, <c>import.hash</c>.</returns>
    public Task<Result<Guid>> ImportAsync(string? name, string? legacyHash, string? role, bool blocked, CancellationToken ct = default) =>
        ImportAsync(name, legacyHash, role, blocked, null, static (_, _, _) => Task.CompletedTask, ct);

    /// <summary>
    /// The same, with what the app writes for the person in the SAME transaction (<paramref name="joined"/>, the way <see cref="IRegistrationHook"/> works): both commit or neither. A throw from it keeps nothing and reaches the caller.
    /// <paramref name="reference"/> is the app's own name for where the person comes from; <see cref="FindAsync"/> finds the person by it later.
    /// </summary>
    public async Task<Result<Guid>> ImportAsync(string? name, string? legacyHash, string? role, bool blocked, string? reference, Func<SqlTx, Guid, CancellationToken, Task> joined, CancellationToken ct = default)
    {
        var clean = PasswordPolicy.NormalizeUserName(name);
        if (clean is null) return Field("name", "account.name", "User name: 1 to 32 characters of a-z, 0-9, dot, dash and underscore.");
        if (!roles.Knows(role)) return Field("role", "people.role", "This role does not exist.");
        if (LegacyHashes.Store(legacyHash) is not { } stored) return Field("hash", "import.hash", "The hash is not an ASP.NET Core Identity version 3 hash (Base64).");
        var created = await users.CreateImportedAsync(clean, stored, role!, blocked, clock.GetUtcNow(), reference,
            (conn, tx, person, token) => joined(SqlTx.Over(conn, tx), person, token), ct);
        if (created is not { } id) return Field("name", "people.name_taken", "This name is taken.");
        try { await audit.AddAsync(clean, "person.imported", null, blocked ? "blocked" : null, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
        log.LogInformation("People: {User} was imported with the role {Role}{Blocked}", clean, role, blocked ? " (blocked)" : "");
        return id;
    }

    /// <summary>The person an import made for <paramref name="reference"/>, or who has not signed in yet and still holds exactly this old hash; null when there is none or more than one. Never found by name.</summary>
    public Task<Guid?> FindAsync(string reference, string? legacyHash, CancellationToken ct = default) =>
        users.FindImportedAsync(reference, LegacyHashes.Store(legacyHash) ?? "", ct);

    /// <summary>
    /// The old system's password of an imported person changed: the new old hash takes the place of the person's password, as at the import. Every session and remembered device ends; the next sign-in with that password
    /// replaces it by Argon2id. An authenticator the person set up stays. Only for a person an import made. False when the hash is not one the import takes, the person was not imported, is of the hub or an outside provider,
    /// is not active or blocked, or has no password (a passkey alone) and <paramref name="alsoWithoutPassword"/> is not set.
    /// </summary>
    public async Task<bool> ReplacePasswordAsync(Guid person, string? legacyHash, CancellationToken ct = default, bool alsoWithoutPassword = false)
    {
        if (LegacyHashes.Store(legacyHash) is not { } stored || await users.FindByIdAsync(person, ct) is not { } found) return false;
        if (!await users.ReplaceWithOldHashAsync(person, stored, clock.GetUtcNow(), alsoWithoutPassword, ct)) return false;
        try { await audit.AddAsync(found.Name, "password.replaced", null, null, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
        return true;
    }
}
