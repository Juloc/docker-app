using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>The files a stack needs beside its Compose file (decision 246): named from the rendered file, missing refuses before anything moves, and one in the project's own folder comes along.</summary>
public partial class DriftTests
{
    private const string WithProfile = "    security_opt:\n      - seccomp:./profile.json\n";

    private static string Profiled() => "# render\nservices:\n" + Part("web", Old, WithProfile) + Tail;

    private static async Task GrantProfileAsync(Rig rig)
    {
        await using var tx = await Base.Data.SqlTx.BeginAsync(rig.Db, default);
        await rig.Kit.App.Services.GetRequiredService<ExceptionStore>()
            .AddAsync(tx, Guid.NewGuid(), "dr", new StackException("security_opt", "seccomp:./profile.json", Image: "registry.example.com/dr/web"), "test", DateTimeOffset.UtcNow, "test", default);
        await tx.CommitAsync(default);
    }

    [Fact]
    public void The_files_a_text_needs_are_named_from_the_rendered_file()
    {
        var json = "{\"services\":{\"a\":{\"security_opt\":[\"no-new-privileges:true\",\"seccomp:unconfined\",\"seccomp=./s.json\"],\"env_file\":[{\"path\":\"/r/a.env\",\"required\":true},{\"path\":\"/r/b.env\",\"required\":false}],"
            + "\"build\":{\"context\":\"/r/app\",\"additional_contexts\":{\"x\":\"https://example.com/x.git\",\"y\":\"/r/lib\"}},\"volumes\":[{\"type\":\"bind\",\"source\":\"/r/conf\",\"target\":\"/c\"},{\"type\":\"bind\",\"source\":\"/srv/x\",\"target\":\"/x\"}]}},"
            + "\"configs\":{\"c\":{\"file\":\"/r/c.ini\"}},\"secrets\":{\"s\":{\"file\":\"/etc/keys/s.txt\"}}}";
        var needs = SideFiles.Needed(json, "/r");
        Assert.Equal(["s.json", "a.env", "app", "lib", "conf", "c.ini", "/etc/keys/s.txt"], needs.Select(n => n.Path));
        Assert.Equal("s.txt", needs[^1].Name);
        // a bind of a folder that is not there is left to the engine, which makes it
        Assert.DoesNotContain(SideFiles.Missing(needs, "/nowhere"), n => n.Path == "conf");
    }

    [Fact]
    public async Task A_needed_file_that_is_missing_refuses_the_roll_out_before_anything_moves()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "running", image: Old);
        await rig.SeedAsync("dr", compose: Profiled());
        await GrantProfileAsync(rig);
        var refused = await rig.Desk.UpdateAsync(Rig.Person, null, "dr", null, true, default);
        Assert.Equal("side_file_missing", refused.Error?.Code);
        Assert.Contains("profile.json", refused.Error!.Message);
        NothingTouched(rig);
        File.WriteAllText(Path.Combine(rig.Data, "stacks", "dr", "profile.json"), "{}");
        var done = await rig.Desk.UpdateAsync(Rig.Person, null, "dr", null, true, default, wait: true);
        Assert.True(done.Error is null, done.Error?.Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_file_in_the_projects_own_folder_comes_along_but_never_through_a_link_that_leaves_it(bool leaves)
    {
        var folder = Directory.CreateTempSubdirectory("importroot").FullName;
        await using var rig = await StartAsync(roots: "/srv/stacks=" + folder);
        rig.Engine.AddProject("dr", "web", "running", image: Old);
        rig.Engine.LabelAll("dr", "com.docker.compose.project.config_files", "/srv/stacks/dr/compose.yml");
        rig.Engine.LabelAll("dr", "com.docker.compose.project.working_dir", "/srv/stacks/dr");
        Directory.CreateDirectory(Path.Combine(folder, "dr"));
        if (leaves)
        {
            File.WriteAllText(Path.Combine(folder, "other.json"), "{\"not\":\"yours\"}");
            File.CreateSymbolicLink(Path.Combine(folder, "dr", "profile.json"), "../other.json");
        }
        else File.WriteAllText(Path.Combine(folder, "dr", "profile.json"), "{}");
        await rig.SeedAsync("dr", compose: Profiled());
        await GrantProfileAsync(rig);
        var done = await rig.Desk.UpdateAsync(Rig.Person, null, "dr", null, true, default, wait: true);
        var copied = Path.Combine(rig.Data, "stacks", "dr", "profile.json");
        if (leaves)
        {
            Assert.Equal("side_file_missing", done.Error?.Code);
            Assert.False(File.Exists(copied));
            return;
        }
        Assert.True(done.Error is null, done.Error?.Code);
        Assert.Equal("{}", File.ReadAllText(copied));
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(copied));
    }
}
