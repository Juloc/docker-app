namespace Base.Accounts;

// Shares of one named thing with one person (decision 907).

/// <summary>A share the caller made. <see cref="PersonName"/> is null while the share gives nothing (one of the two is not active): a name is told only within the own groups.</summary>
public sealed record MyShare(Guid Person, string? PersonName, string Kind, string Item, bool MayWrite, DateTimeOffset CreatedAt);

/// <summary>A share with the caller that holds now: whose thing it is and what the caller may do.</summary>
public sealed record SharedWithMe(Guid Owner, string OwnerName, string Kind, string Item, bool MayWrite, DateTimeOffset CreatedAt);
