using Base.Core;
using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Stacks;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// No update sets a stack back (decision 219): a list that is older than the stored version, a stored version that is older than what runs, and the images of one app that move together. Fake registry, stand-in engine and stand-in Compose; needs the test
/// database (BASE_TEST_DB).
/// </summary>
public partial class UpdateStaleTests
{
    private const string Web = "registry.example.com/dr/web:", V10 = Web + "1.0", V11 = Web + "1.1", V12 = Web + "1.2";
    private static readonly Actor Person = new("person", "Test Owner", null);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>One service of a rendered file as the stand-in engine's added containers look: two settings, the port, the volume and the network.</summary>
    private static string Service(string name, string image) =>
        "\"" + name + "\":{\"image\":\"" + image + "\",\"environment\":{\"TOKEN\":\"" + FakeEngine.Secret + "\",\"MODE\":\"prod\"},\"ports\":[{\"mode\":\"ingress\",\"host_ip\":\"127.0.0.1\",\"target\":80,\"published\":\"8081\",\"protocol\":\"tcp\"}],"
        + "\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\"}]}";

    private static string Rendered(string stack, params (string Name, string Image)[] services) =>
        "{\"name\":\"" + stack + "\",\"services\":{" + string.Join(",", services.Select(s => Service(s.Name, s.Image))) + "},\"volumes\":{\"data\":{\"name\":\"" + stack + "_data\"}},\"networks\":{\"default\":{\"name\":\"" + stack + "_default\"}}}";

    private static string File(params (string Name, string Image)[] services) => "services:\n" + string.Concat(services.Select(s => "  " + s.Name + ":\n    image: " + s.Image + "\n"));

    /// <summary>A file that says what an added container has; the stand-in Compose renders it for real, so a take-over can put the running images into it.</summary>
    private static string Real(params (string Name, string Image)[] services) => "# render\nservices:\n" + string.Concat(services.Select(s => "  " + s.Name + ":\n    image: " + s.Image
        + "\n    restart: unless-stopped\n    environment:\n      TOKEN: " + FakeEngine.Secret + "\n      MODE: prod\n    ports:\n      - 127.0.0.1:8081:80\n    volumes:\n      - data:/data\n")) + "volumes:\n  data:\n";

    private static string Add(UpdateDeskTests.Rig rig, string stack, string service, string image)
    {
        var box = rig.Engine.AddProject(stack, service, "running", image: image);
        rig.Engine.EnvOf[box] = ["TOKEN=" + FakeEngine.Secret, "MODE=prod", "PATH=/usr/bin"];
        return box;
    }

    /// <summary>The rig without its demo stack, so that a test sees only the stacks it makes.</summary>
    private static async Task<UpdateDeskTests.Rig> EmptyAsync(bool drift = false, TimeProvider? clock = null)
    {
        var rig = await UpdateDeskTests.StartAsync(drift: drift, clock: clock);
        var store = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using var tx = await SqlTx.BeginAsync(rig.Db, default);
        await store.DeleteAsync(tx, (await store.FindAsync(tx, "demo", default))!.Id, default);
        await tx.CommitAsync(default);
        return rig;
    }

    /// <summary>The stack "dr" with one service: the image its stored file names and the one its container runs; the first added container is number 107, so its fingerprint is that one.</summary>
    private static async Task<(UpdateDeskTests.Rig Rig, string Box)> DrAsync(string stored, string runs, string[] tags, bool drift = true, TimeProvider? clock = null, bool real = true)
    {
        var rig = await EmptyAsync(drift, clock);
        var box = Add(rig, "dr", "web", runs);
        rig.Engine.AddVolume("dr_data");
        await rig.AddStackAsync("dr", "family", real ? Real(("web", stored)) : File(("web", stored)), autoUpdate: true);
        rig.Compose.Config(Rendered("dr", ("web", stored)), "dr");
        rig.Registry.Tags["dr/web"] = tags;
        rig.Registry.Digests["dr/web:" + runs[(runs.LastIndexOf(':') + 1)..]] = FakeEngine.Digest(107);
        return (rig, box);
    }

