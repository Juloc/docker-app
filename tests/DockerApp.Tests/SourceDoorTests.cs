using System.Net;
using System.Text;
using System.Text.Json;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Install;
using Base.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The sources over the store's door (decision 237), the percentage of a job (decision 238) and the names per language (decision 239). The door is asked over HTTP with a key that a person gave through connect.
/// </summary>
public class SourceDoorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static StepView Step(string key, StepState state) => new(key, state, "");

    [Fact]
    public void The_percentage_follows_the_steps_and_the_pull_and_never_falls()
    {
        Assert.Null(InstallPercent.Of([], false, false, null, 0));
        var steps = new[] { Step("catalog", StepState.Done), Step("start", StepState.Run), Step("address", StepState.Wait), Step("check", StepState.Wait) };
        Assert.Equal(25, InstallPercent.Of(steps, false, false, null, 0));
        Assert.Equal(37, InstallPercent.Of(steps, false, false, 0.5, 25));
        Assert.Equal(37, InstallPercent.Of(steps, false, false, 0.1, 37));                 // never back
        var failed = new[] { Step("catalog", StepState.Done), Step("start", StepState.Failed) };
        Assert.Equal(60, InstallPercent.Of(failed, true, false, null, 60));
        Assert.Equal(99, InstallPercent.Of([Step("a", StepState.Done)], false, false, null, 0));
        Assert.Equal(100, InstallPercent.Of(steps, true, true, null, 37));
    }

    [Fact]
    public void The_pull_of_compose_is_read_from_its_lines_and_never_falls()
    {
        var pull = new DockerApp.Stacks.PullProgress();
        foreach (var line in new[] { " web Pulling ", " 0123456789ab Pulling fs layer ", " 0123456789ab Pull complete " }) pull.Line(line);
        Assert.Equal(1, pull.Value);
        pull.Line(" ba9876543210 Waiting ");
        Assert.Equal(1, pull.Value);
        var services = new DockerApp.Stacks.PullProgress();
        foreach (var line in new[] { " web Pulling ", " db Pulling ", " web Pulled ", "anything else" }) services.Line(line);
        Assert.Equal(0.5, services.Value);
    }

    [Theory]
    [InlineData("""{"labels":{"de":"Rechner","en":"Machines"}}""", "Rechner", "Machines")]
    [InlineData("""{"labels":{"en":"Machines"}}""", null, "Machines")]
    [InlineData("""{"labels":"Machines"}""", null, null)]
    [InlineData("""{"labels":{"fr":"Machines"}}""", null, null)]
    [InlineData("""{"labels":{"en":"a\u0007b"}}""", null, null)]
    [InlineData("""{"labels":{"en":"0123456789012345678901234567890123456789012345678901234567890"}}""", null, null)]
    public void Labels_have_the_rules_of_the_label(string json, string? de, string? en)
    {
        using var doc = JsonDocument.Parse(json);
        var read = StoreInfo.Read(doc.RootElement, []).Labels;
        Assert.Equal((de, en), (read?.De, read?.En));
    }

    private sealed class World : IAsyncDisposable
    {
        public required AppKit Kit;
        public required string Key;

        public async ValueTask DisposeAsync() => await Kit.DisposeAsync();

        /// <summary>A call of the store: the key, the person JulOS names (null: none).</summary>
        public async Task<(HttpStatusCode Status, string Text)> SendAsync(HttpMethod method, string path, string? person, object? body = null, string? key = null)
        {
            var request = new HttpRequestMessage(method, "/api/install/v1" + path);
            if (key != "") request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + (key ?? Key));
            if (person is not null) request.Headers.TryAddWithoutValidation("X-JulOS-Person", person);
            if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            var response = await Kit.Client.SendAsync(request, Ct);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
        }
    }

    private static async Task<World> StartAsync()
    {
        var kit = await AppKit.StartAsync(background: false);
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.ScalarAsync($"update users set hub_sub = 'sub-admin' where id = '{admin.Id}' returning 1");
        await kit.ScalarAsync($"update users set hub_sub = 'sub-owner' where id = '{owner.Id}' returning 1");
        // a connected store with the scope install, as connect stores it
        var key = ConnectRules.KeyPrefix + "not-a-real-key-0123456789abcdefghij0123456789";
        var db = kit.App.Services.GetRequiredService<DataSources>().Write;
        await using (var command = db.CreateCommand("insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, linked_at) values (gen_random_uuid(), 'https://julos.example.com', 'JulOS', 'https://julos.example.com/connect/back', array['install'], $1, now())"))
        {
            command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = ConnectRules.Hash(key) });
            await command.ExecuteNonQueryAsync(Ct);
        }
        return new World { Kit = kit, Key = key };
    }

    [Fact]
    public async Task The_source_doors_want_the_key_a_named_person_with_the_right_of_the_page_and_a_public_address()
    {
        await using var w = await StartAsync();
        var add = new { name = "Example", url = "https://git.example.com/team/apps" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await w.SendAsync(HttpMethod.Get, "/sources", "sub-admin", key: "")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await w.SendAsync(HttpMethod.Post, "/sources", "sub-admin", add, ConnectRules.KeyPrefix + "another-made-up-key-0123456789abcdefghij")).Status);
        foreach (var (person, code) in new (string?, string)[] { (null, "person_required"), ("sub-nobody", "unknown_person"), ("sub-owner", "forbidden") })
        {
            var (status, text) = await w.SendAsync(HttpMethod.Post, "/sources", person, add);
            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.Contains(code, text);
            Assert.Equal(HttpStatusCode.Forbidden, (await w.SendAsync(HttpMethod.Get, "/sources", person)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await w.SendAsync(HttpMethod.Post, "/sources/" + Guid.NewGuid() + "/fetch", person)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await w.SendAsync(HttpMethod.Delete, "/sources/" + Guid.NewGuid(), person)).Status);
        }
        Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from app_sources"));

        // the page's own rules for the address
        foreach (var url in new[] { "http://git.example.com/team/apps", "https://localhost/apps", "not an address" })
            Assert.Equal(HttpStatusCode.BadRequest, (await w.SendAsync(HttpMethod.Post, "/sources", "sub-admin", new { name = "Bad", url })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await w.SendAsync(HttpMethod.Delete, "/sources/" + Guid.NewGuid(), "sub-admin")).Status);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await w.SendAsync(HttpMethod.Post, "/sources", "sub-admin", new { name = new string('x', 5000), url = "https://git.example.com/a/b" })).Status);
        var (listed, list) = await w.SendAsync(HttpMethod.Get, "/sources", "sub-admin");
        Assert.Equal(HttpStatusCode.OK, listed);
        Assert.Contains("\"sources\":[]", list);
    }
}
