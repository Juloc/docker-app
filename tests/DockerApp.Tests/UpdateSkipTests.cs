using System.Net;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Stacks;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>Skipping an update (decision 257), and who may read an app's picture (decision 259).</summary>
public class UpdateSkipTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Actor Person = new("person", "Test Owner", null);

    private static UpdateCandidate Of(string stack, string newRef, string to, string? listed = null) =>
        new(stack, "family", "web", "registry.example.com/a:1", newRef, "1", to, "registry", "minor", null, null, null, false, true, false, true) { Listed = listed };

    [Fact]
    public void A_skip_hides_that_version_and_not_the_next_one_nor_a_tag_that_moved_again()
    {
        var skipped = Of("fotos", "registry.example.com/a@sha256:aa", "1.1");
        var moved = Of("rezepte", "registry.example.com/a:18", "18 5bf055c7e002");
        List<UpdateSkip> skips = [new("fotos", UpdateRules.SkipKey(skipped), "1.1"), new("rezepte", UpdateRules.SkipKey(moved), moved.To)];
        var scan = new UpdateScan(DateTimeOffset.UnixEpoch, [skipped, moved, Of("garten", "registry.example.com/a@sha256:aa", "1.1")], [], 3);

        var seen = UpdateRules.Without(scan, skips);
        Assert.Equal(["garten"], seen.Candidates.Select(c => c.Stack));              // a skip is one stack's, not the image's
        Assert.Equal(["fotos", "rezepte"], seen.Skipped.Select(c => c.Stack));
        Assert.True(seen.OnlySkipped("fotos"));
        Assert.False(seen.OnlySkipped("garten"));

        Assert.False(UpdateRules.IsSkipped(skips, Of("fotos", "registry.example.com/a@sha256:bb", "1.2")));                   // the next version
        Assert.False(UpdateRules.IsSkipped(skips, Of("rezepte", "registry.example.com/a:18", "18 0123456789ab")));            // the tag moved again
        Assert.True(UpdateRules.IsSkipped(skips, Of("fotos", "registry.example.com/a@sha256:cc", "1.1", "registry.example.com/a@sha256:aa")));  // pinned by a tool
        Assert.Same(scan, UpdateRules.Without(scan, []));
    }

    [Fact]
    public async Task A_skipped_update_is_offered_and_run_by_nothing_until_it_is_shown_again()
    {
        await using var rig = await UpdateDeskTests.StartAsync();
        Assert.Single((await rig.Scanner.ScanAsync(true, Ct))!.Candidates);
        Assert.True(await rig.Desk.SkipAsync(Person, "demo", false, Ct));
        Assert.Empty(rig.Scanner.Current.Candidates);
        Assert.Equal("demo", Assert.Single(rig.Scanner.Current.Skipped).Stack);
        Assert.False(await rig.Desk.SkipAsync(Person, "demo", false, Ct));           // nothing left to skip

        var again = (await rig.Scanner.ScanAsync(true, Ct))!;                        // the next check reads it from the table
        Assert.Empty(again.Candidates);
        Assert.Single(again.Skipped);
        foreach (var window in new[] { false, true }) Assert.Equal("skipped", (await rig.RunAsync(window)).Code);
        var (answer, error) = await rig.Kit.App.Services.GetRequiredService<UpdatePlanner>().RunAsync(Person, null, ["demo"], false, Ct);
        Assert.Null(error);
        Assert.Equal("skipped", Assert.Single(answer!.Apps).Result);
        Assert.DoesNotContain(rig.Compose.ComposeCommands(), c => c is "pull" or "up");

        Assert.True(await rig.Desk.SkipAsync(Person, "demo", true, Ct));
        Assert.Single(rig.Scanner.Current.Candidates);
        Assert.Empty(rig.Scanner.Current.Skipped);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_skips"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from history where action = 'update.skip' and result = 'ok'"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from history where action = 'update.unskip' and result = 'ok'"));
    }

    [Fact]
    public async Task A_picture_is_read_by_a_signed_in_person_who_may_read_docker_and_by_no_stranger()
    {
        await using var rig = await UpdateDeskTests.StartAsync();
        var reader = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        var nobody = await rig.Kit.AddPersonAsync("Test Nobody", "member");
        async Task<HttpStatusCode> Ask(HttpRequestMessage request) => (await rig.Kit.Client.SendAsync(request, Ct)).StatusCode;
        Assert.Equal(HttpStatusCode.Unauthorized, await Ask(new HttpRequestMessage(HttpMethod.Get, "/pictures/apps/demo")));
        Assert.Equal(HttpStatusCode.Forbidden, await Ask(rig.Kit.Get("/pictures/apps/demo", nobody.Token)));
        Assert.Equal(HttpStatusCode.NotFound, await Ask(rig.Kit.Get("/pictures/apps/demo", reader.Token)));                // no picture is stored
        Assert.Equal(HttpStatusCode.NotFound, await Ask(rig.Kit.Get("/pictures/apps/NOT%20AN%20ID", reader.Token)));
    }

    [Theory]
    [InlineData("web ports", "upd.what.port:")]
    [InlineData("web volumes, web tmpfs", "upd.what.folder:")]
    [InlineData("web networks, db aliases", "upd.what.network:")]
    [InlineData("web cap_add, web privileged", "upd.what.rights:")]
    [InlineData("web mem_limit", "upd.what.memory:")]
    [InlineData("web env TZ, web ports", "upd.what.setting:TZ|upd.what.port:")]
    [InlineData("web labels", "upd.what.other:")]
    [InlineData("", "upd.what.other:")]
    public void What_runs_beside_the_file_is_said_in_words(string detail, string expected) =>
        Assert.Equal(expected, string.Join('|', UpdatesList.UnlikeWords(detail).Select(w => w.Key + ":" + w.Name)));

    [Theory]
    [InlineData("1.3.0 -> 1.4.0", "1.4.0")]
    [InlineData("1, 1 -> 2, 3", "2")]
    [InlineData("18 64c8b0d31e4a -> 18 5bf055c7e002", "18")]
    [InlineData(null, null)]
    public void The_list_of_what_was_done_names_the_version_it_ended_at(string? words, string? version) => Assert.Equal(version, UpdatesList.DoneVersion(words));
}
