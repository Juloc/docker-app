namespace Base.Web.Backup;

public enum BackupKind { Daily, Update }

/// <summary>One backup set (all the files of one run): its name, when it was made, and whether it is a daily one or one made before an update.</summary>
public sealed record BackupSet(string Name, DateTimeOffset Time, BackupKind Kind = BackupKind.Daily);

/// <summary>An app's own retention (decision 799): days kept, how many of the newest are always kept, and whether every set inside the window stays (true) or only the newest of each day (false).</summary>
public sealed record RetentionPolicy(int KeepDays = 30, int NewestKept = 3, bool EveryInWindow = false);

/// <summary>
/// Which backup sets to delete. A pure function. Kept: the newest <see cref="NewestKept"/> sets always; every set made within the last <see cref="KeepDays"/> days (up to <c>now</c>) that is the newest of its day (UTC);
/// every <see cref="BackupKind.Update"/> set within those days (an update set is kept as long as a daily one). A set dated after <c>now</c> is kept and counts for nothing else. Everything else goes: older sets, and the extra daily sets of a day beyond its newest.
/// </summary>
public static class BackupRetention
{
    public const int KeepDays = 30;
    public const int NewestKept = 3;

    public static IReadOnlyList<string> ToDelete(IEnumerable<BackupSet> sets, DateTimeOffset now) => ToDelete(sets, now, new RetentionPolicy());

    /// <summary>The same with the app's own <see cref="RetentionPolicy"/>; <c>KeepDays</c> or <c>NewestKept</c> below 1 throws.</summary>
    public static IReadOnlyList<string> ToDelete(IEnumerable<BackupSet> sets, DateTimeOffset now, RetentionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.KeepDays, 1, nameof(policy));
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.NewestKept, 1, nameof(policy));
        sets = sets.ToList();
        var future = sets.Where(s => s.Time > now).Select(s => s.Name).ToHashSet();     // a time after now is not trusted: never newest, never wins a day, never deleted, takes no slot
        var all = sets.Where(s => s.Time <= now).OrderByDescending(s => s.Time).ThenByDescending(s => s.Name, StringComparer.Ordinal).ToList();
        var keep = new HashSet<string>(all.Take(policy.NewestKept).Select(s => s.Name));
        var cutoff = now - TimeSpan.FromDays(policy.KeepDays);
        var days = new HashSet<DateOnly>();
        foreach (var s in all)
        {
            if (s.Time < cutoff) continue;
            // newest first: the first set seen of a day is its newest
            if (policy.EveryInWindow || days.Add(DateOnly.FromDateTime(s.Time.UtcDateTime)) || s.Kind == BackupKind.Update) keep.Add(s.Name);
        }
        return [.. all.Where(s => !keep.Contains(s.Name) && !future.Contains(s.Name)).Select(s => s.Name).OrderBy(n => n, StringComparer.Ordinal)];
    }
}
