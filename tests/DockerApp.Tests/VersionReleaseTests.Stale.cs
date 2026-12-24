using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>A candidate that was found before a version was held is gone at once and is started by nobody (decision 253), by the catalog's path and by the registry's.</summary>
public partial class UpdateStaleTests
{
    private static async Task<Result<VersionMarkDone>> MarkAsync<TService>(UpdateDeskTests.Rig rig, string token, string app, string version) where TService : Service<VersionMarkInput, VersionMarkDone>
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
        request.UseCaller(person! with { Via = Via.Browser });
        return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), new VersionMarkInput(app, [version]), Ct);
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
        Assert.Equal("two 1.1.0", await rig.ScalarAsync("select stack || ' ' || target from history where action = 'version.hold'"));
        await NobodyStartsItAsync(rig, "two");
        Assert.Equal("not_found", (await MarkAsync<HoldAppVersion>(rig, admin.Token, "two", "9.9.9")).Error?.Code);
        Assert.True((await MarkAsync<ReleaseAppVersion>(rig, admin.Token, "two", "1.1.0")).Ok);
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
