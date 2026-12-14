using DockerApp.Install;
using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>Where the base reads install.json in the data volume (decision 151): the folder from the mount and BASE_DATA, and the reading of the mounts of a service. Pure: no Docker, no database.</summary>
public class InstallLinkPlaceRulesTests
{
    [Theory]
    [InlineData("/data", null, "/data", "")]                       // finance, todo, calendar, remote: the root of the volume
    [InlineData("/data", null, "/data/base", "base")]              // school-notes
    [InlineData("/data", "app", "/data", "app")]                   // files, pages: the volume mounted by its folder app
    [InlineData("/data", "app", "/data/base", "app/base")]
    [InlineData("/data/", null, "//data//base/", "base")]          // empty segments are dropped
    [InlineData("/", null, "/data", "data")]                       // the volume at the root of the container
    [InlineData("/data", "/app/", "/data", "app")]
    public void The_folder_is_the_subpath_and_what_BASE_DATA_has_below_the_mount(string target, string? subpath, string baseData, string expected) =>
        Assert.Equal(expected, InstallRules.LinkFolder(target, subpath, baseData));

    [Theory]
    [InlineData("/data", null, "/other")]                          // outside the mount
    [InlineData("/data", null, "/dat")]                            // a name that only starts like it
    [InlineData("/data/base", null, "/data")]                      // above the mount
    [InlineData("/data", null, "/data/../etc")]
    [InlineData("/data", "../x", "/data")]
    [InlineData("/data", "a/./b", "/data")]
    [InlineData("/data", null, "data")]                            // not absolute
    [InlineData("data", null, "/data")]
    [InlineData("/data", null, "/data/a b")]
    [InlineData("/data", null, "/data/a;b")]
    [InlineData("/data", null, "/data/$(x)")]
    [InlineData("/data", "a*", "/data")]
    public void A_BASE_DATA_outside_the_mount_or_an_unsafe_part_has_no_folder(string target, string? subpath, string baseData) =>
        Assert.Null(InstallRules.LinkFolder(target, subpath, baseData));

    [Theory]
    [InlineData(null, "/app", "/app/data")]
    [InlineData("", "", "/data")]
    [InlineData(null, null, "/data")]
    [InlineData("/data/base", "/app", "/data/base")]
    [InlineData("base", "/data", "/data/base")]
    [InlineData("base", "/data/", "/data/base")]
    public void BASE_DATA_is_read_from_the_working_folder_when_relative_or_missing(string? value, string? workingDir, string expected) =>
        Assert.Equal(expected, InstallRules.BaseDataPath(value, workingDir));

    [Fact]
    public void The_last_value_of_a_name_in_the_environment_wins()
    {
        Assert.Equal("/b", InstallRules.EnvValue(["BASE_DATA=/a", "X=1", "BASE_DATA=/b"], "BASE_DATA"));
        Assert.Null(InstallRules.EnvValue(["BASE_DATA_X=/a", "X=1"], "BASE_DATA"));
    }

    [Fact]
    public void The_mounts_of_a_service_are_read_in_the_short_and_the_long_form()
    {
        const string text = "services:\n  web:\n    image: a\n    volumes:\n      - data:/data\n      - \"cache:/cache:ro\"\n      - ./host:/host\n      - /abs:/abs\n  app:\n    image: b\n"
            + "    volumes:\n      - type: volume\n        source: data\n        target: /data\n        volume:\n          subpath: app\n      - type: bind\n        source: ./x\n        target: /x\n"
            + "      - source: logs\n        type: volume\n        target: /logs\n  none:\n    image: c\n";
        var model = ComposeModel.Parse(text).Model!;
        Assert.Equal([new VolumeMount("data", "/data", null), new VolumeMount("cache", "/cache", null)], model.Mounts("web"));
        Assert.Equal([new VolumeMount("data", "/data", "app"), new VolumeMount("logs", "/logs", null)], model.Mounts("app"));
        Assert.Empty(model.Mounts("none"));
        Assert.Empty(model.Mounts("missing"));
    }

    [Fact]
    public void The_helper_makes_missing_folders_for_the_app_and_never_puts_the_folder_into_its_text()
    {
        var command = DockerApp.VolumeCopies.PutCommand(false);
        Assert.Contains("mkdir \"$d\"; chown \"$2\" \"$d\"; chmod 700 \"$d\"", command);
        Assert.Contains("if [ ! -d \"$d\" ]", command);                  // a folder that is there is not touched
        Assert.Contains("for p in $3;", command);
        Assert.Contains("set -f", command);
    }
}
