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
    private static async Task<Rig> UpdatedBesideAsync(string extra = "", string image = New)
    {
        var folder = Directory.CreateTempSubdirectory("importroot").FullName;
        var rig = await StartAsync(roots: "/srv/stacks=" + folder);
        rig.Engine.AddProject("dr", "web", "running", image: image);
        rig.Engine.MountsOf["dr-web-1"] = [("dr_data", "/data", null, false)];
        rig.Engine.BindsOf["dr-web-1"] = [("/srv/share", "/share", true)];
        rig.Engine.LabelAll("dr", "com.docker.compose.project.config_files", "/srv/stacks/dr/compose.yml");
        rig.Engine.LabelAll("dr", "com.docker.compose.project.working_dir", "/srv/stacks/dr");
        Directory.CreateDirectory(Path.Combine(folder, "dr"));
        File.WriteAllText(Path.Combine(folder, "dr", "compose.yml"), "# render\nservices:\n" + Part("web", image, extra).Replace("    volumes:\n      - data:/data\n", Mount, StringComparison.Ordinal) + Tail);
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

    private static async Task<(string Html, System.Net.HttpStatusCode Status)> PageAsync(Rig rig, string token, HttpRequestMessage request)
    {
        request.Headers.Add("Accept-Language", "en");
        using var response = await rig.Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
        return (System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)), response.StatusCode);
    }

    [Theory]
    [InlineData("/stacks/dr/settings")]
    [InlineData("/stacks/dr/text")]
    [InlineData("/stacks/dr/change/var")]
    public async Task The_page_names_the_missing_exception_and_offers_its_key(string url)
    {
        await using var rig = await UpdatedBesideAsync();
        var (_, token) = await rig.Kit.AddPersonAsync("Test Owner", "admin");
        var (html, _) = await PageAsync(rig, token, rig.Kit.Get(url, token));
        Assert.Contains("the folder /srv/share of the machine", html);
        Assert.Contains("/stacks/dr/exceptions/new?kind=bind_mount&value=%2Fsrv%2Fshare&target=%2Fshare&ro=1", html);
        Assert.DoesNotContain("cannot be read", html);
    }

    [Theory]
    [InlineData(New)]
    [InlineData(Old)]      // the same image, only the folder is new (decision 259): rolled out without a word it would be gone
    public async Task A_refused_save_says_the_same(string image)
    {
        await using var rig = await UpdatedBesideAsync(image: image);
        var (_, token) = await rig.Kit.AddPersonAsync("Test Owner", "admin");
        var (html, status) = await PageAsync(rig, token, rig.Kit.Post("/stacks/dr/change/var", token, ("name", "B"), ("value", "1"), ("base", "1")));
        Assert.NotEqual(System.Net.HttpStatusCode.SeeOther, status);
        Assert.Contains("Allow as an exception", html);
        Assert.DoesNotContain("Put the file that runs", html);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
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
