namespace Base.Accounts;

/// <summary>A file of a person as the table keeps it (<c>023_files.sql</c>). Never the path on disk: that is made from <see cref="Id"/> alone. <see cref="Links"/> is how many links of it are live (not revoked, not expired).</summary>
public sealed record StoredFile(Guid Id, Guid UserId, string OwnerKey, string Name, string MediaType, string DeclaredType, long Size, byte[] Sha256, DateTimeOffset CreatedAt, int Links = 0);

/// <summary>What a person has used of their space and what is allowed (the settings <c>files.quota_mb</c> and <c>files.max_mb</c>, in bytes).</summary>
public sealed record FileUse(long Used, long Quota, long MaxFile)
{
    public long Free => Math.Max(0, Quota - Used);
}

/// <summary>The files of a person (newest first, a limited page) and their use.</summary>
public sealed record FileList(IReadOnlyList<StoredFile> Files, FileUse Use);

/// <summary>A link of a file without its token (that is shown once, at the moment it is made).</summary>
public sealed record FileLinkRow(Guid Id, Guid FileId, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, int? MaxDownloads, int Downloads, DateTimeOffset? RevokedAt)
{
    /// <summary>Whether the link still opens at <paramref name="now"/>.</summary>
    public bool Live(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now && (MaxDownloads is null || Downloads < MaxDownloads);
}

/// <summary>The file with its links, for the page that shares it.</summary>
public sealed record FileWithLinks(StoredFile File, IReadOnlyList<FileLinkRow> Links);

/// <summary>What a person gets once, when a link is made: the token that makes the address (<c>/f/&lt;token&gt;</c>); only its hash is kept.</summary>
public sealed record NewFileLink(Guid Id, string Token, DateTimeOffset ExpiresAt);

/// <summary>What a new file is, after the bytes are in place and counted (see the upload door): written to the table by <c>SaveFile</c>.</summary>
public sealed record FileDraft(Guid Id, string OwnerKey, string Name, string MediaType, string DeclaredType, long Size, byte[] Sha256);
