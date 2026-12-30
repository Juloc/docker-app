using System.Security.Cryptography;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>The rules of the files that need no database (FILE-01 to FILE-05): the limits of the settings, the shape of an owner key and of a link token.</summary>
public static class FileRules
{
    public const string MaxMbKey = "files.max_mb", QuotaMbKey = "files.quota_mb";

    /// <summary>The settings and their defaults, in megabytes (1 MB is 1 048 576 bytes). The largest file may not be larger than the space of a person.</summary>
    public const int DefaultMaxMb = 50, DefaultQuotaMb = 2048, MaxMbLimit = 1024, QuotaMbLimit = 1_048_576;

    /// <summary>A person keeps at most this many files at once (live, not deleted): a quota of small files would otherwise be a quota of rows.</summary>
    public const int MaxFilesPerPerson = 10_000;

    /// <summary>A file has at most this many live links: a link is cheap, a hundred of them for one file is a mistake.</summary>
    public const int MaxLinksPerFile = 20;

    /// <summary>The days a new link lives when nobody chose, the least and the most (FILE-04).</summary>
    public const int DefaultLinkDays = 7, MaxLinkDays = 90, MaxLinkDownloads = 10_000;

    /// <summary>How long a deleted file stays in the bin before the bytes go (decision 484): the Undo of the toast and a person who deleted by mistake have this long.</summary>
    public static readonly TimeSpan PurgeAfter = Base.Data.Bin.Keep;

    public static long Bytes(int mb) => mb * 1024L * 1024L;

    /// <summary>The app's label of what a file belongs to: empty, or <c>kind:id</c> (letters, digits, <c>_</c> and <c>-</c>, at most 40 and 64 characters). Never a path, never markup.</summary>
    public static bool OwnerKeyOk(string? key)
    {
        if (string.IsNullOrEmpty(key)) return true;
        var colon = key.IndexOf(':');
        if (colon < 1 || colon > 40 || key.Length - colon - 1 is < 1 or > 64) return false;
        foreach (var (c, i) in key.Select((c, i) => (c, i)))
            if (i != colon && !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return false;
        return true;
    }

    /// <summary>A link token is 32 random bytes as base64url: exactly 43 characters of <c>A-Z a-z 0-9 - _</c>. Anything else cannot be one (the door answers it as an unknown one without asking the database).</summary>
    public static bool TokenShape(string? token) => token is { Length: TokenLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public const int TokenLength = 43;

    /// <summary>A new token (256 random bits) and its hash, the only part that is stored.</summary>
    public static (string Token, byte[] Hash) NewToken()
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (token, HashOf(token));
    }

    public static byte[] HashOf(string token) => SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(token));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// The files and their links of the people (migration <c>023</c>, decision 407). A row belongs to one person and every statement names that person (DATA-03): an id that is not the caller's is "not found". The one reach beyond it is
/// <see cref="ReadAnySql"/>, which the service uses only to hand a file to a rule the APP wrote (an <c>IFileAccess</c>: the app's own explicit share, DATA-03), and <see cref="TakeLinkAsync"/>, which the public door uses with the hash of a token.
/// Writes take the transaction of the write that calls (SVC-01). The store never touches the bytes on disk.
/// </summary>
public static class FileStore
{
    private const string Columns = "f.id, f.user_id, f.owner_key, f.name, f.media_type, f.declared_type, f.size, f.sha256, f.created_at";

    public static StoredFile ReadRow(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt64(6), r.GetFieldValue<byte[]>(7), r.Time(8));

    /// <summary>The newest files of a person, all or those of one owner key (<c>$2</c>, null for all), with how many live links each has (<c>$3</c> is the time now). <c>$4</c> is the limit.</summary>
    public const string ListSql = $"""
        select {Columns}, (select count(*) from file_links l where l.file_id = f.id and l.user_id = f.user_id and l.revoked_at is null and l.expires_at > $3 and (l.max_downloads is null or l.downloads < l.max_downloads))
        from files f
        where f.user_id = $1 and f.deleted_at is null and ($2::text is null or f.owner_key = $2)
        order by f.created_at desc, f.id limit $4
        """;