    /// <summary>A stack with a service that runs a newer image than stored, another that has an update, and a stored service that is missing (so what runs cannot be read).</summary>
    private static async Task AddApartAsync(UpdateDeskTests.Rig rig)
    {
        Add(rig, "gap", "web", "registry.example.com/gap/web:1.2");
        Add(rig, "gap", "api", "registry.example.com/gap/api:1.0");
        var services = new[] { ("web", "registry.example.com/gap/web:1.0"), ("api", "registry.example.com/gap/api:1.0"), ("worker", "registry.example.com/gap/api:1.0") };
        await rig.AddStackAsync("gap", "family", File(services), autoUpdate: true);
        rig.Compose.Config(Rendered("gap", services), "gap");
        rig.Registry.Tags["gap/web"] = ["1.0", "1.1"];
        rig.Registry.Tags["gap/api"] = ["1.0", "1.1"];
    }

    private static Task<string> StoredAsync(UpdateDeskTests.Rig rig, string stack) =>
        rig.ScalarAsync("select v.compose from stacks s join stack_versions v on v.stack_id = s.id and v.version = s.current_version where s.name = '" + stack + "'");

    private static void NothingRolledOut(UpdateDeskTests.Rig rig)
    {
        Assert.DoesNotContain(rig.Compose.ComposeCommands(), c => c is "pull" or "up");
        Assert.DoesNotContain(rig.Engine.Writes(), w => w.Contains("/stop") || w.Contains("dockerapp-helper"));
    }

    [Fact]
    public async Task A_stale_list_never_writes_the_old_image_after_the_running_version_was_taken_over()
    {
        var (rig, box) = await DrAsync(V10, V10, ["1.0", "1.1"]);
        await using var dispose = rig;
        var scan = (await rig.Scanner.ScanAsync(true, default))!;
        Assert.Equal(V11, Assert.Single(scan.Candidates).NewRef);
        // updated outside the app, then the nightly backup takes what runs over; the list is the old one
        rig.Engine.SetImage(box, V12);
        Assert.Equal("adopted", (await rig.Kit.App.Services.GetRequiredService<DriftDesk>().CheckAsync(Person, "dr", Ct)).Code);
        rig.Compose.Config(Rendered("dr", ("web", V12)), "dr");
        rig.Engine.Clear();
        var outcome = await rig.Desk.UpdateStackAsync(Person, null, "dr", false, (s, st, _) => rig.Steps.Add(s + ":" + st), default);
        Assert.Equal("nothing_to_do", outcome.Code);
        Assert.True(outcome.Transient);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
        Assert.Contains(V12, await StoredAsync(rig, "dr"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stack_versions where compose like '%dr/web:1.1%'"));
        NothingRolledOut(rig);
    }

    [Fact]
    public async Task A_moved_tag_of_a_version_that_does_not_run_is_no_candidate()
    {
        await using var rig = await UpdateDeskTests.StartAsync(tags: ["1.0"]);
        rig.Registry.Digests["demo/web:1.0"] = FakeEngine.Digest(42);
        rig.Engine.SetImage("demo-web-1", "registry.example.com/demo/web:1.2");            // stored 1.0, running 1.2
        Assert.Empty((await rig.Scanner.ScanAsync(true, default))!.Candidates);
    }

    [Fact]
    public async Task A_moved_tag_of_the_running_tag_is_still_a_candidate()
    {
        await using var rig = await UpdateDeskTests.StartAsync(tags: ["1.0"]);
        rig.Registry.Digests["demo/web:1.0"] = FakeEngine.Digest(42);
        var c = Assert.Single((await rig.Scanner.ScanAsync(true, default))!.Candidates);
        Assert.Equal("moved", c.Source);
    }

    [Fact]
    public async Task An_unreadable_state_with_a_newer_image_is_refused_before_the_copy_and_leaves_no_mark()
    {
        var (rig, box) = await DrAsync(V10, V10, ["1.0", "1.1"], real: false);
        await using var dispose = rig;
        rig.Compose.Config(Rendered("dr", ("web", V10), ("worker", V10)), "dr");             // a stored service is missing: what runs cannot be read
        Assert.Single((await rig.Scanner.ScanAsync(true, default))!.Candidates);
        rig.Engine.SetImage(box, V12);                                                        // updated outside after the check
        rig.Engine.Clear();
        var outcome = await rig.Desk.UpdateStackAsync(UpdateDesk.Window, null, "dr", true, (s, st, _) => rig.Steps.Add(s + ":" + st), default);
        Assert.Equal("running_newer", outcome.Code);
        Assert.True(outcome.Transient);
        Assert.Empty(rig.Steps);
        NothingRolledOut(rig);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_failures"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from history where action = 'update.run'"));
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
    }

