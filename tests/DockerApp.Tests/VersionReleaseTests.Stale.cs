using Base.Core;
using Base.Service;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>A candidate that was found before a version was held is gone at once and is started by nobody (decision 253), by the catalog's path and by the registry's.</summary>
public partial class UpdateStaleTests
{
    private static async Task<Result<TOut>> CallAsync<TService, TIn, TOut>(UpdateDeskTests.Rig rig, string token, TIn input, Via via = Via.Browser, string? access = null) where TService : Service<TIn, TOut>
    {
        Caller? person;
        await using (var first = rig.Kit.App.Services.CreateAsyncScope())
        {
            var reader = first.ServiceProvider.GetRequiredService<RequestScope>();
            reader.Enter();
            person = await reader.ResolveCallerAsync(token, Ct);
        }
        await using var scope = rig.Kit.App.Services.CreateAsyncScope();
        var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
        request.Enter();
        request.UseCaller(person! with { Via = via, Client = access });
        return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, Ct);
    }

    private static Task<Result<VersionMarkDone>> MarkAsync<TService>(UpdateDeskTests.Rig rig, string token, string app, string version, Via via = Via.Browser, string? access = null) where TService : Service<VersionMarkInput, VersionMarkDone> =>
        CallAsync<TService, VersionMarkInput, VersionMarkDone>(rig, token, new VersionMarkInput(app, [version], "it did not start on the test machine"), via, access);

    private static Task<Result<None>> SwitchAsync(UpdateDeskTests.Rig rig, string token, bool need, bool ai, Via via = Via.Browser) =>
        CallAsync<SaveVersionSwitches, VersionSwitchesInput, None>(rig, token, new VersionSwitchesInput(need, ai), via);

    [Fact]
    public async Task The_release_rule_is_switched_by_a_person_alone_and_the_by_right_tool_follows_it_at_every_call()
    {
        var (rig, _, _) = await TwoAsync(further: true);
        await using var dispose = rig;
        var admin = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        await rig.Scanner.ScanAsync(true, default);
        Assert.Equal(2, rig.Scanner.Current.Candidates.Count);                                       // off: as before
        Assert.False((await SwitchAsync(rig, admin.Token, true, true, Via.Token)).Ok);
        Assert.False((await SwitchAsync(rig, admin.Token, true, true, Via.Hub)).Ok);
        Assert.Equal("not_allowed", (await MarkAsync<ReleaseAppVersionByRight>(rig, admin.Token, "two", "1.1.0", Via.Token, "a key")).Error?.Code);
        // the second switch alone does nothing
        Assert.True((await SwitchAsync(rig, admin.Token, false, true)).Ok);
        Assert.Equal("not_allowed", (await MarkAsync<ReleaseAppVersionByRight>(rig, admin.Token, "two", "1.1.0")).Error?.Code);
        Assert.True((await SwitchAsync(rig, admin.Token, true, false)).Ok);
        Assert.Equal(2, rig.Scanner.Current.Candidates.Count);                                       // 1.1.0 is a release, not a -dev version
        Assert.Equal("not_allowed", (await MarkAsync<ReleaseAppVersionByRight>(rig, admin.Token, "two", "1.1.0", Via.Token, "a key")).Error?.Code);
        Assert.True((await SwitchAsync(rig, admin.Token, true, true)).Ok);
        var released = await MarkAsync<ReleaseAppVersionByRight>(rig, admin.Token, "two", "1.1.0", Via.Token, "nightly key");
        Assert.True(released.Ok, released.Error?.Code);
        Assert.Contains("(nightly key)", await rig.ScalarAsync("select target from history where action = 'version.release'"));
        Assert.Contains("it did not start on the test machine", await rig.ScalarAsync("select target from history where action = 'version.release'"));
        Assert.True((await SwitchAsync(rig, admin.Token, true, false)).Ok);
        Assert.Equal("not_allowed", (await MarkAsync<ReleaseAppVersionByRight>(rig, admin.Token, "two", "1.1.0", Via.Token, "nightly key")).Error?.Code);
        Assert.Equal("3", await rig.ScalarAsync("select count(*)::text from history where action = 'version.switch'"));
    }

    [Fact]
    public async Task A_new_dev_version_is_hidden_only_while_the_rule_is_on_and_a_release_starts_nothing()
    {
        var (rig, web, store) = await TwoAsync(further: true);
        await using var dispose = rig;
        Catalog(rig, "two",
            "{\"version\":\"1.0.0\",\"fingerprint\":\"" + FakeEngine.Digest(107) + "\",\"images\":{\"store\":\"" + FakeEngine.Digest(108) + "\"}}",
            "{\"version\":\"1.1.0-dev.1\",\"fingerprint\":\"" + FakeEngine.Digest(201) + "\",\"images\":{\"store\":\"" + FakeEngine.Digest(202) + "\"}}");
        var admin = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        await rig.Scanner.ScanAsync(true, default);
        Assert.Equal(2, rig.Scanner.Current.Candidates.Count);
        Assert.True((await SwitchAsync(rig, admin.Token, true, false)).Ok);
        Assert.Empty(rig.Scanner.Current.Candidates);
        Assert.True((await SwitchAsync(rig, admin.Token, false, false)).Ok);
        Assert.Equal(2, rig.Scanner.Current.Candidates.Count);
        Assert.True((await SwitchAsync(rig, admin.Token, true, false)).Ok);
        await rig.SetAsync(UpdateRules.WindowOnKey, "true");
        rig.Engine.Clear();
        Assert.True((await MarkAsync<ReleaseAppVersion>(rig, admin.Token, "two", "1.1.0-dev.1")).Ok);
        Assert.Equal(2, rig.Scanner.Current.Candidates.Count);                                       // it is in the list
        Assert.Empty(rig.Engine.Writes());                                                           // and nothing started
        NothingRolledOut(rig);
        await rig.Db.ExecAsync("delete from instance_settings where key like 'updates.%' or key like 'versions.%'", default);
    }

    private static async Task NobodyStartsItAsync(UpdateDeskTests.Rig rig, string stack)
    {
        rig.Engine.Clear();
        var click = await rig.Desk.UpdateStackAsync(Person, null, stack, false, (_, _, _) => { }, Ct);
        Assert.Equal("not_released", click.Code);
        Assert.Equal("nothing_to_do", (await rig.Desk.UpdateStackAsync(UpdateDesk.Window, null, stack, true, (_, _, _) => { }, Ct)).Code);
        var (answer, error) = await rig.Kit.App.Services.GetRequiredService<UpdatePlanner>().RunAsync(Person, null, [stack], true, Ct);
        Assert.True(error is null && answer!.Job is null, error ?? answer?.Job);
        Assert.Empty(rig.Engine.Writes());
        NothingRolledOut(rig);
    }

    [Fact]
    public async Task A_candidate_of_the_catalog_is_gone_at_once_and_comes_back_with_a_release()
    {
        var (rig, _, _) = await TwoAsync(further: true);
        await using var dispose = rig;
        var admin = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        Assert.Equal(2, (await rig.Scanner.ScanAsync(true, default))!.Candidates.Count);
        var held = await MarkAsync<HoldAppVersion>(rig, admin.Token, "two", "1.1.0");
        Assert.True(held.Ok, held.Error?.Code);
        Assert.Empty(rig.Scanner.Current.Candidates);                                                 // no new check was made
        Assert.Empty((await ReadUpdatesAsync(rig)).GetProperty("rows").EnumerateArray());
        Assert.StartsWith("two 1.1.0 · Test Admin · it did not start on the test machine", await rig.ScalarAsync("select stack || ' ' || target from history where action = 'version.hold'"));
        await NobodyStartsItAsync(rig, "two");
        Assert.Equal("not_found", (await MarkAsync<HoldAppVersion>(rig, admin.Token, "two", "9.9.9")).Error?.Code);
        Assert.True((await MarkAsync<ReleaseAppVersion>(rig, admin.Token, "two", "1.1.0")).Ok);
        await rig.Scanner.ScanAsync(true, default);                                                  // the check made while it was held has no candidate of it
        Assert.Equal(2, rig.Scanner.Current.Candidates.Count);
    }

    [Fact]
    public async Task The_registry_offers_a_family_app_only_what_the_catalog_knows_and_holds_not()
    {
        var (rig, _) = await DrAsync(Web + "1.0.0", Web + "1.0.0", ["1.0.0", "1.1.0", "1.2.0"], drift: false);
        await using var dispose = rig;
        // the catalog knows 1.1.0, not the version that runs nor 1.2.0
        System.IO.File.WriteAllText(Path.Combine(rig.Data, "catalog.json"), "{\"apps\":[{\"id\":\"dr\",\"versions\":[{\"version\":\"1.1.0\",\"fingerprint\":\"" + FakeEngine.Digest(201) + "\"}],"
            + "\"install\":{\"label\":\"Dr\",\"image\":\"registry.example.com/dr/web\",\"compose\":\"services:\\n  web:\\n    image: {{image}}\\n\",\"service\":\"web\",\"port\":80}}]}");
        var admin = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        await rig.Scanner.ScanAsync(true, default);
        Assert.Equal("1.1.0", Assert.Single(rig.Scanner.Current.Candidates).To);                       // the newest tag is not the catalog's
        Assert.True((await MarkAsync<HoldAppVersion>(rig, admin.Token, "dr", "1.1.0")).Ok);
        Assert.Empty(rig.Scanner.Current.Candidates);
    }
}
