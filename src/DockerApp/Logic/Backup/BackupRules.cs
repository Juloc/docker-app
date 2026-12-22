using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Base.Web.Backup;

namespace DockerApp.Backup;

/// <summary>One file of a set as the manifest tells of it: the file on the target (encrypted), what it is, and the size and the SHA-256 of the PLAIN content.</summary>
public sealed record ManifestFile(string File, string Kind, string? Stack, string Part, long Size, string Sha256, string? Engine = null, [property: JsonPropertyName("changed_while_read")] bool ChangedWhileRead = false, IReadOnlyList<string>? Without = null, IReadOnlyList<string>? Skip = null);

/// <summary>Something the set does NOT hold, and why (<c>bind_mount</c>, <c>no_dump_engine</c>): never silently left out.</summary>
public sealed record SkippedItem(string Item, string Reason);

/// <summary>The manifest of a set (decision 188): written last, so a set without one is incomplete. It is itself encrypted like every other file of the set.</summary>
public sealed record Manifest(string Set, DateTimeOffset Time, string App, string Kind, IReadOnlyList<ManifestFile> Files, IReadOnlyList<SkippedItem>? Skipped = null);

/// <summary>The rules of the machine backup that need no machine (decision 188): names of sets and files, the key wrap format, the manifest, the stack the test restore takes next, the major version a dump needs.</summary>
public static partial class BackupRules
{
    /// <summary>How the backup key is wrapped by the recovery key. Its own format; it never changes once files exist.</summary>
    public static readonly KeyWrapFormat WrapFormat = new("DOCKER-KEY-WRAP 1", "docker-key-wrap-v1");

    public const string ManifestFileName = "manifest.enc", KeyFileName = "key.wrapped";
    public const string KindDaily = "daily", KindManual = "manual";

    /// <summary>The stack name under which the databases and volumes that belong to no Compose project are kept (a plain container, a volume made by hand).</summary>
    public const string LooseStack = "no-project";

    /// <summary>A failed daily run is tried again at most this often inside the catch-up window.</summary>
    public static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(60);

    /// <summary>Whether a scheduled daily try is made again after one that ended with <paramref name="lastError"/>: not after <c>backup_space</c> (room does not come back within the hour; a person can press "Back up now"), after any other failure yes.</summary>
    public static bool RetryHelps(string? lastError) => lastError != "backup_space";

    /// <summary>Whether a run leaves the NAS asleep: only a retry (a scheduled daily try after an earlier try of the same due moment) after the NAS refused with <c>nas_quiet_hours</c> or <c>nas_daily_cap</c>, which an hour later does not change. The first try and a person's run always ask.</summary>
    public static bool SkipNas(bool retry, string? nasLastCode) => retry && nasLastCode is "nas_quiet_hours" or "nas_daily_cap";

    /// <summary>Whether a folder row takes the set: only the made-up disk of the demo (<c>DOCKER_DEMO_DISK</c>, set by dev/demo.sh alone and never on a real machine), so the demo's runs end good without a NAS. Every other folder on this machine takes no set (addendum 8).</summary>
    public static bool FolderTakesSet(TargetRow row, string? demoDisk) =>
        row.Kind == "folder" && !string.IsNullOrWhiteSpace(demoDisk) && Path.IsPathFullyQualified(demoDisk) && string.Equals(Path.TrimEndingDirectorySeparator(row.Path), Path.TrimEndingDirectorySeparator(demoDisk), StringComparison.Ordinal);

    /// <summary>The kinds of files in a set.</summary>
    public const string DbOwn = "db_own", DbShared = "db_shared", DbGlobals = "db_globals", Volume = "volume", Stacks = "stacks";

    /// <summary>The archive of an import root (decision 210): the compose and environment files of stacks kept in a folder of the machine. Its part is the folder's path on the host.</summary>
    public const string Folders = "folders";

    [GeneratedRegex(@"^set-(\d{8})-(\d{6})-(daily|manual)\z")] private static partial Regex SetPattern();
    [GeneratedRegex(@"[^A-Za-z0-9_-]")] private static partial Regex Unsafe();
    [GeneratedRegex(@"\b(1[0-9]|[2-9][0-9])\.[0-9]+ \(")] private static partial Regex ServerVersion();

