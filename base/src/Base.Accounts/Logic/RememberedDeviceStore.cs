using System.Security.Cryptography;
using System.Text;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The devices a person asked the sign-in to remember for 30 days (the table <c>remembered_devices</c>, migration 025, AUTH-18, decision 419). Of the token (256 random bits, in the person's cookie) only the SHA-256 is stored. A device is valid for exactly
/// <see cref="Lifetime"/> from the day it was made (not sliding) and only for the person it was made for: every look-up names the person (DATA-03), so another person's cookie finds nothing. At most <see cref="MaxPerPerson"/> per person; a new one pushes the oldest out.
/// </summary>
public sealed class RememberedDeviceStore(NpgsqlDataSource db)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    public const int MaxPerPerson = 10;

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>The list of a person for the account page, one statement the page's batch runs on the request's connection; never the hash. Only the person's own rows that have not run out.</summary>
    public const string ListSql = "select id, label, created_at, expires_at from remembered_devices where user_id = $1 and expires_at > now() order by created_at desc, id";

    public static RememberedDevice ReadRow(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.Time(2), r.Time(3));

    /// <summary>Remembers a device of the person and gives its token (the only place it stands). Removes what ran out and, beyond <see cref="MaxPerPerson"/>, the person's oldest (nobody is refused).</summary>
    public async Task<string> IssueAsync(Guid userId, string label, DateTimeOffset now, CancellationToken ct = default)
    {
        var token = SessionTokens.New();
        await db.InTransactionAsync(async (conn, tx) =>
        {
            // the person's row is locked first, so two sign-ins at the same moment do not both count nine and make eleven
            await conn.ExecAsync(tx, "select 1 from users where id = $1 for update", ct, userId);
            await conn.ExecAsync(tx, "delete from remembered_devices where user_id = $1 and expires_at < $2", ct, userId, now);
            await conn.ExecAsync(tx, "delete from remembered_devices where id in (select id from remembered_devices where user_id = $1 order by created_at desc, id offset $2)", ct, userId, MaxPerPerson - 1);
            await conn.ExecAsync(tx, "insert into remembered_devices (id, hash, user_id, label, created_at, expires_at) values ($1, $2, $3, $4, $5, $6)", ct, Ids.New(), Hash(token), userId, label, now, now + Lifetime);
        }, ct);
        return token;
    }

    /// <summary>
    /// Whether this token is a device of THIS person that has not run out; when it is, the time of its use is written. A token of another person, an unknown, an old or a forgotten one is false, all the same.
    /// </summary>
    public async Task<bool> UseAsync(string? token, Guid userId, DateTimeOffset now, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return false;
        return await db.ExecAsync("update remembered_devices set last_used = $3 where hash = $1 and user_id = $2 and expires_at > $3", ct, Hash(token), userId, now) == 1;
    }

    /// <summary>Forgets one device of the person. False when it is not one of theirs (the same answer for an id that does not exist).</summary>
    public async Task<bool> ForgetAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        await db.ExecAsync("delete from remembered_devices where user_id = $1 and id = $2", ct, userId, id) == 1;

    /// <summary>Forgets every device of the person: a changed password, a new authenticator, a block, "end all other devices".</summary>
    public Task<int> ForgetAllAsync(Guid userId, CancellationToken ct = default) =>
        db.ExecAsync("delete from remembered_devices where user_id = $1", ct, userId);

    /// <summary>Removes the devices that ran out (the purge worker, every hour).</summary>
    public Task<int> PurgeAsync(CancellationToken ct = default) => db.ExecAsync("delete from remembered_devices where expires_at < now()", ct);
}

/// <summary>A short, fixed-vocabulary name of a device from its user agent (decision 419): only words the program knows, never a piece of what the browser said, so the label can be shown and stored without trust.</summary>
public static class DeviceLabels
{
    /// <summary>The browser and the system a user agent names, each empty when unknown.</summary>
    public static (string Browser, string Os) Parse(string? userAgent)
    {
        var ua = userAgent ?? "";
        var os = ua.Contains("Android", StringComparison.Ordinal) ? "Android"
            : ua.Contains("iPhone", StringComparison.Ordinal) || ua.Contains("iPad", StringComparison.Ordinal) || ua.Contains("iPod", StringComparison.Ordinal) ? "iOS"
            : ua.Contains("Windows", StringComparison.Ordinal) ? "Windows"
            : ua.Contains("Mac OS X", StringComparison.Ordinal) || ua.Contains("Macintosh", StringComparison.Ordinal) ? "macOS"
            : ua.Contains("Linux", StringComparison.Ordinal) || ua.Contains("X11", StringComparison.Ordinal) ? "Linux" : "";
        var browser = ua.Contains("Firefox/", StringComparison.Ordinal) ? "Firefox"
            : ua.Contains("Edg/", StringComparison.Ordinal) ? "Edge"
            : ua.Contains("OPR/", StringComparison.Ordinal) ? "Opera"
            : ua.Contains("Chrome/", StringComparison.Ordinal) ? "Chrome"
            : ua.Contains("Safari/", StringComparison.Ordinal) ? "Safari" : "";
        return (browser, os);
    }

    /// <summary>"Firefox · Linux", "Firefox", "Linux" or an empty text (no word of a language: the page shows the label as it stands).</summary>
    public static string Of(string? userAgent)
    {
        var (browser, os) = Parse(userAgent);
        return browser.Length > 0 && os.Length > 0 ? browser + " · " + os : browser.Length > 0 ? browser : os;
    }
}
