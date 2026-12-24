using System.Text.RegularExpressions;
using DockerApp.Drift;

namespace DockerApp.Stacks;

/// <summary>
/// The engine and the major version of a database image (decision 221), pure. A database of another major cannot read the data of the present one (Postgres refuses it; the others upgrade it in place with no way back), so no roll-out moves a database
/// across majors. The names are the last part of the repository, exactly; Postgres relatives say their Postgres major as <c>pg18</c>. <see cref="Major"/> is null when the reference does not say it (<c>latest</c>, no tag, a fingerprint alone).
/// </summary>
public sealed partial record DatabaseImage(string Engine, string? Major)
{
    [GeneratedRegex(@"(?:^|[-._])pg([0-9]{1,3})")] private static partial Regex PgWord();
    [GeneratedRegex(@"^v?([0-9]{1,8})(?:\.([0-9]{1,8}))?")] private static partial Regex Leading();

    /// <summary>The database of an image reference, or null when the name is no database's.</summary>
    public static DatabaseImage? Of(string? image)
    {
        if (string.IsNullOrEmpty(image)) return null;
        var reference = image.Split('@')[0];
        var last = reference[(reference.LastIndexOf('/') + 1)..];
        var colon = last.IndexOf(':');
        var (name, tag) = colon < 0 ? (last.ToLowerInvariant(), "") : (last[..colon].ToLowerInvariant(), last[(colon + 1)..]);
        var engine = name switch
        {
            "postgres" or "postgresql" or "postgis" or "pgvector" or "timescaledb" or "timescaledb-ha" or "pgvecto-rs" or "vchord-postgres" or "paradedb" => "postgres",
            "mysql" or "mysql-server" or "percona" or "percona-server" => "mysql",
            "mariadb" => "mariadb",
            "mongo" or "mongodb" or "mongodb-community-server" => "mongo",
            "redis" or "redis-stack" or "redis-stack-server" => "redis",
            "valkey" => "valkey",
            _ => null,
        };
        return engine is null ? null : new DatabaseImage(engine, MajorOf(engine, name, tag));
    }

    private static string? MajorOf(string engine, string name, string tag)
    {
        if (engine == "postgres")
        {
            if (PgWord().Match(tag) is { Success: true } pg) return pg.Groups[1].Value;
            if (name is not ("postgres" or "postgresql" or "postgis")) return null;      // the leading numbers of the others are the extension's
        }
        if (Leading().Match(tag) is not { Success: true } m) return null;
        var first = m.Groups[1].Value;
        // Postgres before 10 counted its major with two numbers
        return engine == "postgres" && first.Length == 1 && m.Groups[2].Success ? first + "." + m.Groups[2].Value : first;
    }

    /// <summary>
    /// Whether the data of a database that runs <paramref name="from"/> can be used by <paramref name="to"/> as it is: <paramref name="from"/> is no database, the two are the same reference, or both say the same engine and major. A major that cannot be
    /// told and another reference is no.
    /// </summary>
    public static bool Keeps(string from, string to)
    {
        if (Of(from) is not { } a) return true;
        if (from == to || from.Contains('@') == to.Contains('@') && DriftRules.SameImage(from, to)) return true;
        return Of(to) is { Major: not null } b && a.Engine == b.Engine && a.Major == b.Major;
    }
}

/// <summary>
/// A database that is there now and keeps data: its service, the image it runs (or, with nothing running, the stored one), whether it runs well, the volumes it mounts, and, for putting an earlier version back, the image it had before its last move
/// to another major.
/// </summary>
public sealed record DatabaseNow(string Service, string Image, bool RunsWell, IReadOnlyList<string> Volumes, string? ImageBefore = null);

/// <summary>The wall against a move of a database to another major (decision 221), pure.</summary>
public static class DatabaseRules
{
    /// <summary>
    /// The service whose database a roll-out of <paramref name="target"/> (the image of each service) would move to another major, or null. A service that is renamed is found by a volume it mounts (<paramref name="mountsOf"/>: the volumes, with their full
    /// names, a service of the target mounts). Putting an <paramref name="earlier"/> version back may go to the major before the last move while the database does not run well: the data is that major's still.
    /// </summary>
    public static string? Moved(IReadOnlyList<DatabaseNow> now, IReadOnlyDictionary<string, string> target, Func<string, IReadOnlyList<string>> mountsOf, bool earlier)
    {
        foreach (var d in now)
        {
            var to = target.ContainsKey(d.Service) ? d.Service
                : target.Keys.FirstOrDefault(s => now.All(n => n.Service != s) && mountsOf(s).Intersect(d.Volumes, StringComparer.Ordinal).Any());
            if (to is null) continue;                                               // the database leaves the file: its volume stays as it is
            if (DatabaseImage.Keeps(d.Image, target[to])) continue;
            if (earlier && !d.RunsWell && d.ImageBefore is { } before && DatabaseImage.Keeps(before, target[to])) continue;
            return d.Service;
        }
        return null;
    }

    /// <summary>The services of <paramref name="now"/> whose image in the target says no major and no fingerprint: fetching it again could bring another major, so a roll-out does not pull it.</summary>
    public static IReadOnlySet<string> NotPulled(IReadOnlyList<DatabaseNow> now, IReadOnlyDictionary<string, string> target) =>
        now.Where(d => target.TryGetValue(d.Service, out var image) && !image.Contains('@') && DatabaseImage.Of(image) is { Major: null }).Select(d => d.Service).ToHashSet(StringComparer.Ordinal);
}