    public static StoredFile ReadListed(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt64(6), r.GetFieldValue<byte[]>(7), r.Time(8), (int)r.GetInt64(9));

    public const string UsedSql = "select coalesce(sum(size), 0), count(*) from files where user_id = $1 and deleted_at is null";

    /// <summary>One live file of the person.</summary>
    public const string ReadSql = $"select {Columns} from files f where f.id = $1 and f.user_id = $2 and f.deleted_at is null";

    /// <summary>One live file by its id alone: for a rule the app wrote (its own explicit share). Never used without such a rule.</summary>
    public const string ReadAnySql = $"select {Columns} from files f where f.id = $1 and f.deleted_at is null";

    /// <summary>The links of one file of the person, newest first.</summary>
    public const string LinksSql = """
        select id, file_id, created_at, expires_at, max_downloads, downloads, revoked_at
        from file_links where file_id = $1 and user_id = $2 order by created_at desc limit 50
        """;

    public static FileLinkRow ReadLink(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetGuid(1), r.Time(2), r.Time(3), r.IsDBNull(4) ? null : r.GetInt32(4), r.GetInt32(5), r.IsDBNull(6) ? null : r.Time(6));

    /// <summary>
    /// Writes the row of a file whose bytes are in place. The write takes a lock per person first, so two uploads of one person that run together cannot both pass the quota (the streaming check of the door is early, this is the one that holds); the count of files
    /// and the space are read after the lock. Returns null when it is stored, else the code of the limit: <c>files.quota</c> or <c>files.too_many</c>.
    /// </summary>
    public static async ValueTask<string?> InsertAsync(SqlTx tx, Guid person, FileDraft d, long quotaBytes, DateTimeOffset now, CancellationToken ct)
    {
        await tx.ExecAsync("select pg_advisory_xact_lock(hashtextextended('files:' || $1::text, 0))", ct, person);
        var used = (await tx.QueryAsync(UsedSql, static r => (Used: r.GetInt64(0), Count: r.GetInt64(1)), ct, person))[0];
        if (used.Used + d.Size > quotaBytes) return "files.quota";
        if (used.Count >= FileRules.MaxFilesPerPerson) return "files.too_many";
        await tx.ExecAsync("""
            insert into files (id, user_id, owner_key, name, media_type, declared_type, size, sha256, created_at) values ($1, $2, $3, $4, $5, $6, $7, $8, $9)
            """, ct, d.Id, person, d.OwnerKey, d.Name, d.MediaType, d.DeclaredType, d.Size, d.Sha256, now);
        return null;
    }