    [Fact]
    public async Task A_stack_updated_outside_is_taken_over_by_the_check_and_compared_from_there()
    {
        var (rig, box) = await DrAsync(V10, V12, ["1.0", "1.2", "1.3"]);
        await using var dispose = rig;
        var c = Assert.Single((await rig.Scanner.ScanAsync(true, default, byPerson: true))!.Candidates);   // the first take-over is a person's (decision 232)
        Assert.Equal(Web + "1.3", c.NewRef);                                                   // the file names no fingerprint, so none is written
        Assert.Equal("1.2", c.From);
        Assert.Equal("1.3", c.To);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
        Assert.Contains(V12, await StoredAsync(rig, "dr"));
        Assert.Contains(c.Image, await StoredAsync(rig, "dr"));
        Assert.Equal("docker", await rig.ScalarAsync("select who_kind from history where action = 'stack.adopt'"));
    }

    [Fact]
    public async Task The_window_leaves_a_stack_that_runs_another_version_and_updates_the_others()
    {
        var clock = new ManualTime(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var (rig, box) = await DrAsync(V10, V10, ["1.0", "1.1"], clock: clock);
        await using var dispose = rig;
        await AddApartAsync(rig);
        var scan = (await rig.Scanner.ScanAsync(true, default))!;
        // "worker" has no container: like a stopped stack it is offered the newer tag (decision 219); only the service that runs another image gets none
        Assert.Equal(["dr/web", "gap/api", "gap/worker"], scan.Candidates.Select(c => c.Stack + "/" + c.Service).Order());
        var other = Assert.Single(scan.Others);
        Assert.Equal("runs_other", other.State);
        Assert.Equal("registry.example.com/gap/web:1.0", other.Candidate.Image);
        Assert.StartsWith("registry.example.com/gap/web:1.2", other.Candidate.Runs);

        // read_updates and the page show the row, with the way to the file
        var rows = (await ReadUpdatesAsync(rig)).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal("runs_other", rows.Single(r => r.GetProperty("candidate").GetProperty("service").GetString() == "web" && r.GetProperty("candidate").GetProperty("stack").GetString() == "gap").GetProperty("state").GetString());
        var admin = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        var page = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/updates", admin.Token), Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("hand", RowWords.Of(page, "gap"));                   // the way to the settings of the stack
        Assert.True(page.Contains("runs other") || page.Contains("läuft anders"), "the state is not named");

        rig.Kit.App.Configuration["DOCKER_DRIFT"] = "off";                                   // the stand-in renders one file per project, so the roll-out of "dr" is checked without it
        rig.Compose.Config(Rendered("dr", ("web", V11)), "dr");
        rig.Compose.Effect("up", 1, (box, V11));
        var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), rig.Kit.App.Services.GetRequiredService<Base.Service.Zones>().Default);
        await rig.SetAsync(UpdateRules.WindowOnKey, "true");
        await rig.SetAsync(UpdateRules.WindowStartKey, local.Hour.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await rig.SetAsync(UpdateRules.WindowHoursKey, "2");
        try
        {
            var (run, _) = await rig.Runner.TickAsync(default);
            Assert.NotNull(run);
            for (var i = 0; i < 400 && rig.Runner.Find(run)!.Finished is null; i++) await Task.Delay(25, Ct);
            Assert.Equal(["dr"], rig.Runner.Find(run)!.Items.Select(i => i.Stack));
            Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'dr'"));
            Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'gap'"));
        }
        finally { await rig.Db.ExecAsync("delete from instance_settings where key like 'updates.%'", default); }
    }

    [Fact]
    public async Task Read_updates_leaves_out_a_candidate_that_no_longer_fits_the_stored_version()
    {
        await using var rig = await UpdateDeskTests.StartAsync();
        await rig.Scanner.ScanAsync(true, default);
        Assert.Single((await ReadUpdatesAsync(rig)).GetProperty("rows").EnumerateArray());
        await NewVersionAsync(rig, "demo", File(("web", "registry.example.com/demo/web:1.2"), ("db", "postgres:18")));
        Assert.Single(rig.Scanner.Current.Candidates);                                        // the list in memory is still the old one
        Assert.Empty((await ReadUpdatesAsync(rig)).GetProperty("rows").EnumerateArray());
    }

    // ---- an app of the catalog with a further image

    private const string Main = "registry.example.com/two/web", Store = "registry.example.com/two/store";