    /// <summary>Makes a folder only its owner may enter (mode 0700).</summary>
    public static void PrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public static string SetName(DateTimeOffset time, string kind) => "set-" + time.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + kind;

    /// <summary>The time and the kind of a set's name; null when the name is no set of ours.</summary>
    public static (DateTimeOffset Time, string Kind)? ParseSet(string name)
    {
        if (SetPattern().Match(name) is not { Success: true } m) return null;
        return DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
            ? (new DateTimeOffset(t, TimeSpan.Zero), m.Groups[3].Value) : null;
    }

    public static BackupSet AsRetentionSet(string name) => ParseSet(name) is { } p ? new BackupSet(name, p.Time, BackupKind.Daily) : throw new ArgumentException("Not a set name.", nameof(name));

    /// <summary>The name of an encrypted file on the target: a number (so two names never meet), what it is and a cleaned part of the name, always a plain name a folder target accepts.</summary>
    public static string FileName(int number, string kind, string? stack, string part)
    {
        var words = Unsafe().Replace(string.Join('-', new[] { kind, stack, part }.Where(s => !string.IsNullOrEmpty(s))), "_");
        if (words.Length > 100) words = words[..100];
        return number.ToString("D3", CultureInfo.InvariantCulture) + "-" + words + ".enc";
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static byte[] WriteManifest(Manifest m) => JsonSerializer.SerializeToUtf8Bytes(m, Json);

    public static Manifest? ReadManifest(byte[] bytes)
    {
        try { return JsonSerializer.Deserialize<Manifest>(bytes, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>The stack after <paramref name="last"/> in the list (sorted, round robin); the first when there is no last or it is gone; null for an empty list.</summary>
    public static string? NextStack(IEnumerable<string> stacks, string? last)
    {
        var sorted = stacks.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (sorted.Count == 0) return null;
        return sorted.FirstOrDefault(s => last is not null && string.CompareOrdinal(s, last) > 0) ?? sorted[0];
    }

    /// <summary>The major version of the server a custom-format dump came from, read from the text in the header of the file (the server's version and pg_dump's, as <c>17.5 (Debian 17.5-1)</c>); null when it is not found.</summary>
    public static int? DumpMajor(ReadOnlySpan<byte> header)
    {
        var text = Encoding.Latin1.GetString(header[..Math.Min(header.Length, 1024)]);
        return ServerVersion().Match(text) is { Success: true } m && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major) ? major : null;
    }

    // ---- the clock

    public static readonly TimeOnly DefaultAt = new(3, 30);

    /// <summary>The time of day of the daily backup from <c>DOCKER_BACKUP_AT</c> (<c>HH:mm</c>); the default (a quiet hour) when it is empty or wrong.</summary>
    public static TimeOnly At(string? text) => TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : DefaultAt;

    private static DateTimeOffset Local(DateOnly day, TimeOnly at, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(at, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);                        // the hour that does not exist when the clock goes forward
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }

    /// <summary>The newest moment at or before <paramref name="now"/> at which the daily backup was due (that time of day in the zone).</summary>
    public static DateTimeOffset LastDue(DateTimeOffset now, TimeZoneInfo zone, TimeOnly at)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var due = Local(today, at, zone);
        return due <= now ? due : Local(today.AddDays(-1), at, zone);
    }

    /// <summary>The next moment after <paramref name="now"/> at which the daily backup is due.</summary>
    public static DateTimeOffset NextDue(DateTimeOffset now, TimeZoneInfo zone, TimeOnly at)
    {
        var last = LastDue(now, zone, at);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(last, zone).DateTime).AddDays(1);
        return Local(day, at, zone);
    }

    /// <summary>How long after its time a missed daily backup is still made up (the app was down at that hour).</summary>
    public static readonly TimeSpan CatchUp = TimeSpan.FromHours(6);

    /// <summary>The image of the throw-away server for a dump: the same major version, or the newest one known when the header does not say (a newer pg_restore reads an older dump).</summary>
    public const int NewestMajor = 18;

    public static string PostgresTag(int? major) => (major is >= 10 and <= 99 ? major.Value : NewestMajor).ToString(CultureInfo.InvariantCulture);
}
