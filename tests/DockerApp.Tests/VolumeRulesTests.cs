using DockerApp.Copies;

namespace DockerApp.Tests;

/// <summary>Which part of a volume is a database's own (decision 207). Pure.</summary>
public class VolumeRulesTests
{
    private static VolumeMount M(string container, string target, string? subpath = null, bool database = false) => new("app_data", container, target, subpath, database);

    /// <summary>One volume for everything: the app, the database's files and a secret both read, and a finished job that mounts the whole of it.</summary>
    private static List<VolumeMount> OneVolume() =>
    [
        M("app", "/data", "app"), M("app", "/run/db-secret", "db-secret"),
        M("db", "/var/lib/postgresql", "postgres", true), M("db", "/run/db-secret", "db-secret", true),
        M("init", "/vol"),
    ];

    [Fact]
    public void A_volume_a_database_shares_is_archived_without_the_databases_folder()
    {
        var use = VolumeRules.Of(OneVolume());
        Assert.Equal(VolumeHold.Rest, use.Hold);
        Assert.Equal(["postgres"], use.Without);
        Assert.Null(use.Inside);
    }

    [Fact]
    public void Only_a_volume_every_mount_of_which_is_a_databases_data_folder_is_the_dumps_alone()
    {
        Assert.Equal(VolumeHold.Database, VolumeRules.Of([M("db", "/var/lib/postgresql/data", database: true)]).Hold);
        Assert.Equal(VolumeHold.Database, VolumeRules.Of([M("db", "/var/lib/mysql", database: true)]).Hold);
        Assert.Equal(VolumeHold.Database, VolumeRules.Of([M("db", "/var/lib/postgresql", "postgres", true)]).Hold);
        Assert.Equal(VolumeHold.Rest, VolumeRules.Of([M("db", "/var/lib/postgresql", "postgres", true), M("db", "/run/db-secret", "db-secret", true)]).Hold);      // the same container, another folder
        Assert.Equal(VolumeHold.Whole, VolumeRules.Of([M("app", "/data")]).Hold);
        Assert.Equal(VolumeHold.Whole, VolumeRules.Of([M("db", "/var/lib/postgresql/data")]).Hold);                                                                  // no database runs: its files rest and are copied
        Assert.Equal(VolumeHold.Whole, VolumeRules.Of([M("db", "/var/lib/postgresql-backups", database: true)]).Hold);                                               // not the data folder
    }

    [Fact]
    public void A_database_without_a_subpath_in_a_shared_volume_is_left_out_and_named()
    {
        var use = VolumeRules.Of([M("db", "/var/lib/postgresql/data", database: true), M("sidecar", "/backup")]);
        Assert.Equal(VolumeHold.LeftOut, use.Hold);
        Assert.Equal(VolumeRules.DatabaseWhole, use.Reason);
        Assert.Equal(VolumeHold.LeftOut, VolumeRules.Of([M("db", "/var/lib/postgresql", "odd * name", true), M("app", "/data", "app")]).Hold);                        // a name that is no plain folder is not guessed at
        Assert.True(VolumeRules.IsGap(use.Reason!));
        Assert.False(VolumeRules.IsGap("stack_stopped"));
    }

    [Fact]
    public void A_folder_another_uses_inside_the_databases_folder_is_named()
    {
        var use = VolumeRules.Of([M("db", "/var/lib/postgresql", "postgres", true), M("app", "/exports", "postgres/exports"), M("app", "/data", "app")]);
        Assert.Equal(["postgres/exports"], use.Inside);
    }

    [Fact]
    public void Only_plain_folders_are_named_in_a_command()
    {
        Assert.Equal("a/b", VolumeRules.Folder("/a/b/"));
        foreach (var bad in new[] { null, "", "/", ".", "..", "a/../b", "a b", "a*", "a?", "[x]", "-x/..", "a//b" }) Assert.Null(VolumeRules.Folder(bad));
        Assert.Equal(["tar", "czf", "-", "-C", "/vol", "--exclude=./postgres/*", "."], VolumeCopies.StreamArgs(["postgres"]));
        Assert.Equal(VolumeCopies.StreamCommand, VolumeCopies.StreamArgs(null));
    }
}
