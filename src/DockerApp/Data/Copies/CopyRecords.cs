using System.Text.RegularExpressions;
using Base.Core;

namespace DockerApp.Copies;

/// <summary>A copy as the table holds it (docs/V1-BUILD.md "Tables", decisions 62 and 69): a volume in a tar.gz of the backup folder, its size and fingerprint, and until when it is kept.</summary>
public sealed record CopyRow(Guid Id, string Kind, string Target, string Path, long SizeBytes, string? Sha256, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? RemovedAt, string? StackProject = null, string? StackVolume = null, bool Partial = false)
{
    /// <summary>Whether the copy can still be used at <paramref name="now"/>: its file is not removed and its time is not over (decision 69).</summary>
    public bool Usable(DateTimeOffset now) => RemovedAt is null && ExpiresAt > now;
}

/// <summary>A copy that has just been made.</summary>
public sealed record NewCopy(Guid Id, string Kind, string Target, string Path, long SizeBytes, string Sha256, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, string? StackProject = null, string? StackVolume = null, bool Partial = false);

/// <summary>The backup folder as the disk says it: where it is (null: none set), how big the disk is and how much is free. The disk is the one the folder lives on.</summary>
public sealed record BackupSpace(string? Dir, long Total, long Free)
{
    public static readonly BackupSpace None = new(null, 0, 0);

    public bool Configured => Dir is not null;
    public int UsedPercent => CopyRules.UsedPercent(Total, Free);
    public bool Warn => Configured && Total > 0 && UsedPercent >= CopyRules.WarnPercent;
}

/// <summary>The name of a volume (a service input; checked as a name that may go to Docker).</summary>
public sealed record VolumeName(string Name)
{
    public Error? Check()
    {
        var v = new Validator();
        if (!DockerApp.Machine.EngineNames.IsPlain(Name)) v.Fail("name", Validator.NotValid);
        return v.Error;
    }
}

/// <summary>A volume to delete: with the copy first (the default) or, by a person who unticked it, without. A tool has no way to say "without" (it takes <see cref="VolumeName"/>).</summary>
public sealed record DeleteVolumeInput(string Name, bool Copy)
{
    public Error? Check() => new VolumeName(Name).Check();
}

/// <summary>A running job of a volume: <see cref="Id"/> is the id of its copy (what an undo takes), <see cref="Job"/> the job whose page shows the steps.</summary>
public sealed record VolumeJob(Guid Id, string Job);

/// <summary>
/// What the question before a deletion shows: the volume, its size, who uses it, whether it may be deleted at all (<see cref="Refusal"/> is a fixed code when not), the room in the backup folder and for how many days a copy is kept.
/// </summary>
public sealed record VolumeAsk(string Name, long Size, string? Stack, IReadOnlyList<string> UsedBy, string? Refusal, BackupSpace Space, int KeepDays, bool Fits);

/// <summary>A copy as the question before a restore shows it.</summary>
public sealed record CopyView(Guid Id, string Target, long SizeBytes, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, bool Usable, bool VolumeExists);
