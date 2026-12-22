namespace DockerApp.Copies;

/// <summary>One file of a pre-update point (decision 187): <c>db_own</c> the dump of a database of the stack's own database container (<see cref="Name"/> is its service), <c>db_shared</c> the dump of the stack's database on the shared server (the database's name),
/// <c>volume</c> the copy of a named volume (<see cref="CopyId"/> is its row in <c>copies</c>). A dump has its path in the backup folder, its size and its fingerprint.</summary>
public sealed record PointFile(Guid Id, string Kind, string Name, string? Engine, string? Path, long SizeBytes, string? Sha256, Guid? CopyId, string[]? Keep = null);

/// <summary>A pre-update point: the job that made it, the version that ran before and the one rolled out, and until when its files are kept.</summary>
public sealed record PointRow(Guid Id, string Job, string Stack, int VersionBefore, int VersionAfter, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? RemovedAt)
{
    public bool Usable(DateTimeOffset now) => RemovedAt is null && ExpiresAt > now;
}

/// <summary>A point with its files.</summary>
public sealed record Point(PointRow Row, IReadOnlyList<PointFile> Files);