    /// <summary>The stack "two": the main image is container 107, the further one 108; the catalog knows them as 1.0.0 and has 1.1.0 (<paramref name="further"/>: with the further image's new fingerprint, or without one).</summary>
    private static async Task<(UpdateDeskTests.Rig Rig, string Web, string Store)> TwoAsync(bool further)
    {
        var rig = await EmptyAsync();
        var web = Add(rig, "two", "web", Main + ":1.0.0");
        var store = Add(rig, "two", "store", Store + ":1.0.0");
        rig.Engine.AddVolume("two_data");
        await rig.AddStackAsync("two", "family", File(("web", Main + "@" + FakeEngine.Digest(107)), ("store", Store + "@" + FakeEngine.Digest(108))), autoUpdate: true);
        Catalog(rig, "two",
            "{\"version\":\"1.0.0\",\"fingerprint\":\"" + FakeEngine.Digest(107) + "\",\"images\":{\"store\":\"" + FakeEngine.Digest(108) + "\"}}",
            "{\"version\":\"1.1.0\",\"fingerprint\":\"" + FakeEngine.Digest(201) + "\"" + (further ? ",\"images\":{\"store\":\"" + FakeEngine.Digest(202) + "\"}" : "") + "}");
        return (rig, web, store);
    }

    private static void Catalog(UpdateDeskTests.Rig rig, string app, params string[] versions) =>
        System.IO.File.WriteAllText(Path.Combine(rig.Data, "catalog.json"), "{\"apps\":[{\"id\":\"" + app + "\",\"versions\":[" + string.Join(",", versions) + "]}]}");

    [Fact]
    public async Task The_images_of_one_app_are_updated_together()
    {
        var (rig, web, store) = await TwoAsync(further: true);
        await using var dispose = rig;
        var scan = (await rig.Scanner.ScanAsync(true, default))!;
        Assert.Equal([Store + "@" + FakeEngine.Digest(202), Main + "@" + FakeEngine.Digest(201)], scan.Candidates.Select(c => c.NewRef).Order());
        rig.Compose.Config(Rendered("two", ("web", Main + "@" + FakeEngine.Digest(201)), ("store", Store + "@" + FakeEngine.Digest(202))), "two");
        rig.Compose.Effect("up", 1, (web, Main + "@" + FakeEngine.Digest(201)), (store, Store + "@" + FakeEngine.Digest(202)));
        var outcome = await rig.Desk.UpdateStackAsync(UpdateDesk.Window, null, "two", true, (s, st, _) => rig.Steps.Add(s + ":" + st), default);
        Assert.True(outcome.Ok, outcome.Code);
        var text = await StoredAsync(rig, "two");
        Assert.Contains(Main + "@" + FakeEngine.Digest(201), text);
        Assert.Contains(Store + "@" + FakeEngine.Digest(202), text);
    }

    [Fact]
    public async Task Images_that_move_together_get_the_proxy_line_once_on_the_service_behind_the_proxy()
    {
        var (rig, web, store) = await TwoAsync(further: true);
        await using var dispose = rig;
        var onProxy = "    networks:\n      - proxy\n";
        await rig.Db.ExecAsync("update stack_versions set compose = $1", default,
            "services:\n  web:\n    image: " + Main + "@" + FakeEngine.Digest(107) + "\n" + onProxy + "  store:\n    image: " + Store + "@" + FakeEngine.Digest(108) + "\n" + onProxy + "networks:\n  proxy:\n    external: true\n");
        await rig.Scanner.ScanAsync(true, default);
        // the entry that says which service sits behind the proxy (read at each look; the versions stay)
        var catalog = System.IO.File.ReadAllText(Path.Combine(rig.Data, "catalog.json")).Replace("\"id\":\"two\",", "\"id\":\"two\",\"install\":{\"label\":\"Two\",\"image\":\"" + Main
            + "\",\"images\":{\"store\":\"" + Store + "\"},\"compose\":\"services:\\n  web:\\n    image: {{image}}\\n  store:\\n    image: {{image:store}}\\n\",\"service\":\"web\",\"port\":8080},");
        System.IO.File.WriteAllText(Path.Combine(rig.Data, "catalog.json"), catalog);
        rig.Compose.Config(Rendered("two", ("web", Main + "@" + FakeEngine.Digest(201)), ("store", Store + "@" + FakeEngine.Digest(202))), "two");
        rig.Compose.Effect("up", 1, (web, Main + "@" + FakeEngine.Digest(201)), (store, Store + "@" + FakeEngine.Digest(202)));
        var outcome = await rig.Desk.UpdateStackAsync(Person, null, "two", false, (_, _, _) => { }, default);
        Assert.True(outcome.Ok, outcome.Code);
        var text = await StoredAsync(rig, "two");
        Assert.Contains(Main + "@" + FakeEngine.Digest(201), text);
        Assert.Contains(Store + "@" + FakeEngine.Digest(202), text);
        var line = text.IndexOf("BASE_PROXY_TRUSTED", StringComparison.Ordinal);
        Assert.True(line >= 0 && line == text.LastIndexOf("BASE_PROXY_TRUSTED", StringComparison.Ordinal), text);
        Assert.True(line < text.IndexOf("  store:", StringComparison.Ordinal), text);
    }