    /// <summary>Soft-deletes a file of the person; its links stop opening at once (the door joins the file). False: no such live file of theirs.</summary>
    public static async ValueTask<bool> DeleteAsync(SqlTx tx, Guid person, Guid id, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("update files set deleted_at = $3 where id = $1 and user_id = $2 and deleted_at is null", ct, id, person, now) == 1;

    /// <summary>Takes a file of the person out of the bin (the Undo of the toast), within <see cref="FileRules.PurgeAfter"/>; its links open again. False: no such file of theirs, or it is live, or too old.</summary>
    public static ValueTask<bool> RestoreAsync(SqlTx tx, Guid person, Guid id, DateTimeOffset now, CancellationToken ct) => Base.Data.Bin.RestoreAsync(tx, "files", id, person, now, ct);

    /// <summary>Makes a link of a live file of the person. Null: no such file, or it has <see cref="FileRules.MaxLinksPerFile"/> live links already.</summary>
    public static async ValueTask<Guid?> AddLinkAsync(SqlTx tx, Guid person, Guid file, byte[] hash, DateTimeOffset now, DateTimeOffset expires, int? maxDownloads, CancellationToken ct)
    {
        var live = await tx.QueryAsync("""
            select (select count(*) from file_links where file_id = $1 and user_id = $2 and revoked_at is null and expires_at > $3)
            from files where id = $1 and user_id = $2 and deleted_at is null
            """, static r => r.GetInt64(0), ct, file, person, now);
        if (live.Count == 0 || live[0] >= FileRules.MaxLinksPerFile) return null;
        var id = Guid.NewGuid();
        await tx.ExecAsync("insert into file_links (id, file_id, user_id, token_hash, created_at, expires_at, max_downloads) values ($1, $2, $3, $4, $5, $6, $7)", ct, id, file, person, hash, now, expires, maxDownloads);
        return id;
    }

    /// <summary>Takes a link back; the id of its file, null when the person has no such live link.</summary>
    public static async ValueTask<Guid?> RevokeLinkAsync(SqlTx tx, Guid person, Guid link, DateTimeOffset now, CancellationToken ct)
    {
        var done = await tx.QueryAsync("update file_links set revoked_at = $3 where id = $1 and user_id = $2 and revoked_at is null returning file_id", static r => r.GetGuid(0), ct, link, person, now);
        return done.Count == 1 ? done[0] : null;
    }

    /// <summary>
    /// The public door's one statement (FILE-04): finds the link by the hash of its token and counts the request (every request, a ranged or resumed one too) in the SAME statement, so two requests at the limit cannot both be served. It opens only while the link is not revoked and not expired, has downloads left, its file is
    /// live and its person is active; everything else gives null, and the door cannot tell why. The row it returns is the file only (name, type, size, hash), never the person.
    /// </summary>
    public static async ValueTask<StoredFile?> TakeLinkAsync(NpgsqlDataSource db, byte[] hash, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.QueryAsync($"""
            update file_links l set downloads = l.downloads + 1
            from files f, users u
            where l.token_hash = $1 and l.revoked_at is null and l.expires_at > $2 and (l.max_downloads is null or l.downloads < l.max_downloads)
              and f.id = l.file_id and f.user_id = l.user_id and f.deleted_at is null and u.id = f.user_id and u.state = 'active' and u.hub_ended_at is null
            returning {Columns}
            """, ReadRow, ct, hash, now);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>The files whose purge time has come (deleted before <c>$1</c>), oldest first, a limited batch.</summary>
    public const string PurgeListSql = "select id from files where deleted_at is not null and deleted_at < $1 order by deleted_at limit $2";

    public static async Task<List<Guid>> PurgeCandidatesAsync(NpgsqlDataSource db, DateTimeOffset before, int limit, CancellationToken ct) =>
        await db.QueryAsync(PurgeListSql, static r => r.GetGuid(0), ct, before, limit);

    /// <summary>Removes the rows of files whose bytes are gone (their links go with them).</summary>
    public static async Task<int> RemoveRowsAsync(NpgsqlDataSource db, Guid[] ids, CancellationToken ct) =>
        await db.ExecAsync("delete from files where id = any($1) and deleted_at is not null", ct, ids);

    /// <summary>Which of these ids still have a row (live or deleted): what the sweep of the disk asks before it removes a file nobody knows.</summary>
    public static async Task<HashSet<Guid>> KnownAsync(NpgsqlDataSource db, Guid[] ids, CancellationToken ct) =>
        [.. await db.QueryAsync("select id from files where id = any($1)", static r => r.GetGuid(0), ct, ids)];

    /// <summary>Links that ran out long ago are no use to anybody: removed with the purge, after a month (the history of the account has the lines of their making).</summary>
    public static async Task<int> PurgeLinksAsync(NpgsqlDataSource db, DateTimeOffset before, CancellationToken ct) =>
        await db.ExecAsync("delete from file_links where (expires_at < $1) or (revoked_at is not null and revoked_at < $1)", ct, before);
}
