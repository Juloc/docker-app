using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Data;
using DockerApp.Adopt;
using DockerApp.Machine;
using DockerApp.Stacks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Slice 2, taking over what runs (decisions 59 and 68): the finding of projects by their labels, the mapping of a host path under the roots (and the refusal of everything outside, by name and by symbolic link), the rebuilt file (no value of the
/// environment in it), the check that blocks, the take-over as one write (rows, history, files of mode 0600), the second take-over refused, a file that changed, the budgets and the flow without script. Made-up names only. Needs the test
/// database (BASE_TEST_DB) for the page and service tests.
/// </summary>
public partial class AdoptTests
{
    [GeneratedRegex(@"calls=(\d+), trips=(\d+), statements=(\d+), bytes=(\d+)")] private static partial Regex Counts();
    [GeneratedRegex(@"calls=(\d+), trips=(\d+), kb=(\d+)")] private static partial Regex Budget();
    [GeneratedRegex(@"name=""seen"" value=""([0-9a-f]{32})""")] private static partial Regex SeenField();

    private const string NotesCompose = "services:\n  web:\n    image: registry.example.com/notes/web:1.0\n    ports:\n      - \"127.0.0.1:8081:80\"\n    environment:\n      TOKEN: ${TOKEN}\n    volumes:\n      - data:/data\nvolumes:\n  data:\n";
    private const string NotesConfig = "{\"name\":\"notes\",\"services\":{\"web\":{\"image\":\"registry.example.com/notes/web:1.0\",\"environment\":{\"TOKEN\":\"${TOKEN}\"},\"ports\":[{\"mode\":\"ingress\",\"host_ip\":\"127.0.0.1\",\"target\":80,\"published\":\"8081\",\"protocol\":\"tcp\"}],\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\"}]}},\"volumes\":{\"data\":{\"name\":\"notes_data\"}}}";
    private const string BadConfig = "{\"name\":\"bad\",\"services\":{\"web\":{\"image\":\"registry.example.com/bad/web:1.0\",\"privileged\":true}}}";
    private const string EnvSecret = "env-value-not-a-real-secret";

    // ------------------------------------------------------------------ pure: the roots

    [Fact]
    public void Roots_are_pairs_of_clean_paths_and_a_host_path_maps_under_a_root_by_whole_names()
    {
        var roots = ImportPaths.Parse("/opt/stacks=/import/1, /srv/more=/import/2,half,/a=relative,/b/../c=/import/3", out var ignored);
        Assert.Equal(["/opt/stacks", "/srv/more"], roots.Select(r => r.Host));
        Assert.Equal(["half", "/a=relative", "/b/../c=/import/3"], ignored);                                    // an unclean pair widens nothing

        var found = ImportPaths.Map(roots, "/opt/stacks/notes/compose.yml");
        Assert.Equal(("/opt/stacks", "notes/compose.yml", "/import/1/notes/compose.yml"), (found!.Root.Host, found.Relative, found.InContainer));
        Assert.Equal("/import/2/x", ImportPaths.Map(roots, "/srv/more//./x/")!.InContainer);                    // empty and "." parts and the slash at the end are cleaned
        Assert.Equal("/import/1", ImportPaths.Map(roots, "/opt/stacks")!.InContainer);
        foreach (var outside in new[] { "/opt/stacks-x/notes", "/opt", "/etc/passwd", "opt/stacks/notes", "/opt/stacks/../../etc", "/opt/stacks/a\\b", "/opt/stacks/a\0b", "", null })
            Assert.Null(ImportPaths.Map(roots, outside));
        Assert.Null(ImportPaths.Map([], "/opt/stacks/notes"));
        Assert.Equal("/opt/stacks/notes", ImportPaths.FolderOf("/opt/stacks/notes/compose.yml"));
    }

    [Fact]
    public void The_names_of_a_settings_file_and_the_values_a_compose_file_asks_for_are_found_without_a_value()
    {
        Assert.Equal(["A", "B_2"], EnvText.Names("A=1\n# C=3\n export B_2 = x\n=bad\n"));
        Assert.Equal(["TOKEN"], EnvText.Missing("a: ${TOKEN}\nb: ${MODE:-prod}\nc: $$ESCAPED\nd: ${GIVEN}", ["GIVEN"]));
        Assert.Equal(["PLAIN"], EnvText.Missing("a: $PLAIN\n", []));
    }

    // ------------------------------------------------------------------ the disk: the real place of a file

    private sealed class Folders : IDisposable
    {
        public DirectoryInfo Root { get; } = Directory.CreateTempSubdirectory("importroot");
        public DirectoryInfo Outside { get; } = Directory.CreateTempSubdirectory("outside");

        public ImportFiles Files => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_IMPORT_ROOTS"] = "/opt/stacks=" + Root.FullName }).Build(), NullLogger<ImportFiles>.Instance);

        public void Dispose() { Root.Delete(true); Outside.Delete(true); }
    }

    [Fact]
    public void A_file_is_read_under_a_root_and_every_way_out_of_it_ends_in_outside()
    {
        using var f = new Folders();
        Directory.CreateDirectory(Path.Combine(f.Root.FullName, "notes"));
        File.WriteAllText(Path.Combine(f.Root.FullName, "notes", "compose.yml"), "services: {}\n");
        File.WriteAllText(Path.Combine(f.Outside.FullName, "secret.yml"), "services: {leak: {}}\n");
        var files = f.Files;

        var good = files.Read("/opt/stacks/notes/compose.yml", 1000);
        Assert.Equal(("ok", "services: {}\n", "/opt/stacks", "notes/compose.yml"), (good.Code, good.Text, good.Root, good.Relative));
        Assert.Equal("missing", files.Read("/opt/stacks/notes/nothing.yml", 1000).Code);
        Assert.Equal("not_a_file", files.Read("/opt/stacks/notes", 1000).Code);
        Assert.Equal("too_large", files.Read("/opt/stacks/notes/compose.yml", 5).Code);
        Assert.Equal("outside", files.Read("/opt/stacks/../etc/hostname", 1000).Code);                           // ".." never passes
        Assert.Equal("outside", files.Read("/etc/hostname", 1000).Code);

        // a link to a file outside, a link to a folder outside (a file reached through it), and a link that loops
        if (OperatingSystem.IsWindows()) return;
        File.CreateSymbolicLink(Path.Combine(f.Root.FullName, "notes", "leak.yml"), Path.Combine(f.Outside.FullName, "secret.yml"));
        Directory.CreateSymbolicLink(Path.Combine(f.Root.FullName, "door"), f.Outside.FullName);
        File.CreateSymbolicLink(Path.Combine(f.Root.FullName, "loop"), Path.Combine(f.Root.FullName, "loop"));
        Assert.Equal("outside", files.Read("/opt/stacks/notes/leak.yml", 1000).Code);
        Assert.Equal("outside", files.Read("/opt/stacks/door/secret.yml", 1000).Code);
        Assert.Equal("missing", files.Read("/opt/stacks/loop", 1000).Code);
        // a link that stays inside is followed
        File.CreateSymbolicLink(Path.Combine(f.Root.FullName, "alias.yml"), "notes/compose.yml");
        Assert.True(files.Read("/opt/stacks/alias.yml", 1000).Ok);
        // no root mounted at all, and a root that is named but not there
        Assert.Equal("no_roots", new ImportFiles(new ConfigurationBuilder().Build(), NullLogger<ImportFiles>.Instance).Read("/opt/stacks/notes/compose.yml", 1000).Code);
        Assert.Equal("root_missing", new ImportFiles(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_IMPORT_ROOTS"] = "/opt/stacks=/nonexistent-" + Guid.NewGuid().ToString("N") }).Build(), NullLogger<ImportFiles>.Instance).Read("/opt/stacks/x", 1000).Code);
    }

    [Fact]
    public void An_open_file_is_asked_where_it_really_is_and_one_that_lies_outside_the_root_is_not_read()
    {
        using var f = new Folders();
        var inside = Path.Combine(f.Root.FullName, "a.yml");
        var outside = Path.Combine(f.Outside.FullName, "b.yml");
        File.WriteAllText(inside, "x");
        File.WriteAllText(outside, "y");
        var root = ImportFiles.RealPath(f.Root.FullName)!;
        using (var open = new FileStream(inside, FileMode.Open, FileAccess.Read)) Assert.True(ImportFiles.IsUnder(open, root));
        using (var open = new FileStream(outside, FileMode.Open, FileAccess.Read)) Assert.False(ImportFiles.IsUnder(open, root));
        using (var open = new FileStream(inside, FileMode.Open, FileAccess.Read)) Assert.False(ImportFiles.IsUnder(open, root + "/other"));
        Assert.Equal("ok", f.Files.Read("/opt/stacks/a.yml", 10).Code);
        Assert.Equal("too_large", f.Files.Read("/opt/stacks/a.yml", 0).Code);                     // the size is that of the open file
    }

    // ------------------------------------------------------------------ pure: the rebuilt file

    private static RebuildService Service(string name = "web", IReadOnlyList<MountInfo>? mounts = null, IReadOnlyList<string>? networks = null, IReadOnlyList<PortMap>? ports = null) =>
        new(name, "registry.example.com/notes/web:1.0@sha256:" + new string('a', 64), ["TOKEN", "MODE"], ports ?? [new PortMap("127.0.0.1", 8081, 80, "tcp")], mounts ?? [new MountInfo("volume", "notes_data", "/data", true)],
            networks ?? ["notes_default"], null, "unless-stopped", null, [new KeyValuePair<string, string>("app.note", "a $ sign")], null, [], false);

    [Fact]
    public void A_rebuilt_file_names_the_settings_but_holds_no_value_and_passes_the_same_check()
    {
        var rebuilt = Rebuild.Build("notes", [Service()]);
        Assert.Equal(["MODE", "TOKEN"], rebuilt.EnvNames);
        Assert.Contains("TOKEN: \"${TOKEN}\"", rebuilt.Yaml);
        Assert.Contains("image: \"registry.example.com/notes/web:1.0@sha256:" + new string('a', 64) + "\"", rebuilt.Yaml);
        Assert.Contains("app.note: \"a $$ sign\"", rebuilt.Yaml);                                               // a "$" in a value stays one for Compose
        Assert.Contains("restart: \"unless-stopped\"", rebuilt.Yaml);
        Assert.Contains("name: \"notes_data\"", rebuilt.Yaml);                                                  // the project's own volume, by its own name
        Assert.False(JsonDocument.Parse(rebuilt.ConfigJson).RootElement.GetProperty("services").GetProperty("web").TryGetProperty("networks", out _));      // the stack's own default network is not written
        var check = ComposeCheck.Run(rebuilt.ConfigJson, ComposeContext.For("notes", []));
        Assert.True(check.Ok, string.Join(", ", check.Refusals.Select(f => f.Code)));
    }

    [Fact]
    public void A_rebuilt_file_marks_what_is_not_the_projects_own_as_external_and_the_check_says_what_it_thinks_of_it()
    {
        // the proxy network is allowed external, another one is not; a path of the host is refused; a port on every interface is a warning
        var ok = Rebuild.Build("notes", [Service(networks: ["notes_default", "proxy"])]);
        Assert.Contains("external: true", ok.Yaml);
        Assert.True(ComposeCheck.Run(ok.ConfigJson, ComposeContext.For("notes", [])).Ok);
        var other = ComposeCheck.Run(Rebuild.Build("notes", [Service(networks: ["elsewhere"])]).ConfigJson, ComposeContext.For("notes", []));
        Assert.Contains("elsewhere:external_not_allowed", other.Refusals.Select(f => f.Code));
        var bind = ComposeCheck.Run(Rebuild.Build("notes", [Service(mounts: [new MountInfo("bind", "/srv/config", "/config", false)])]).ConfigJson, ComposeContext.For("notes", []));
        Assert.Contains("web:bind_mount", bind.Refusals.Select(f => f.Code));
        var open = ComposeCheck.Run(Rebuild.Build("notes", [Service(ports: [new PortMap(null, 8081, 80, "tcp")])]).ConfigJson, ComposeContext.For("notes", []));
        Assert.True(open.Ok);
        Assert.Contains("web:port_all_interfaces", open.Warnings.Select(f => f.Code));
        // an anonymous volume has no source; a service whose command is not the image's is named
        var anonymous = Rebuild.Build("notes", [Service(mounts: [new MountInfo("volume", new string('b', 64), "/cache", true)]) with { CommandDiffers = true }]);
        Assert.DoesNotContain(new string('b', 64), anonymous.Yaml);
        Assert.Equal(["web"], anonymous.CommandDiffers);
    }

    // ------------------------------------------------------------------ the app: pages and services

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit { get; init; }
        public required FakeEngine Engine { get; init; }
        public required FakeCompose Compose { get; init; }
        public required string Data { get; init; }
        public required DirectoryInfo Root { get; init; }
        public required string Owner { get; init; }

        public async Task<(string Html, HttpResponseMessage Response)> GetAsync(string url)
        {
            var request = Kit.Get(url, Owner);
            request.Headers.Add("Accept-Language", "en");
            var response = await Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
            return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
        }

        public async Task<(string Html, HttpResponseMessage Response)> PostAsync(string url, params (string, string)[] fields)
        {
            var request = Kit.Post(url, Owner, fields);
            request.Headers.Add("Accept-Language", "en");
            var response = await Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
            return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
        }

        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            await Engine.DisposeAsync();
            Compose.Dispose();
            Root.Delete(true);
            try { Directory.Delete(Data, true); } catch (IOException) { }
        }
    }

    private static Dictionary<string, string> Where(string project) => new()
    {
        ["com.docker.compose.project.working_dir"] = "/opt/stacks/" + project,
        ["com.docker.compose.project.config_files"] = "/opt/stacks/" + project + "/compose.yml",
    };

    /// <summary>The machine: the stand-in's own stacks, "notes" (its file is under a root, with a settings file beside it), "bad" (its file breaks a rule), "gone" (its file is not there: rebuilt) and "tasks" (no file recorded: rebuilt).</summary>
    private static async Task<Rig> StartAsync()
    {
        var engine = new FakeEngine();
        engine.AddProject("notes", "web", "running", Where("notes"));
        engine.AddProject("bad", "web", "running", Where("bad"));
        engine.AddProject("gone", "web", "exited", Where("gone") .Concat(new Dictionary<string, string> { ["app.note"] = "hello" }).ToDictionary());
        engine.AddProject("tasks", "web", "running", new() { ["io.julos.kind"] = "app" });
        var compose = new FakeCompose(engine);
        compose.Config(NotesConfig, "notes");
        compose.Config(BadConfig, "bad");
        var root = Directory.CreateTempSubdirectory("import");
        foreach (var (project, text) in new[] { ("notes", NotesCompose), ("bad", "services:\n  web:\n    image: registry.example.com/bad/web:1.0\n    privileged: true\n") })
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, project));
            File.WriteAllText(Path.Combine(root.FullName, project, "compose.yml"), text);
        }
        File.WriteAllText(Path.Combine(root.FullName, "notes", ".env"), "TOKEN=" + EnvSecret + "\n");
        var data = Directory.CreateTempSubdirectory("adoptdata").FullName;
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
            b.Configuration["BASE_DATA"] = data;
            b.Configuration["DOCKER_IMPORT_ROOTS"] = "/opt/stacks=" + root.FullName;
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        return new Rig { Kit = kit, Engine = engine, Compose = compose, Data = data, Root = root, Owner = owner.Token };
    }

    private static void KeepsItsBudget(string url, HttpResponseMessage response)
    {
        var counts = Counts().Match(response.Headers.GetValues("X-Base-Counts").Single());
        var budget = Budget().Match(response.Headers.GetValues("X-Base-Budget").Single());
        Assert.True(counts.Success && budget.Success, url);
        Assert.True(int.Parse(counts.Groups[1].Value) <= Math.Min(1, int.Parse(budget.Groups[1].Value)), $"{url}: {counts.Groups[1]} service calls");
        Assert.True(int.Parse(counts.Groups[2].Value) <= int.Parse(budget.Groups[2].Value), $"{url}: {counts.Groups[2]} trips, budget {budget.Groups[2]}");
        Assert.True(int.Parse(counts.Groups[4].Value) <= int.Parse(budget.Groups[3].Value) * 1000, $"{url}: {counts.Groups[4]} bytes, budget {budget.Groups[3]} kB");
    }

    [Fact]
    public async Task The_list_finds_the_projects_by_their_labels_says_where_each_file_was_found_and_keeps_its_budget()
    {
        await using var rig = await StartAsync();
        var (html, response) = await rig.GetAsync("/adopt");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        KeepsItsBudget("/adopt", response);
        foreach (var name in new[] { "notes", "bad", "gone", "tasks", "demo", "shop", "caddy", "docker-app" }) Assert.Contains(">" + name + "<", html);
        Assert.DoesNotContain(">hand-made<", html);                                                           // a container with no project is no stack
        Assert.Contains("/opt/stacks/notes/compose.yml", html);                                               // the file: the root and the path under it
        Assert.Contains("Rebuilt", html);                                                                     // "gone" and "tasks": no file to read
        Assert.Contains("1 refused", html);                                                                   // "bad": a rule refuses it
        Assert.Contains("Fits", html);                                                                        // "notes"
        Assert.DoesNotContain(EnvSecret, html);
        // nothing was started, stopped or removed by looking, and Compose was only asked to render
        Assert.Empty(rig.Engine.Writes());
        Assert.All(rig.Compose.Commands(), c => Assert.Equal("config", c));
    }

    [Fact]
    public async Task One_project_shows_its_file_with_line_numbers_the_check_and_a_form_with_a_proposal_and_never_a_setting()
    {
        await using var rig = await StartAsync();
        var (html, response) = await rig.GetAsync("/adopt/notes");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        KeepsItsBudget("/adopt/notes", response);
        Assert.Contains("dk-lines", html);
        Assert.Contains("registry.example.com/notes/web:1.0", html);                                          // the file, read only
        Assert.DoesNotContain("<textarea", html);
        Assert.Matches(SeenField(), html);                                                                    // the fingerprint of what is shown travels with the form
        Assert.Contains(@"name=""_token""", html);
        Assert.Matches(@"<option value=""foreign"" selected", html);                                           // a sensible proposal
        Assert.Contains("Settings found beside the file: 1", html);
        Assert.DoesNotContain(EnvSecret, html);
        Assert.DoesNotContain("name=\"env\"", html);

        Assert.Matches(@"<option value=""family"" selected", (await rig.GetAsync("/adopt/tasks")).Html);        // the family's label
        var desk = rig.Kit.App.Services.GetRequiredService<AdoptDesk>();
        Assert.Equal("core", (await desk.OneAsync("caddy", [], TestContext.Current.CancellationToken)).Item!.Kind);   // a core name (the check may still refuse the file, but the proposal is core)
        Assert.Equal("core", (await desk.OneAsync("docker-app", [], TestContext.Current.CancellationToken)).Item!.Kind);
        Assert.Equal("foreign", (await desk.OneAsync("shop", [], TestContext.Current.CancellationToken)).Item!.Kind);
        Assert.Equal(HttpStatusCode.NotFound, (await rig.GetAsync("/adopt/nope")).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rig.GetAsync("/adopt/Bad%20Name")).Response.StatusCode);
    }

    [Fact]
    public async Task A_refusal_of_the_check_takes_the_button_away_and_a_post_is_refused_all_the_same()
    {
        await using var rig = await StartAsync();
        var (html, _) = await rig.GetAsync("/adopt/bad");
        Assert.Contains("Privileged mode gives a container the whole machine.", html);
        Assert.DoesNotContain("name=\"seen\"", html);                                                         // no form to take it over
        Assert.Contains("cannot be taken over as it is", html);

        var seen = "0".PadLeft(32, '0');
        var (posted, response) = await rig.PostAsync("/adopt/bad", ("kind", "foreign"), ("note", ""), ("seen", seen));
        Assert.NotEqual(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", default));
    }

    [Fact]
    public async Task Taking_over_is_one_write_with_a_version_history_and_files_and_changes_nothing_on_the_machine()
    {
        await using var rig = await StartAsync();
        var (detail, _) = await rig.GetAsync("/adopt/notes");
        var seen = SeenField().Match(detail).Groups[1].Value;
        rig.Engine.Clear();

        var (_, response) = await rig.PostAsync("/adopt/notes", ("kind", "family"), ("note", "from the old manager"), ("seen", seen));
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/stacks/notes", response.Headers.Location!.OriginalString);

        var row = (await rig.Db.QueryAsync("select kind, current_version, auto_update from stacks where name = 'notes'", r => (r.GetString(0), r.GetInt32(1), r.GetBoolean(2)), default)).Single();
        Assert.Equal(("family", 1, true), row);
        var version = (await rig.Db.QueryAsync("select version, compose, author_kind, author_id, note, env, digests::text from stack_versions", r => (r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetFieldValue<byte[]>(5), r.GetString(6)), default)).Single();
        Assert.Equal((1, NotesCompose, "adopt", "Test Owner", "from the old manager"), (version.Item1, version.Item2, version.Item3, version.Item4, version.Item5));
        Assert.DoesNotContain(EnvSecret, System.Text.Encoding.UTF8.GetString(version.Item6));                  // sealed, never plain in the table
        Assert.Contains(FakeEngine.Digest(107), version.Item7);                                            // the fingerprint of the image that runs, by service
        var line = (await rig.Db.QueryAsync("select who_kind, who_id, action, stack, result from history", r => (r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)), default)).Single();
        Assert.Equal(("person", "Test Owner", "stack.adopt", "notes", "file v1 family"), line);
        Assert.DoesNotContain(EnvSecret, line.Item5);

        var folder = Path.Combine(rig.Data, "stacks", "notes");
        Assert.Equal(NotesCompose, await File.ReadAllTextAsync(Path.Combine(folder, "compose.yml"), TestContext.Current.CancellationToken));
        Assert.Equal("TOKEN=" + EnvSecret + "\n", await File.ReadAllTextAsync(Path.Combine(folder, ".env"), TestContext.Current.CancellationToken));
        if (!OperatingSystem.IsWindows())
            foreach (var name in new[] { "compose.yml", ".env" })
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(folder, name)));
        Assert.Empty(Directory.GetDirectories(folder));                                                       // the scratch folder of the check is gone

        // not a container touched, not a compose command but the rendering of a file, and the page of the stack says it is taken over
        Assert.Empty(rig.Engine.Writes());
        Assert.All(rig.Compose.Commands(), c => Assert.Equal("config", c));
        var (stack, _) = await rig.GetAsync("/stacks/notes?tab=versions");
        Assert.Contains("/stacks/notes/versions/1", stack);
        Assert.DoesNotContain("/adopt/notes", (await rig.GetAsync("/stacks")).Html);
        Assert.DoesNotContain(">notes<", (await rig.GetAsync("/adopt")).Html);                                  // gone from the list
    }

    [Fact]
    public async Task A_second_take_over_is_refused_and_so_is_a_file_that_changed_after_it_was_shown()
    {
        await using var rig = await StartAsync();
        var (detail, _) = await rig.GetAsync("/adopt/notes");
        var seen = SeenField().Match(detail).Groups[1].Value;

        // the file changes between the look and the click: nothing is taken
        await File.WriteAllTextAsync(Path.Combine(rig.Root.FullName, "notes", "compose.yml"), NotesCompose + "# changed\n", TestContext.Current.CancellationToken);
        var (changed, changedResponse) = await rig.PostAsync("/adopt/notes", ("kind", "foreign"), ("note", ""), ("seen", seen));
        Assert.NotEqual(HttpStatusCode.SeeOther, changedResponse.StatusCode);
        Assert.Contains("The file changed after it was shown.", changed);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", default));
        Assert.False(Directory.Exists(Path.Combine(rig.Data, "stacks", "notes")));

        var (again, _) = await rig.GetAsync("/adopt/notes");
        var (_, first) = await rig.PostAsync("/adopt/notes", ("kind", "foreign"), ("note", ""), ("seen", SeenField().Match(again).Groups[1].Value));
        Assert.Equal(HttpStatusCode.SeeOther, first.StatusCode);
        var (second, secondResponse) = await rig.PostAsync("/adopt/notes", ("kind", "foreign"), ("note", ""), ("seen", SeenField().Match(again).Groups[1].Value));
        Assert.NotEqual(HttpStatusCode.SeeOther, secondResponse.StatusCode);
        Assert.Contains("already taken over", second);
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", default));
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from stack_versions", default));
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from history", default));
        Assert.NotEqual(HttpStatusCode.OK, (await rig.GetAsync("/adopt/notes")).Response.StatusCode);          // nothing left to look at
    }

    [Fact]
    public async Task A_wrong_kind_a_long_note_and_a_wrong_fingerprint_are_shown_at_their_fields_and_nothing_is_written()
    {
        await using var rig = await StartAsync();
        var (detail, _) = await rig.GetAsync("/adopt/notes");
        var seen = SeenField().Match(detail).Groups[1].Value;
        var (html, response) = await rig.PostAsync("/adopt/notes", ("kind", "mine"), ("note", new string('x', 501)), ("seen", "short"));
        Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", default));
        Assert.True(html.Contains("field-error") || html.Contains("aria-invalid"), "the wrong fields are shown at once");
        Assert.NotEqual(HttpStatusCode.SeeOther, (await rig.PostAsync("/adopt/notes", ("kind", "foreign"), ("note", ""), ("seen", seen[..31] + (seen[31] == '0' ? "1" : "0")))).Response.StatusCode);
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_is_rebuilt_from_what_runs_with_no_value_of_the_environment_and_can_be_taken_over()
    {
        await using var rig = await StartAsync();
        var (html, response) = await rig.GetAsync("/adopt/gone");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("rebuilt from the running containers", html);
        Assert.Contains("The file is not there (any more).", html);
        Assert.Contains("TOKEN: &quot;${TOKEN}&quot;", html.Replace("\"", "&quot;").Replace("&quot;&quot;", "&quot;"), StringComparison.Ordinal);
        Assert.DoesNotContain(FakeEngine.Secret, html);                                                       // no value of an environment, anywhere
        Assert.DoesNotContain("prod\"", html);
        Assert.Contains("MODE, TOKEN", html);                                                                 // the names that need a value later
        Assert.Contains("app.note", html);                                                                    // a label that is not the image's

        var seen = SeenField().Match(html).Groups[1].Value;
        var (_, posted) = await rig.PostAsync("/adopt/gone", ("kind", "foreign"), ("note", ""), ("seen", seen));
        Assert.Equal(HttpStatusCode.SeeOther, posted.StatusCode);
        var version = (await rig.Db.QueryAsync("select compose, env from stack_versions", r => (r.GetString(0), r.IsDBNull(1)), default)).Single();
        Assert.Contains("TOKEN: \"${TOKEN}\"", version.Item1);
        Assert.DoesNotContain(FakeEngine.Secret, version.Item1);
        Assert.True(version.Item2);                                                                           // no settings sealed: there are none to read
        Assert.Contains("rebuilt v1", await rig.Db.ScalarAsync<string>("select result from history", default));
        Assert.DoesNotContain(FakeEngine.Secret, await File.ReadAllTextAsync(Path.Combine(rig.Data, "stacks", "gone", "compose.yml"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Nothing_of_the_environment_values_stands_in_what_the_engine_read_for_a_rebuild()
    {
        await using var rig = await StartAsync();
        var access = rig.Kit.App.Services.GetRequiredService<Docker.DockerAccess>();
        var one = await access.RebuildAsync("tasks-web-1", TestContext.Current.CancellationToken);
        Assert.True(one.Ok);
        Assert.Equal(["MODE", "TOKEN"], one.Value!.EnvNames.Order());                                         // PATH is the image's own
        Assert.DoesNotContain(FakeEngine.Secret, JsonSerializer.Serialize(one.Value));
        Assert.Equal("unless-stopped", one.Value.Restart);
        Assert.Contains(one.Value.Ports, p => p is { HostIp: "127.0.0.1", HostPort: 8081, Port: 80 });
        Assert.Single(one.Value.Mounts);
        Assert.EndsWith("@" + FakeEngine.Digest(110), one.Value.Image);                                   // pinned to the fingerprint of the image that runs
        Assert.Equal("bad_value", (await access.RebuildAsync("bad name;x", TestContext.Current.CancellationToken)).Code);
        Assert.Equal("not_found", (await access.RebuildAsync("nothing-1", TestContext.Current.CancellationToken)).Code);
    }

    [Fact]
    public async Task The_line_the_note_and_the_link_on_a_stack_lead_to_the_take_over_and_go_when_all_are_taken()
    {
        await using var rig = await StartAsync();
        // the row menu of a stack that runs and is not kept leads to the take over; when every stack is in the table the link is gone
        var sheet = "/stacks";
        var (before, _) = await rig.GetAsync(sheet);
        Assert.Contains(@"href=""/adopt/demo""", before);
        foreach (var name in new[] { "notes", "bad", "gone", "tasks", "demo", "shop", "caddy", "docker-app" })
            await rig.Db.ExecAsync("insert into stacks (id, name, kind) values ($1, $2, 'foreign')", default, Guid.NewGuid(), name);
        Assert.DoesNotContain(@"href=""/adopt/demo""", (await rig.GetAsync(sheet)).Html);
        var (empty, _) = await rig.GetAsync("/adopt");
        Assert.Contains("Nothing to take over", empty);
    }

    [Fact]
    public void A_model_may_list_what_could_be_taken_over_but_neither_read_a_file_nor_take_anything_over()
    {
        Assert.NotNull(typeof(ListAdoptable).GetCustomAttribute<Base.Service.ToolAttribute>());
        Assert.NotNull(typeof(ReadAdoptable).GetCustomAttribute<Base.Service.NoToolAttribute>());               // a file may hold a secret that was written into it
        Assert.NotNull(typeof(AdoptStackByPerson).GetCustomAttribute<Base.Service.NoToolAttribute>());                  // the owner's look-first decision (59)
        Assert.Equal("docker.write", new AdoptStackByPerson(null!).Info.Permission);
        Assert.Equal("docker.read", new ListAdoptable(null!, null!, null!, null!).Info.Permission);
    }

    [Fact]
    public async Task Without_docker_the_list_says_so_and_a_post_is_refused_cleanly()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var request = kit.Get("/adopt", owner.Token);
        request.Headers.Add("Accept-Language", "en");
        var response = await kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Docker does not answer", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var posted = await kit.Client.SendAsync(kit.Post("/adopt/notes", owner.Token, ("kind", "foreign"), ("note", ""), ("seen", new string('a', 32))), TestContext.Current.CancellationToken);
        Assert.NotEqual(HttpStatusCode.SeeOther, posted.StatusCode);
    }

    [Fact]
    public async Task A_core_stack_is_taken_over_only_by_a_person_never_the_app_itself_and_the_edit_path_can_do_it_by_itself()
    {
        await using var rig = await StartAsync();
        var desk = rig.Kit.App.Services.GetRequiredService<AdoptDesk>();
        var ct = TestContext.Current.CancellationToken;
        var person = new Actor("person", "Test Owner", null);

        async Task<Base.Core.Result<Adopted>> TakeAsync(string name, bool byPerson, bool automatic)
        {
            await using var tx = await SqlTx.BeginAsync(rig.Db, ct);
            var result = await desk.TakeOverAsync(tx, byPerson ? person : new Actor("ai", "tool", "chat"), byPerson, new AdoptInput(name, "core", "", new string('0', 32)), automatic, ct);
            if (result.Ok) await tx.CommitAsync(ct);
            return result;
        }

        Assert.Equal("protected", (await TakeAsync("docker-app", true, false)).Error!.Code);                  // the app's own stack: never, not even by a person
        Assert.Equal("protected", (await TakeAsync("docker-app", true, true)).Error!.Code);
        Assert.Equal("person_only", (await TakeAsync("caddy", false, false)).Error!.Code);                     // a core stack: not by a tool
        Assert.NotEqual("person_only", (await TakeAsync("caddy", true, false)).Error?.Code);                  // by a person it goes on to the look (the file may still be refused)
        Assert.NotEqual("protected", (await TakeAsync("caddy", true, false)).Error?.Code);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks where name = 'docker-app'", default));

        // the edit path: no fingerprint, the kind the look proposes
        await using (var tx = await SqlTx.BeginAsync(rig.Db, ct))
        {
            var taken = await desk.TakeOverForEditAsync(tx, person, true, "notes", ct);
            Assert.True(taken.Ok, taken.Error?.Code);
            await tx.CommitAsync(ct);
        }
        Assert.Equal(("foreign", 1), (await rig.Db.QueryAsync("select kind, current_version from stacks where name = 'notes'", r => (r.GetString(0), r.GetInt32(1)), default)).Single());
    }

    [Fact]
    public async Task The_page_of_a_live_stack_that_is_not_kept_answers_200_with_its_file_and_the_first_save_takes_it_over()
    {
        await using var rig = await StartAsync();
        var ct = TestContext.Current.CancellationToken;
        // user test F32: the versions tab and the Compose editor exist for a stack the app does not keep
        var (versions, versionsResponse) = await rig.GetAsync("/stacks/notes?tab=versions");
        Assert.Equal(HttpStatusCode.OK, versionsResponse.StatusCode);
        Assert.Contains("No versions yet", versions);
        var (editor, editorResponse) = await rig.GetAsync("/stacks/notes/edit?tab=text");
        Assert.Equal(HttpStatusCode.OK, editorResponse.StatusCode);
        Assert.Contains("registry.example.com/notes/web:1.0", editor);
        Assert.Contains("does not keep this stack yet", editor);
        var (history, historyResponse) = await rig.GetAsync("/stacks/notes?tab=history");
        Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks where name = 'notes'", ct));
        // looking and checking change nothing
        await rig.PostAsync("/stacks/notes/edit?tab=text", ("do", "check_text"), ("base", ""), ("compose", NotesCompose.Replace(":1.0", ":1.1")));
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks where name = 'notes'", ct));
        // the first save takes the stack over (version 1) and saves the edit as the next version
        var (_, saved) = await rig.PostAsync("/stacks/notes/edit?tab=text", ("do", "save"), ("base", ""), ("compose", NotesCompose.Replace(":1.0", ":1.1")), ("note", "first edit"));
        Assert.NotEqual(HttpStatusCode.NotFound, saved.StatusCode);
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from stacks where name = 'notes'", ct));
        Assert.True(await rig.Db.ScalarAsync<long>("select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = 'notes'", ct) >= 2);
    }

    // ------------------------------------------------------------------ review of 13 Dec (ADOPT-1, 2, 3, 5, 6, 10)

    [Fact]
    public void A_rebuilt_file_keeps_an_own_and_an_external_volume_and_network_of_the_same_short_name_apart()
    {
        var both = Service(mounts: [new MountInfo("volume", "notes_data", "/data", true), new MountInfo("volume", "data", "/other", true)], networks: ["notes_net", "net"]);
        var top = JsonDocument.Parse(Rebuild.Build("notes", [both]).ConfigJson).RootElement;
        var volumes = top.GetProperty("volumes");
        Assert.Equal(2, volumes.EnumerateObject().Count());
        var service = top.GetProperty("services").GetProperty("web");
        var sources = service.GetProperty("volumes").EnumerateArray().Select(v => v.GetProperty("source").GetString()!).ToList();
        Assert.Equal(["notes_data", "data"], sources.Select(k => volumes.GetProperty(k).GetProperty("name").GetString()));
        Assert.False(volumes.GetProperty(sources[0]).TryGetProperty("external", out _));
        Assert.True(volumes.GetProperty(sources[1]).GetProperty("external").GetBoolean());
        var networks = top.GetProperty("networks");
        var used = service.GetProperty("networks").EnumerateObject().Select(n => n.Name).ToList();
        Assert.Equal(2, used.Count);
        Assert.Equal(["net", "notes_net"], used.Select(k => networks.GetProperty(k).GetProperty("name").GetString()).Order());
    }

    [Fact]
    public void What_the_owner_saw_covers_the_exceptions_a_one_click_take_over_would_grant()
    {
        var project = new FoundProject("notes", null, [], [], false);
        Analysis Look(params Finding[] refusals) => new(project, new AdoptSource("file"), "services: {}\n", "", 0, [], new CheckResult(refusals, []), [], [], new Dictionary<string, string>(), "foreign");
        var bind = new Finding("web", "bind_mount", new StackException("bind_mount", "/srv/a", "/a"));
        var port = new Finding("web", "port_low", new StackException("port", "80"));
        var one = Look(bind);
        Assert.Equal(one.Seen, Look(bind).Seen);
        Assert.Equal(Look(bind, port).Seen, Look(port, bind).Seen);                                           // the order of the findings is no change
        Assert.NotEqual(one.Seen, Look(bind, port).Seen);                                                     // an exception that was revoked meanwhile shows up as one more refusal
        Assert.NotEqual(one.Seen, Look().Seen);
    }

    [Fact]
    public async Task A_stack_whose_settings_the_app_does_not_know_is_not_taken_over_by_itself_but_a_person_can_do_it_on_its_page()
    {
        await using var rig = await StartAsync();
        var desk = rig.Kit.App.Services.GetRequiredService<AdoptDesk>();
        var ct = TestContext.Current.CancellationToken;
        var person = new Actor("person", "Test Owner", null);
        async Task<Base.Core.Result<Adopted>> ByItselfAsync(string name)
        {
            await using var tx = await SqlTx.BeginAsync(rig.Db, ct);
            var result = await desk.TakeOverForEditAsync(tx, person, true, name, ct);
            if (result.Ok) await tx.CommitAsync(ct);
            return result;
        }

        // rebuilt from what runs: the names TOKEN and MODE have no value
        Assert.Equal("values_missing", (await ByItselfAsync("tasks")).Error!.Code);
        // a file whose settings file cannot be read (here it is a folder)
        File.Delete(Path.Combine(rig.Root.FullName, "notes", ".env"));
        Directory.CreateDirectory(Path.Combine(rig.Root.FullName, "notes", ".env"));
        Assert.Equal("values_missing", (await ByItselfAsync("notes")).Error!.Code);
        // a file that asks for a value no settings file gives
        Directory.Delete(Path.Combine(rig.Root.FullName, "notes", ".env"));
        Assert.Equal("values_missing", (await ByItselfAsync("notes")).Error!.Code);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", ct));
        Assert.Empty(rig.Engine.Writes());
        // the person on the page of the stack sees the names and can still take it over
        var (html, _) = await rig.GetAsync("/adopt/tasks");
        var (_, posted) = await rig.PostAsync("/adopt/tasks", ("kind", "foreign"), ("note", ""), ("seen", SeenField().Match(html).Groups[1].Value));
        Assert.Equal(HttpStatusCode.SeeOther, posted.StatusCode);
    }

    [Fact]
    public async Task Take_over_all_leaves_out_a_rebuilt_stack_and_says_why()
    {
        await using var rig = await StartAsync();
        var (html, response) = await rig.GetAsync("/adopt/all");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("rebuilt, or its settings have no value", html);
        Assert.DoesNotContain("name=\"seen_gone\"", html);
        Assert.DoesNotContain("name=\"seen_tasks\"", html);
        Assert.Contains("name=\"seen_notes\"", html);
    }

    [Fact]
    public async Task A_path_in_the_file_that_is_relative_blocks_the_take_over_for_good()
    {
        await using var rig = await StartAsync();
        // a stand-in for Compose that renders a relative bind source under the folder of the file it was given, as the real one does
        var cli = rig.Compose.Cli;
        File.Move(cli, cli + "-orig");
        await File.WriteAllTextAsync(cli, """
            #!/bin/sh
            d="$(dirname "$0")"
            for a in "$@"; do
              [ "$prev" = "-f" ] && f="$a"
              prev="$a"
              [ "$a" = "config" ] && [ -n "$f" ] && grep -q relative-marker "$f" && {
                printf '{"name":"rel","services":{"web":{"image":"registry.example.com/rel/web:1.0","volumes":[{"type":"bind","source":"%s/data","target":"/data"}]}}}' "$(dirname "$f")"; exit 0; }
            done
            exec "$d/docker-orig" "$@"
            """.Replace("\r", ""), TestContext.Current.CancellationToken);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(cli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.CreateDirectory(Path.Combine(rig.Root.FullName, "rel"));
        await File.WriteAllTextAsync(Path.Combine(rig.Root.FullName, "rel", "compose.yml"), "# relative-marker\nservices:\n  web:\n    image: registry.example.com/rel/web:1.0\n    volumes:\n      - ./data:/data\n", TestContext.Current.CancellationToken);
        rig.Engine.AddProject("rel", "web", "running", Where("rel"));
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        var look = (await rig.Kit.App.Services.GetRequiredService<AdoptDesk>().OneAsync("rel", [], TestContext.Current.CancellationToken)).Item!;
        Assert.Equal(["relative_path"], look.Blockers);
        Assert.Null(look.Check);                                                                              // nothing for an exception to cover
        var (html, _) = await rig.GetAsync("/adopt/rel");
        Assert.Contains("relative path", html);
        Assert.DoesNotContain("name=\"seen\"", html);
    }
}