    [Fact]
    public async Task The_images_of_one_app_are_written_all_or_none()
    {
        var (rig, _, _) = await TwoAsync(further: true);
        await using var dispose = rig;
        await rig.Scanner.ScanAsync(true, default);
        // the further image no longer is the one the candidate was made for: the main image's candidate still fits and is not written either
        await NewVersionAsync(rig, "two", File(("web", Main + "@" + FakeEngine.Digest(107)), ("store", Store + "@" + FakeEngine.Digest(300))));
        rig.Engine.Clear();
        Assert.Equal("nothing_to_do", (await rig.Desk.UpdateStackAsync(Person, null, "two", false, (_, _, _) => { }, default)).Code);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'two'"));
        NothingRolledOut(rig);
    }

    [Fact]
    public async Task A_further_image_without_a_new_fingerprint_offers_nothing_and_the_row_says_why()
    {
        var (rig, _, _) = await TwoAsync(further: false);
        await using var dispose = rig;
        var scan = (await rig.Scanner.ScanAsync(true, default))!;
        Assert.Empty(scan.Candidates);
        var row = Assert.Single((await ReadUpdatesAsync(rig)).GetProperty("rows").EnumerateArray());
        Assert.Equal("manual", row.GetProperty("state").GetString());
        Assert.Equal("unpinned", row.GetProperty("code").GetString());
    }

    [Fact]
    public async Task An_app_with_one_image_is_offered_as_before()
    {
        await using var rig = await EmptyAsync();
        Add(rig, "one", "web", "registry.example.com/one/web:1.0.0");
        await rig.AddStackAsync("one", "family", File(("web", "registry.example.com/one/web@" + FakeEngine.Digest(107))), autoUpdate: true);
        Catalog(rig, "one", "{\"version\":\"1.0.0\",\"fingerprint\":\"" + FakeEngine.Digest(107) + "\"}", "{\"version\":\"1.1.0\",\"fingerprint\":\"" + FakeEngine.Digest(201) + "\"}");
        var scan = (await rig.Scanner.ScanAsync(true, default))!;
        var c = Assert.Single(scan.Candidates);
        Assert.Equal("registry.example.com/one/web@" + FakeEngine.Digest(201), c.NewRef);
        Assert.Equal(("1.0.0", "1.1.0"), (c.From, c.To));
        Assert.Empty(scan.Others);
    }

    // ---- helpers

    private static async Task NewVersionAsync(UpdateDeskTests.Rig rig, string stack, string compose)
    {
        var store = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using var tx = await SqlTx.BeginAsync(rig.Db, default);
        var row = (await store.FindAsync(tx, stack, default))!;
        var number = await store.AddVersionAsync(tx, row.Id, new NewVersion(compose, "", "outside", "adopt", "test"), default);
        await store.SetCurrentAsync(tx, row.Id, number, default);
        await tx.CommitAsync(default);
    }

    /// <summary>What the tool <c>read_updates</c> answers to an owner.</summary>
    private static async Task<JsonElement> ReadUpdatesAsync(UpdateDeskTests.Rig rig)
    {
        var owner = await rig.Kit.AddPersonAsync("Test Owner " + Guid.NewGuid().ToString("N")[..6], "owner");
        var data = rig.Kit.App.Services.GetRequiredService<DataSources>().Write;
        string token;
        await using (var tx = await SqlTx.BeginAsync(data, Ct))
        {
            token = (await new AccessTokenStore(data).CreateAsync(tx, owner.Id, owner.Id, "laptop", 30, false, DateTimeOffset.UtcNow, Ct))!.Token;
            await tx.CommitAsync(Ct);
        }
        var body = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "read_updates", arguments = new { } } });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        var response = await rig.Kit.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("result");
        var text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.False(result.GetProperty("isError").GetBoolean(), text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }
}
