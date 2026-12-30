using System.Net;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web;
using DockerApp.Stacks;
using DockerApp.Terminal;

namespace DockerApp.Tests;

/// <summary>A person whose access ends loses what the app holds open for them (C-32): the terminals at once, the live log with the session.</summary>
public partial class TerminalTests
{
    private static async Task BlockOwnerAsync(World w)
    {
        var admin = await w.Kit.AddPersonAsync("Test Admin", Base.Accounts.Roles.Admin);
        var done = await AiCall.RunAsync<BlockPerson, BlockInput, None>(w.Kit, admin.Token, new BlockInput(w.Person, true), Base.Service.Via.Browser);
        Assert.True(done.Ok, done.Ok ? "" : done.Error!.Code);
    }

    [Fact]
    public async Task A_blocked_person_has_no_open_terminal_left_their_own_and_their_AIs()
    {
        await using var w = await World.StartAsync();
        var mine = await w.OpenAsync("demo-web-1");
        var ai = await w.OpenAsAiAsync("demo-db-1");
        var (other, _) = await w.Hub.OpenAsync(new Actor("person", "Somebody Else", null), "demo-web-1", new TerminalLimits(4, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(120), 7), Ct);
        Assert.Equal(3, w.Hub.Open);

        await BlockOwnerAsync(w);

        Assert.Equal([other!.Id], w.Hub.Sessions().Select(s => s.Id));
        Assert.Equal("ended", await w.Hub.SendAsync(ai, World.Ai(), "x", Ct));
        Assert.Equal("ended", await w.Hub.SendAsync(mine, new Actor("person", "Test Owner", null), "x", Ct));
    }

    [Fact]
    public async Task A_running_log_stream_of_a_blocked_person_ends()
    {
        await using var w = await World.StartAsync();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/live/logs/demo-web-1");
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(DockerAppHost.AppIdValue), https: false) + "=" + w.Session);
        using var response = await w.Kit.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);

        await BlockOwnerAsync(w);

        var buffer = new byte[4096];
        while (await stream.ReadAsync(buffer, limit.Token) > 0) { }        // the end of the stream; a stream that goes on runs into the limit
    }
}
