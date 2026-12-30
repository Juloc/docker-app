using System.Net;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web;
using DockerApp.Stacks;
using DockerApp.Install;

namespace DockerApp.Tests;

/// <summary>An install that waits for the yes of a person whose access ends gets none (C-32).</summary>
public partial class InstallTests
{
    [Fact]
    public async Task A_question_that_waits_for_a_blocked_person_ends_as_not_confirmed()
    {
        const string extra = ",\"exceptions\":[{\"kind\":\"port\",\"value\":\"8080\"}]";
        await using var rig = await StartAsync(Catalog(extra));
        Runs(rig, App, ImageRef);
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        await rig.QuestionAsync(id!);
        var admin = await rig.Kit.AddPersonAsync("Test Admin", Base.Accounts.Roles.Admin);
        var owner = Guid.Parse(await rig.ScalarAsync("select id from users where name = 'Test Owner'"));

        var done = await AiCall.RunAsync<BlockPerson, BlockInput, None>(rig.Kit, admin.Token, new BlockInput(owner, true), Via.Browser);
        Assert.True(done.Ok, done.Ok ? "" : done.Error!.Code);

        Assert.Null(rig.Desk.Find(id!)!.Question);
        Assert.Equal("no_question", rig.Desk.Answer(id!, new InstallAnswer(id!, null, null, null, true))!.Code);
        Assert.Equal("not_confirmed", (await rig.DoneAsync(id!)).Outcome);
    }
}
