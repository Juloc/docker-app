namespace Base.Accounts;

// What the passkeys' logic takes and gives (layer Data).

/// <summary>A passkey for the list of the account: never the key, never the credential id.</summary>
public sealed record PasskeyRow(Guid Id, string Name, bool Synced, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt);

/// <summary>What the check of a passkey needs of the store.</summary>
public sealed record PasskeyKey(Guid Id, Guid UserId, byte[] CredentialId, byte[] PublicKey, long SignCount);

/// <summary>A challenge that was used up: what it was issued for and to whom.</summary>
public sealed record PasskeyChallengeRow(string Purpose, Guid? UserId, Guid? SessionId);

/// <summary>A passkey that was just made, as the check of a registration gives it.</summary>
public sealed record PasskeyNew(byte[] CredentialId, byte[] PublicKey, uint Counter, Guid Aaguid, bool BackupEligible, bool BackedUp);

/// <summary>A passed sign-in: the credential id, the new counter and the backup flag.</summary>
public sealed record PasskeyProof(byte[] CredentialId, uint Counter, bool BackedUp);

/// <summary>The options a browser needs for one ceremony, as text (the JSON of the library); the script turns the base64url members into bytes.</summary>
public sealed record PasskeyOptions(string Json);

/// <summary>What a script sends when it has the browser's answer: the credential as JSON text, for a registration the name the person gave, for a sign-in where to go on (a path of this server; the door drops anything else).</summary>
public sealed record PasskeyAnswer(string Credential, string? Name = null, string? Next = null);

/// <summary>The passkey that a registration made: what the page of the account shows of it.</summary>
public sealed record PasskeyAdded(Guid Id, string Name);

/// <summary>The input of the two pages that act on one passkey: its id (a route value) and, for a rename, the new name.</summary>
public sealed record PasskeyRename(Guid Id, string? Name);

/// <summary>The check of a passkey was refused. <see cref="Clone"/>: the counter did not grow (a suspected copy). The text is for the log, never for the person.</summary>
public sealed class PasskeyRejectedException(string reason, bool clone = false) : Exception(reason)
{
    public bool Clone { get; } = clone;
}

/// <summary>An invitation finished with a passkey (decision 788): the person is signed in, and the recovery codes are shown once (AUTH-07).</summary>
public sealed record InvitedByPasskey(SignedIn Done, string[] Recovery);
