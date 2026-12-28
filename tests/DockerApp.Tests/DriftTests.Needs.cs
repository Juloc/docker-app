using Base.Data;
using DockerApp.Drift;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>Why the file beside the app could not be taken (decision 257): only an exception is missing, or something no exception can allow.</summary>
public partial class DriftTests
{
    private const string Mount = "    volumes:\n      - data:/data\n      - /srv/share:/share:ro\n";

    /// <summary>Stored: the old image. Beside the app (under the import root): the new image and a read-only folder of the machine.</summary>
    private static async Task<Rig> UpdatedBesideAsync(string extra = "")
    {
        var folder = Directory.CreateTempSubdirectory("importroot").FullName;
        var rig = await StartAsync(roots: "/srv/stacks=" + folder);
        rig.Engine.AddProject("dr", "web", "running", image: New);
        rig.Engine.MountsOf["dr-web-1"] = [("dr_data", "/data", null, false)];
        rig.Engine.BindsOf["dr-web-1"] = [("/srv/share", "/share", true)];
        rig.Engine.LabelAll("dr", "com.docker.compose.project.config_files", "/srv/stacks/dr/compose.yml");
        rig.Engine.LabelAll("dr", "com.docker.compose.project.working_dir", "/srv/stacks/dr");
        Directory.CreateDirectory(Path.Combine(folder, "dr"));
        File.WriteAllText(Path.Combine(folder, "dr", "compose.yml"), "# render\nservices:\n" + Part("web", New, extra).Replace("    volumes:\n      - data:/data\n", Mount, StringComparison.Ordinal) + Tail);
        await SeedVersionsAsync(rig, "# render\nservices:\n" + Part("web", Old) + Tail);
        return rig;
    }

    private static async Task GrantAsync(Rig rig, StackException need)
    {
        var store = rig.Kit.App.Services.GetRequiredService<ExceptionStore>();
        await using var tx = await SqlTx.BeginAsync(rig.Db, default);
        Assert.True(await store.AddAsync(tx, Guid.NewGuid(), "dr", need, "Test Owner", DateTimeOffset.UtcNow, "", default));
        await tx.CommitAsync(default);
    }

    [Fact]
    public async Task A_missing_exception_is_named_and_once_granted_the_running_file_is_the_next_version()
    {
        await using var rig = await UpdatedBesideAsync();
        var first = await CheckAsync(rig);
        Assert.Equal("unreadable", first.Code);
        var need = Assert.Single(first.Needs);
        Assert.Equal(("bind_mount", "/srv/share", "/share", true), (need.Kind, need.Value, need.Target, need.ReadOnly));
        Assert.DoesNotContain("/srv/share", first.JobLine);

        await GrantAsync(rig, need);
        var then = await CheckAsync(rig);
        Assert.Equal("adopted", then.Code);
        Assert.Empty(then.Needs);
        Assert.Contains("/srv/share:/share:ro", await CurrentAsync(rig));
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
    }

    [Fact]
    public async Task A_refusal_no_exception_can_allow_names_no_exception()
    {
        await using var rig = await UpdatedBesideAsync("    env_file: more.env\n");
        var result = await CheckAsync(rig);
        Assert.Equal("unreadable", result.Code);
        Assert.Empty(result.Needs);
    }
}
