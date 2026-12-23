using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Base.Core;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Apps;
using DockerApp.Deploy;
using DockerApp.Drift;
using DockerApp.Stacks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// "One truth" (decision 185): the drift check before a roll-out, the take-over of the core projects at start and the read door of the list. Stand-in engine and stand-in compose; needs the test database (BASE_TEST_DB).
/// </summary>
public class DriftTests
{
    private const string Old = "registry.example.com/dr/web:1.0", New = "registry.example.com/dr/web:2.0";
    private const string ComposeText = "services:\n  web:\n    image: " + Old + "\n";

    /// <summary>The stored version as Compose renders it: the image, two settings, the port and the volume the stand-in container has.</summary>
    private static string Rendered(string image = Old) =>
        "{\"name\":\"dr\",\"services\":{\"web\":{\"image\":\"" + image + "\",\"environment\":{\"TOKEN\":\"" + FakeEngine.Secret + "\",\"MODE\":\"prod\"},\"ports\":[{\"mode\":\"ingress\",\"host_ip\":\"127.0.0.1\",\"target\":80,\"published\":\"8081\",\"protocol\":\"tcp\"}],"
        + "\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\"}]}},\"volumes\":{\"data\":{\"name\":\"dr_data\"}},\"networks\":{\"default\":{\"name\":\"dr_default\"}}}";

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit;
        public required FakeEngine Engine;
        public required FakeCompose Compose;
        public required string Data;
        public DriftDesk Drift => Kit.App.Services.GetRequiredService<DriftDesk>();
        public DeployDesk Desk => Kit.App.Services.GetRequiredService<DeployDesk>();
        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        public static readonly Actor Person = new("person", "Test Owner", null);

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            Compose.Dispose();
            await Engine.DisposeAsync();
            try { Directory.Delete(Data, true); } catch (IOException) { }
        }

        public async Task SeedAsync(string name, string kind = "family", string compose = ComposeText, int versions = 1)
        {
            var store = Kit.App.Services.GetRequiredService<StackStore>();
            await using var tx = await SqlTx.BeginAsync(Db, TestContext.Current.CancellationToken);
            var id = await store.CreateAsync(tx, new NewStack(name, kind), default);
            for (var v = 1; v <= versions; v++)
            {
                await store.AddVersionAsync(tx, id, new NewVersion(compose, "", "first", "adopt", "test"), default);
                await store.SetCurrentAsync(tx, id, v, default);
            }
            await tx.CommitAsync(default);
        }

        public async Task<string> ScalarAsync(string sql, params object[] args) => (await Db.ScalarAsync<object>(sql, default, args))?.ToString() ?? "";
    }

    private static async Task<Rig> StartAsync()
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var data = Directory.CreateTempSubdirectory("driftdata").FullName;
        File.WriteAllText(Path.Combine(data, "health.json"), "{}");
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_HEALTH"] = Path.Combine(data, "health.json");
            b.Configuration["BASE_DATA"] = data;
            b.Configuration["DOCKER_DRIFT"] = "on";
        });
        return new Rig { Kit = kit, Engine = engine, Compose = compose, Data = data };
    }

    [Fact]
    public async Task A_difference_is_adopted_as_a_new_version_with_the_names_only_and_the_update_runs_from_it()
    {
        await using var rig = await StartAsync();
        var box = rig.Engine.AddProject("dr", "web", "running", image: New);
        rig.Engine.EnvOf[box] = ["TOKEN=" + FakeEngine.Secret, "MODE=prod", "PATH=/usr/bin", "EXTRA=hidden-value"];
        await rig.SeedAsync("dr");
        rig.Compose.Config(Rendered());
        rig.Compose.Effect("up", 1, (box, Old));                                                                                  // what the roll-out brings up is what the (stand-in) file renders
        var started = await rig.Desk.UpdateAsync(Rig.Person, null, "dr", null, true, default, wait: true);
        Assert.True(started.Error is null, started.Error?.Code);
        Assert.Equal(2, started.Value!.Version);                                                                                 // the update runs from the adopted version
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
        var note = await rig.ScalarAsync("select note from stack_versions where version = 2");
        Assert.StartsWith("adopted before rollout: ", note);
        Assert.Contains("web image", note);
        Assert.Contains("web env EXTRA", note);
        Assert.DoesNotContain("hidden-value", note);
        Assert.DoesNotContain(FakeEngine.Secret, note);
        Assert.Equal("adopt", await rig.ScalarAsync("select author_kind from stack_versions where version = 2"));
        // the text holds the running image and the setting as a reference; the value is in the sealed settings only
        var compose = await rig.ScalarAsync("select compose from stack_versions where version = 2");
        Assert.Contains(New, compose);
        Assert.DoesNotContain("hidden-value", compose);
        Assert.Contains("drift v2", await rig.ScalarAsync("select string_agg(result, ',') from history where action = 'stack.adopt'"));
        Assert.Contains("hidden-value", rig.Compose.SeenEnv(rig.Compose.Calls().Count) ?? "");                                   // the files the roll-out wrote carry the value
        var line = rig.Desk.Status(started.Value.Job).Value!.Log;
        Assert.Contains(line, l => l.StartsWith("adopted the running state as version 2"));
    }

    [Fact]
    public async Task An_edit_made_on_the_old_version_is_refused_once_and_a_version_put_back_on_purpose_goes_on()
    {
        await using var rig = await StartAsync();
        var box = rig.Engine.AddProject("dr", "web", "running", image: New);
        rig.Engine.EnvOf[box] = ["TOKEN=" + FakeEngine.Secret, "MODE=prod", "PATH=/usr/bin"];
        await rig.SeedAsync("dr");
        rig.Compose.Config(Rendered());
        var ct = TestContext.Current.CancellationToken;
        // a save that started from the stored (older) version: what runs is taken over and the edit is refused
        var stale = await rig.Desk.SaveAsync(Rig.Person, null, "dr", ComposeText, null, "edit", 1, true, "stack.edit", ct);
        Assert.Equal("stale_base", stale.Error?.Code);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
        Assert.Contains(New, await rig.ScalarAsync("select compose from stack_versions where version = 2"));
        // nothing further to take over: no third version, though the file Compose renders still compares as different
        Assert.Equal("none", (await rig.Drift.CheckAsync(Rig.Person, "dr", ct)).Code);
    }

    [Fact]
    public async Task The_edit_page_starts_from_what_runs()
    {
        await using var rig = await StartAsync();
        var box = rig.Engine.AddProject("dr", "web", "running", image: New);
        rig.Engine.EnvOf[box] = ["TOKEN=" + FakeEngine.Secret, "MODE=prod", "PATH=/usr/bin"];
        await rig.SeedAsync("dr");
        rig.Compose.Config(Rendered());
        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        var page = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/stacks/dr/edit?tab=text", admin.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
        Assert.Contains(New, page);
    }

    [Fact]
    public async Task No_difference_adopts_nothing()
    {
        await using var rig = await StartAsync();
        var box = rig.Engine.AddProject("dr", "web", "running", image: Old);
        rig.Engine.EnvOf[box] = ["TOKEN=" + FakeEngine.Secret, "MODE=prod", "PATH=/usr/bin"];
        await rig.SeedAsync("dr");
        rig.Compose.Config(Rendered());
        Assert.Equal("none", (await rig.Drift.CheckAsync(Rig.Person, "dr", default)).Code);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
    }

    [Fact]
    public async Task A_stack_that_does_not_run_has_no_drift()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "exited", image: New);
        await rig.SeedAsync("dr");
        rig.Compose.Config(Rendered());
        Assert.Equal("none", (await rig.Drift.CheckAsync(Rig.Person, "dr", default)).Code);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
    }

    [Fact]
    public async Task A_running_state_that_cannot_be_read_does_not_block_the_roll_out_and_the_job_says_so()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "running", image: Old);                                                              // a service of the stored file is missing in what runs
        await rig.SeedAsync("dr");
        rig.Compose.Config("{\"name\":\"dr\",\"services\":{\"web\":{\"image\":\"" + Old + "\"},\"worker\":{\"image\":\"" + Old + "\"}}}");
        var started = await rig.Desk.UpdateAsync(Rig.Person, null, "dr", null, true, default);
        Assert.True(started.Error is null, started.Error?.Code);
        Assert.Equal(1, started.Value!.Version);                                                                                 // from the stored version, as before
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Contains(rig.Desk.Status(started.Value.Job).Value!.Log, l => l.Contains("running state not readable, rollout from the stored version"));
    }

    /// <summary>Two services stored, one of them missing on the machine: the running state cannot be read, and the web service runs a newer image than the stored version names.</summary>
    private static async Task<Rig> StartUnreadableAsync()
    {
        var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "running", image: New);
        await rig.SeedAsync("dr", versions: 2);
        rig.Compose.Config(Two(Old));
        rig.Compose.ConfigMarked("newer", Two(New));
        return rig;
    }

    private static string Two(string web) => "{\"name\":\"dr\",\"services\":{\"web\":{\"image\":\"" + web + "\"},\"worker\":{\"image\":\"" + Old + "\"}}}";

    [Fact]
    public async Task An_edit_and_a_version_put_back_are_refused_when_the_state_cannot_be_read_and_an_older_image_would_start()
    {
        await using var rig = await StartUnreadableAsync();
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal([new ImageGap("web", Old, New)], (await rig.Drift.CheckAsync(Rig.Person, "dr", ct)).Gaps!);

        var edit = await rig.Desk.SaveAsync(Rig.Person, null, "dr", ComposeText + "# edit\n", null, "edit", 2, true, "stack.edit", ct);
        Assert.Equal("running_newer", edit.Error?.Code);
        var back = await rig.Desk.RestoreAsync(Rig.Person, null, "dr", 1, true, ct);
        Assert.Equal("running_newer", back.Error?.Code);
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.DoesNotContain("up", rig.Compose.Commands());

        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        var page = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/stacks/dr/edit?tab=text", admin.Token), ct)).Content.ReadAsStringAsync(ct);
        Assert.Contains("Gespeichert ist " + Old + ", es", page);                                   // the notice at the top names both images
        Assert.Contains("aber " + New + ".", page);

        // the way out: the text that names the images that run
        var good = await rig.Desk.SaveAsync(Rig.Person, null, "dr", ComposeText.Replace(Old, New) + "# config: newer\n", null, "as it runs", 2, true, "stack.edit", ct, wait: true);
        Assert.True(good.Error is null, good.Error?.Code);
        Assert.Equal(3, good.Value!.Version);
    }

    [Fact]
    public async Task A_stopped_service_does_not_keep_a_broken_stack_from_being_repaired()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "exited", image: New);
        rig.Engine.AddProject("dr", "worker", "running", image: Old);
        await rig.SeedAsync("dr");
        rig.Compose.Config("{\"name\":\"dr\",\"services\":{\"web\":{\"image\":\"" + Old + "\"},\"worker\":{\"image\":\"" + Old + "\"},\"gone\":{\"image\":\"" + Old + "\"}}}");
        var saved = await rig.Desk.SaveAsync(Rig.Person, null, "dr", ComposeText + "# repair\n", null, "repair", 1, true, "stack.edit", TestContext.Current.CancellationToken, wait: true);
        Assert.True(saved.Error is null, saved.Error?.Code);
        Assert.Equal(2, saved.Value!.Version);
    }

    [Fact]
    public async Task A_plain_update_is_refused_when_the_state_cannot_be_read_and_the_stored_version_is_older_than_what_runs()
    {
        await using var rig = await StartUnreadableAsync();
        var ct = TestContext.Current.CancellationToken;
        foreach (var version in new int?[] { null, 2 })
        {
            var refused = await rig.Desk.UpdateAsync(Rig.Person, null, "dr", version, false, ct);
            Assert.Equal("running_newer", refused.Error?.Code);
        }
        Assert.DoesNotContain(rig.Compose.ComposeCommands(), c => c is "pull" or "up");
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
    }

    /// <summary>Two services stored, one of them missing on the machine: the running state cannot be read, and the web service runs a newer image than the stored version names.</summary>
    private static async Task<Rig> StartUnreadableAsync()
    {
        var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "running", image: New);
        await rig.SeedAsync("dr", versions: 2);
        rig.Compose.Config(Two(Old));
        rig.Compose.ConfigMarked("newer", Two(New));
        return rig;
    }

    private static string Two(string web) => "{\"name\":\"dr\",\"services\":{\"web\":{\"image\":\"" + web + "\"},\"worker\":{\"image\":\"" + Old + "\"}}}";

    [Fact]
    public async Task An_edit_and_a_version_put_back_are_refused_when_the_state_cannot_be_read_and_an_older_image_would_start()
    {
        await using var rig = await StartUnreadableAsync();
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal([new ImageGap("web", Old, New)], (await rig.Drift.CheckAsync(Rig.Person, "dr", ct)).Gaps!);

        var edit = await rig.Desk.SaveAsync(Rig.Person, null, "dr", ComposeText + "# edit\n", null, "edit", 2, true, "stack.edit", ct);
        Assert.Equal("running_newer", edit.Error?.Code);
        var back = await rig.Desk.RestoreAsync(Rig.Person, null, "dr", 1, true, ct);
        Assert.Equal("running_newer", back.Error?.Code);
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.DoesNotContain("up", rig.Compose.Commands());

        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        var page = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/stacks/dr/edit?tab=text", admin.Token), ct)).Content.ReadAsStringAsync(ct);
        Assert.Contains("Gespeichert ist " + Old + ", es", page);                                   // the notice at the top names both images
        Assert.Contains("aber " + New + ".", page);

        // the way out: the text that names the images that run
        var good = await rig.Desk.SaveAsync(Rig.Person, null, "dr", ComposeText.Replace(Old, New) + "# config: newer\n", null, "as it runs", 2, true, "stack.edit", ct, wait: true);
        Assert.True(good.Error is null, good.Error?.Code);
        Assert.Equal(3, good.Value!.Version);
    }

    [Fact]
    public async Task A_stopped_service_does_not_keep_a_broken_stack_from_being_repaired()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "exited", image: New);
        rig.Engine.AddProject("dr", "worker", "running", image: Old);
        await rig.SeedAsync("dr");
        rig.Compose.Config("{\"name\":\"dr\",\"services\":{\"web\":{\"image\":\"" + Old + "\"},\"worker\":{\"image\":\"" + Old + "\"},\"gone\":{\"image\":\"" + Old + "\"}}}");
        var saved = await rig.Desk.SaveAsync(Rig.Person, null, "dr", ComposeText + "# repair\n", null, "repair", 1, true, "stack.edit", TestContext.Current.CancellationToken, wait: true);
        Assert.True(saved.Error is null, saved.Error?.Code);
        Assert.Equal(2, saved.Value!.Version);
    }

    [Fact]
    public async Task The_way_back_after_an_adopt_goes_to_the_stored_version_the_difference_was_found_against()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "running", image: New);
        await rig.SeedAsync("dr", versions: 2);                                                                                  // v1 and v2 ran; v2 is the stored current one
        rig.Compose.Config(Rendered());
        var found = await rig.Drift.CheckAsync(Rig.Person, "dr", default);
        Assert.Equal(("adopted", 3), (found.Code, found.Version));
        var store = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using var tx = await SqlTx.BeginAsync(rig.Db, default);
        var row = (await store.FindAsync(tx, "dr", default))!;
        Assert.Equal(3, row.CurrentVersion);
        Assert.Equal(2, await store.PreviousVersionAsync(tx, row.Id, 3, default));                                               // rule: previous = the newest version that ran below the adopted one, the stored one the app believed
    }

    [Fact]
    public async Task At_start_an_unknown_core_project_is_adopted_and_a_known_one_is_left()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("julos", "julos", "running");                                                                       // clean projects of the test; the stand-in engine has its own caddy and docker-app
        foreach (var known in new[] { "caddy", "docker-app", "db" }) await rig.SeedAsync(known, "core");
        var adopted = await rig.Drift.AdoptAtStartAsync(default);
        Assert.Equal(["julos"], adopted);
        Assert.Equal("core", await rig.ScalarAsync("select kind from stacks where name = 'julos'"));
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'julos'"));
        Assert.Equal("adopted at start", await rig.ScalarAsync("select note from stack_versions v join stacks s on s.id = v.stack_id where s.name = 'julos'"));
        Assert.Equal("start v1 core", await rig.ScalarAsync("select result from history where stack = 'julos' and action = 'stack.adopt'"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = 'caddy'"));      // a known one is left
        Assert.DoesNotContain(rig.Compose.Commands(), c => c is "up" or "pull" or "down");                                          // nothing is redeployed
        Assert.Empty(await rig.Drift.AdoptAtStartAsync(default));                                                                 // and a second start finds nothing new
    }

    // ---- the read door

    private static async Task<(Rig Rig, string Scoped, string Plain)> DoorAsync()
    {
        var rig = await StartAsync();
        await rig.SeedAsync("dr");
        await Run(rig,"update stacks set address = 'dr.example.com' where name = 'dr'", default);
        var scoped = Base.Accounts.ConnectRules.NewKey();
        var plain = Base.Accounts.ConnectRules.NewKey();
        await Run(rig,"insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, linked_at) values ($1, 'https://hub.example.com', 'Hub', 'https://hub.example.com/back', array['apps.read'], $2, now())", default, Guid.NewGuid(), Base.Accounts.ConnectRules.Hash(scoped));
        await Run(rig,"insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, linked_at) values ($1, 'https://caddy.example.com', 'Caddy', 'https://caddy.example.com/back', array['install'], $2, now())", default, Guid.NewGuid(), Base.Accounts.ConnectRules.Hash(plain));
        return (rig, scoped, plain);
    }

    private static async Task Run(Rig rig, string sql, CancellationToken ct, params object?[] args)
    {
        await using var tx = await SqlTx.BeginAsync(rig.Db, ct);
        await tx.ExecAsync(sql, ct, args);
        await tx.CommitAsync(ct);
    }

    private static HttpRequestMessage Ask(string url, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return request;
    }

    [Fact]
    public async Task The_state_door_wants_a_bearer_and_the_scope_and_answers_without_settings_or_secrets()
    {
        var (rig, scoped, plain) = await DoorAsync();
        await using var _ = rig;
        // the base's door answers 401 for every refusal (no key, a wrong key, a key without the scope)
        Assert.Equal(HttpStatusCode.Unauthorized, (await rig.Kit.Client.SendAsync(Ask("/api/apps/v1/state", null), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await rig.Kit.Client.SendAsync(Ask("/api/apps/v1/state", plain), TestContext.Current.CancellationToken)).StatusCode);
        var ok = await rig.Kit.Client.SendAsync(Ask("/api/apps/v1/state", scoped), TestContext.Current.CancellationToken);
        var body = await ok.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(ok.StatusCode == HttpStatusCode.OK, ok.StatusCode + " " + body);
        using var doc = JsonDocument.Parse(body);
        var app = doc.RootElement.GetProperty("apps").EnumerateArray().Single();
        Assert.Equal("dr", app.GetProperty("app").GetString());
        Assert.Equal("family", app.GetProperty("kind").GetString());
        Assert.Equal(1, app.GetProperty("version").GetInt32());
        Assert.Equal("1.0", app.GetProperty("tag").GetString());
        Assert.Equal(Old, app.GetProperty("image").GetString());
        Assert.Equal("dr.example.com", app.GetProperty("address").GetString());
        var names = app.EnumerateObject().Select(p => p.Name).ToList();
        Assert.DoesNotContain(names, n => n.Contains("env", StringComparison.OrdinalIgnoreCase) || n.Contains("secret", StringComparison.OrdinalIgnoreCase) || n.Contains("compose", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("services:", body);
    }
}
