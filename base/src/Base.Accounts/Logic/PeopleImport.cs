using Base.Core;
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
    public async Task<Result<Guid>> ImportAsync(string? name, string? legacyHash, string? role, bool blocked, CancellationToken ct = default)
    {
        var clean = PasswordPolicy.NormalizeUserName(name);
        if (clean is null) return Field("name", "account.name", "User name: 1 to 32 characters of a-z, 0-9, dot, dash and underscore.");
        if (!roles.Knows(role)) return Field("role", "people.role", "This role does not exist.");
        if (LegacyHashes.Store(legacyHash) is not { } stored) return Field("hash", "import.hash", "The hash is not an ASP.NET Core Identity version 3 hash (Base64).");
        if (await users.CreateImportedAsync(clean, stored, role!, blocked, clock.GetUtcNow(), ct) is not { } id) return Field("name", "people.name_taken", "This name is taken.");
        try { await audit.AddAsync(clean, "person.imported", null, blocked ? "blocked" : null, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The security history could not be written"); }
        log.LogInformation("People: {User} was imported with the role {Role}{Blocked}", clean, role, blocked ? " (blocked)" : "");
        return id;
    }
}
