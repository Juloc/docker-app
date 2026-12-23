namespace Base.Accounts;

// The rows of the outside accounts (decision 367). Layer Data: records only. Every secret in them is opened by the store for server code and never goes into a response, a log or a history.

/// <summary>The installation's OAuth client of one provider, the secret opened. Server code only.</summary>
public sealed record OutsideClientRow(string ClientId, string ClientSecret)
{
    /// <summary>Never the secret (a record prints every field).</summary>
    public override string ToString() => $"OutsideClientRow {{ ClientId = {ClientId}, ClientSecret = ... }}";
}

/// <summary>A flow that is ready to finish: the code came back, the verifier and the code are opened. Only the session that began the flow gets it, once.</summary>
public sealed record OutsideFlowRow(Guid UserId, string Provider, string Verifier, string RedirectUri, string Code, string? ClientId = null)
{
    /// <summary>What the start asked for (decision 912): null = the default account's way, <see cref="OutsideFlowKind.Add"/> or <see cref="OutsideFlowKind.Reconnect"/>.</summary>
    public string? Kind { get; init; }

    /// <summary>The account a <see cref="OutsideFlowKind.Reconnect"/> is for.</summary>
    public Guid? AccountId { get; init; }

    /// <summary>The scopes asked in this flow, space between; null for a flow that does not say (the provider's own).</summary>
    public string? Scopes { get; init; }
}

/// <summary>The kinds of a flow of an app with several accounts.</summary>
public static class OutsideFlowKind
{
    public const string Add = "add", Reconnect = "reconnect";
}

public static class OutsideState
{
    public const string Connected = "connected", NeedsReconnect = "needs_reconnect";
}

/// <summary>The connection of a person at a provider with its tokens opened. Server code only (the token worker and the finish step); a token is never shown, logged or put in an address.</summary>
public sealed record OutsideAccountRow(Guid UserId, string Provider, string Label, string? RefreshToken, string? AccessToken, DateTimeOffset? AccessExpiresAt, string Scopes, string State, string? StateReason, DateTimeOffset ConnectedAt, DateTimeOffset? RejectedAt, long Generation, string? ClientId = null)
{
    public bool Usable => State == OutsideState.Connected && RefreshToken is { Length: > 0 };

    /// <summary>The number of this connection (decision 912): it stays through every new connect of the same account and ends with the disconnect.</summary>
    public Guid Id { get; init; }

    /// <summary>The account that every call without an id means.</summary>
    public bool IsDefault { get; init; }
}

/// <summary>What adding one more account did.</summary>
public enum OutsideAddResult { Added, Already, Full, NoClient }

/// <summary>The outcome of adding one more account; <paramref name="Id"/> is the new account, or the one that is there already.</summary>
public sealed record OutsideAdded(OutsideAddResult Result, Guid? Id);

/// <summary>What a person may be shown of a connection: never a token.</summary>
public sealed record OutsideAccountView(string Provider, bool Connected, string? Label, string[] Scopes, string State, string? StateReason, DateTimeOffset? ConnectedAt)
{
    /// <summary>The connection is on the hub's client (decision 892): a disconnect here only forgets it, so the page says <c>outside.disconnect_hub</c> before it.</summary>
    public bool HubClient { get; init; }

    /// <summary>The number of this connection (decision 912); null when there is none.</summary>
    public Guid? Id { get; init; }

    /// <summary>The account that every call without an id means.</summary>
    public bool IsDefault { get; init; }
}

/// <summary>A token waiting to be revoked at its provider, opened for the worker.</summary>
public sealed record OutsideRevokeRow(long Id, Guid UserId, string Provider, string Token, int Attempts)
{
    /// <summary>The client the token was made with; null for a row queued before migration 036 (it counts as the own client's).</summary>
    public string? ClientId { get; init; }

    /// <summary>The hub's own order to end its grant (decision 892): sent without asking whose client it is.</summary>
    public bool ByHub { get; init; }
}
