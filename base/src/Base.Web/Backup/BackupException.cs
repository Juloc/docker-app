namespace Base.Web.Backup;

/// <summary>A fault of a backup file with a stable code: <see cref="Corrupt"/> (a tag did not check: changed, swapped, reordered, wrong key), <see cref="Truncated"/> (the end is missing), <see cref="Format"/> (not a file of this format or version).</summary>
public sealed class BackupException(string code, string message) : Exception(message)
{
    public const string Corrupt = "backup_corrupt";
    public const string Truncated = "backup_truncated";
    public const string Format = "backup_format";

    public string Code { get; } = code;
}

/// <summary>A failure of a backup target with a code and a detail a person can read, never a credential.</summary>
public sealed class BackupTargetException(string code, string detail) : Exception(detail)
{
    public string Code { get; } = code;
}
