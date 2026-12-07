namespace DockerApp.Copies;

/// <summary>The rules of the copies, pure (decisions 62 and 69): how a file is named, for how long it is kept, when the disk says no and when it is a warning.</summary>
public static class CopyRules
{
    public const int DefaultKeepDays = 7, MinKeepDays = 1, MaxKeepDays = 90, WarnPercent = 80;
    public const string KeepDaysKey = "copies.keepDays";

    /// <summary>The room a copy leaves free on top of the size of the volume (the archive is a little bigger than its files when they do not shrink).</summary>
    public const long Margin = 64L * 1024 * 1024;

    /// <summary>The room wanted for a volume whose size Docker did not count: one gigabyte.</summary>
    public const long UnknownSize = 1024L * 1024 * 1024;

    /// <summary>The file of a volume's copy: the name of the volume, the moment and the first eight characters of the copy's id. The name passed the pattern for a name, so it holds no separator.</summary>
    public static string FileName(string volume, DateTimeOffset at, Guid id) => $"vol-{volume}-{at.UtcDateTime:yyyyMMdd-HHmmss}-{id.ToString("N")[..8]}.tar.gz";

    /// <summary>Whether a copy of this size fits in the room that is left; a size that is not known (below 0) needs <see cref="UnknownSize"/>.</summary>
    public static bool Fits(long sizeBytes, long freeBytes) => freeBytes >= (sizeBytes < 0 ? UnknownSize : sizeBytes + Margin);

    public static int UsedPercent(long total, long free) => total <= 0 ? 0 : (int)Math.Clamp(Math.Round(100.0 * (total - free) / total), 0, 100);

    public static int ClampKeepDays(int days) => Math.Clamp(days, MinKeepDays, MaxKeepDays);

    /// <summary>The words of a file the app made (and so may remove): <c>vol-&lt;name&gt;-&lt;date&gt;-&lt;id&gt;.tar.gz</c>.</summary>
    public static bool IsCopyFile(string fileName) =>
        fileName.StartsWith("vol-", StringComparison.Ordinal) && fileName.EndsWith(".tar.gz", StringComparison.Ordinal) && fileName.Length <= 200
        && fileName.All(ch => ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '.' or '-');

    /// <summary>The days a copy is kept, from the stored settings of the installation (the JSON of the setting by key); the default when none is stored or it is not a number.</summary>
    public static int KeepDays(IReadOnlyDictionary<string, string> stored) =>
        stored.TryGetValue(KeepDaysKey, out var json) && int.TryParse(json, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var days) ? ClampKeepDays(days) : DefaultKeepDays;
}
