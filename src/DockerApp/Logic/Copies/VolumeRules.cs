using System.Text.RegularExpressions;

namespace DockerApp.Copies;

/// <summary>One place a volume is mounted: by which container, where in it, which folder of the volume it shows (null: all of it) and whether that container is a database that runs (what it keeps in its data folder is copied as a dump).</summary>
public sealed record VolumeMount(string Volume, string Container, string Target, string? Subpath, bool Database);

/// <summary>How a backup holds a volume (decision 207).</summary>
public enum VolumeHold
{
    /// <summary>Archived as it is.</summary>
    Whole,

    /// <summary>Only a database's data: the dump is its backup, the volume is not archived.</summary>
    Database,

    /// <summary>A database keeps folders in it and something else uses it too: archived without those folders.</summary>
    Rest,

    /// <summary>Not archived, and named with the reason.</summary>
    LeftOut,
}

/// <summary>How one volume is held: <see cref="Without"/> are the database's folders an archive leaves out (<see cref="VolumeHold.Rest"/>), <see cref="Reason"/> says why it is left out, <see cref="Inside"/> are folders others use inside a database's folder (not archived).</summary>
public sealed record VolumeUse(VolumeHold Hold, IReadOnlyList<string> Without, string? Reason = null, IReadOnlyList<string>? Inside = null);

/// <summary>
/// Which part of a volume is a database's own (decision 207). A volume is the database's alone only when EVERY mount of it, by every container (running or not), is a running database's data folder. When anything else mounts it, the rest is archived without the
/// database's folders (the subpaths it mounts there). A database that mounts such a volume WITHOUT a subpath leaves no folder to tell its files apart: copying a running database's files gives no usable copy, and putting such an archive back would write over the live
/// database. So that volume is left out and named. Pure; tested.
/// </summary>
public static partial class VolumeRules
{
    /// <summary>A stack whose running state could not be taken over before the set was made (decision 212).</summary>
    public const string RunningUnreadable = "running_unreadable";

    public const string DatabaseWhole = "database_whole", InDatabaseFolder = "in_database_folder", Unreadable = "unreadable", NotCovered = "not_covered";

    /// <summary>The reasons that are a gap a person should hear of (a stopped stack or a bind mount is named on the page only).</summary>
    public static bool IsGap(string reason) => reason is DatabaseWhole or InDatabaseFolder or Unreadable or NotCovered or RunningUnreadable;

    [GeneratedRegex(@"^[A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)*\z")] private static partial Regex PlainFolder();

    public static bool IsDataFolder(string target) =>
        target is "/var/lib/postgresql" or "/var/lib/mysql" || target.StartsWith("/var/lib/postgresql/", StringComparison.Ordinal) || target.StartsWith("/var/lib/mysql/", StringComparison.Ordinal);

    /// <summary>A subpath as a plain folder below the volume's root; null when it is the whole volume, or no plain name (then nothing is guessed: it goes into a command of a helper).</summary>
    public static string? Folder(string? subpath)
    {
        var folder = subpath?.Trim('/');
        return folder is { Length: > 0 and <= 200 } && PlainFolder().IsMatch(folder) && !folder.Split('/').Any(s => s is "." or "..") ? folder : null;
    }

    public static VolumeUse Of(IReadOnlyCollection<VolumeMount> mounts)
    {
        static bool Data(VolumeMount m) => m.Database && IsDataFolder(m.Target);
        var data = mounts.Where(Data).ToList();
        if (data.Count == 0) return new VolumeUse(VolumeHold.Whole, []);
        var others = mounts.Where(m => !Data(m)).ToList();
        if (others.Count == 0) return new VolumeUse(VolumeHold.Database, []);
        if (data.Any(m => Folder(m.Subpath) is null)) return new VolumeUse(VolumeHold.LeftOut, [], DatabaseWhole);
        var without = data.Select(m => Folder(m.Subpath)!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var inside = others.Select(m => Folder(m.Subpath)).OfType<string>().Where(s => without.Any(w => s.StartsWith(w + "/", StringComparison.Ordinal))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return new VolumeUse(VolumeHold.Rest, without, Inside: inside.Count == 0 ? null : inside);
    }
}

/// <summary>Who mounts which volume, for the volumes a running database mounts (any other volume is archived whole and needs no look). <paramref name="unreadable"/> are volumes a container mounts that Docker would not describe.</summary>
public sealed class VolumeLook(IReadOnlyList<VolumeMount> mounts, IReadOnlySet<string> unreadable)
{
    private readonly ILookup<string, VolumeMount> _mounts = mounts.ToLookup(m => m.Volume, StringComparer.Ordinal);

    public VolumeUse Use(string volume) => unreadable.Contains(volume) ? new VolumeUse(VolumeHold.LeftOut, [], VolumeRules.Unreadable) : VolumeRules.Of([.. _mounts[volume]]);

    /// <summary>The volumes this database container keeps its data in.</summary>
    public IEnumerable<string> DataOf(string container) => mounts.Where(m => m.Container == container && m.Database && VolumeRules.IsDataFolder(m.Target)).Select(m => m.Volume).Distinct(StringComparer.Ordinal);
}
