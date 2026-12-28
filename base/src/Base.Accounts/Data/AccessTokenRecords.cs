namespace Base.Accounts;

// The records of the access tokens (1.3, layer Data). Nothing here holds a token or its hash except the one answer that shows a new token once.

/// <summary>The state of a token as a list shows it: live, past its end date, or taken back (revoked wins).</summary>
public static class AccessTokenState
{
    public const string Active = "active", Expired = "expired", Revoked = "revoked";
}

/// <summary>A token of the list: who it belongs to, its name, what it may, when it ends and when it was last used. Never the token, never its hash.</summary>
public sealed record AccessTokenRow(Guid Id, Guid PersonId, string PersonName, string Name, bool ReadOnly, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset ExpiresAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt, string State, string Scope = TokenScope.Tools);

/// <summary>A person a token can be made for (an active one).</summary>
public sealed record TokenPerson(Guid Id, string Name);

/// <summary>
/// What the page of the tokens shows: the tokens (an administrator sees everybody's, anyone else only their own), the people a token can be made for (an administrator: every active person; anyone else: themself)
/// and whether the caller may choose another person.
/// </summary>
public sealed record AccessTokenList(IReadOnlyList<AccessTokenRow> Tokens, IReadOnlyList<TokenPerson> People, bool MayChoosePerson);

/// <summary>
/// A new token: its name, how many days it lives (1 to 365), whether it is read only, and the person it is for (null: the caller). Another person only for an administrator.
/// </summary>
public sealed record NewAccessToken(string Name, int Days, bool ReadOnly, Guid? Person = null);

/// <summary>
/// The answer of a new token: the token itself, shown ONCE. Nothing else keeps it. <see cref="ToString"/> never prints it, so a log line that names the answer cannot leak it.
/// </summary>
public sealed record AccessTokenCreated(Guid Id, string Token, string Name, DateTimeOffset ExpiresAt, bool ReadOnly, string PersonName)
{
    public override string ToString() => $"AccessTokenCreated {{ Id = {Id}, Name = {Name} }}";
}

/// <summary>A live key of the caller's own, of one scope (<see cref="ListOwnKeys"/>): never the key, never its hash.</summary>
public sealed record OwnKey(Guid Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? LastUsedAt);

/// <summary>The caller's own live keys of one scope.</summary>
public sealed record OwnKeyList(IReadOnlyList<OwnKey> Keys);

/// <summary>A new key of the caller's own: a scope of the app, the name (usually the computer) and how many days it lives (1 to 365).</summary>
public sealed record NewOwnKey(string Scope, string Name, int Days);
