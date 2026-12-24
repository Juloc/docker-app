using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Install;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Renewals one after another with a REAL Docker (decision 252), what <c>renewAll</c> would promise (withdrawn, decision 255): three apps installed over the store's door and renewed one after another with <c>replace</c>. One with its own database ends on the new version with its rows; one with a change of its own is
/// named as blocked in the list, refused and keeps its containers; one whose new version does not get healthy is put back to the old one with its data. Only in the step of the build workflow that asks for it, on GitHub's throw-away runner.
/// </summary>
public sealed class RenewRealDockerTests : IAsyncLifetime
{
    private const string Mine = "dockerapp.roundtrip", Self = "dockerapp-renew-self", Socket = "/var/run/docker.sock", Image = "docker.io/library/alpine";
    private const string Good = "rnok", Changed = "rnblocked", Bad = "rnsick", Extra = "rnextra";
    private const string Why = "Runs only on GitHub's throw-away runner, in the step that asks for it.";

    private AppKit? _kit;
    private string _data = "", _self = "", _key = "";

    public static bool Asked => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && Environment.GetEnvironmentVariable("DOCKERAPP_REAL_DOCKER") == "1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private T Get<T>() where T : notnull => _kit!.App.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        if (!Asked) return;
        var containers = await DockerAsync("ps", "-a", "--format", "{{.Names}}|{{.Label \"base.probe\"}}|{{.Label \"" + Mine + "\"}}");
        var foreign = containers.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.EndsWith("||", StringComparison.Ordinal));
        Assert.True(foreign == 0, $"Refused: this Docker holds {foreign} containers the test did not make.");
        _data = Directory.CreateTempSubdirectory("renewdata").FullName;
        _self = (await DockerAsync("run", "-d", "--name", Self, "--label", Mine + "=1", "--label", "com.docker.compose.project=" + Self, "--label", "com.docker.compose.service=app", "--network", "none", "postgres:18", "sleep", "900")).Trim().Split('\n')[^1];
        _kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = Socket;
            b.Configuration["DOCKER_SELF_ID"] = _self;
            b.Configuration["BASE_DATA"] = _data;
            b.Configuration["DOCKER_DRIFT"] = "on";
            b.Configuration["DOCKER_CATALOG"] = Path.Combine(_data, "catalog.json");
            b.Services.AddSingleton(new GuardTiming(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(1), 2, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(1), 0));
        });
        _key = Base.Accounts.ConnectRules.NewKey();
        await Get<NpgsqlDataSource>().ExecAsync("insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, linked_at) values ($1, 'https://hub.example.com', 'Store', 'https://hub.example.com/back', array['install'], $2, now())", Ct, Guid.NewGuid(), Base.Accounts.ConnectRules.Hash(_key));
    }

    public async ValueTask DisposeAsync()
    {
        if (!Asked) return;
        foreach (var stack in new[] { Good, Changed, Bad, Extra }) await RunAsync("docker", "compose", "-p", stack, "down", "-v", "--timeout", "2");
        await RunAsync("docker", "rm", "-f", "-v", Self);
        if (_kit is not null) await _kit.DisposeAsync();
    }

    private static async Task<(int Code, string Text, string Errors)> RunAsync(string program, params string[] args)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var output = p.StandardOutput.ReadToEndAsync(Ct);
        var errors = p.StandardError.ReadToEndAsync(Ct);
        await p.WaitForExitAsync(Ct);
        return (p.ExitCode, await output, await errors);
    }

    private static async Task<string> DockerAsync(params string[] args)
    {
        var (code, text, errors) = await RunAsync("docker", args);
        Assert.True(code == 0, "docker " + string.Join(' ', args.Take(3)) + " ended with " + code + ": " + text + errors);
        return text;
    }

    private static async Task<string> FingerprintAsync(string tag)
    {
        await DockerAsync("pull", "-q", "alpine:" + tag);
        var digest = (await DockerAsync("inspect", "--format", "{{index .RepoDigests 0}}", "alpine:" + tag)).Trim();
        return digest[(digest.IndexOf('@') + 1)..];
    }

    private static async Task<string> IdsAsync(string stack) =>
        string.Join(",", (await DockerAsync("ps", "-a", "-q", "--no-trunc", "--filter", "label=com.docker.compose.project=" + stack)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));

    private static async Task<string> ImageOfAsync(string stack) => (await DockerAsync("inspect", "--format", "{{.Config.Image}}", stack + "-web-1")).Trim();

    private static string Web(string check, bool volume) => $"""
          web:
            image: {"{{image}}"}
            command: ["sleep", "3600"]
            healthcheck:
              test: ["CMD-SHELL", "{check}"]
              interval: 1s
              retries: 3
        {(volume ? "    volumes:\n      - data:/data\n" : "")}
        """;

    /// <summary>Each app has releases of its own: a catalog names no fingerprint twice. With <paramref name="next"/> each app has its newer version too.</summary>
    private void Catalog(IReadOnlyDictionary<string, string> old, IReadOnlyDictionary<string, string>? next = null)
    {
        const string database = "  db:\n    image: postgres:17\n    environment:\n      POSTGRES_PASSWORD: test-throwaway\n    volumes:\n      - rows:/var/lib/postgresql/data\n    healthcheck:\n      test: [\"CMD-SHELL\", \"pg_isready -h 127.0.0.1 -U postgres\"]\n      interval: 1s\n      retries: 60\n";
        object App(string id, string compose) => new
        {
            id,
            versions = next is null ? new[] { new { version = "1.0.0", fingerprint = old[id] } } : [new { version = "1.0.0", fingerprint = old[id] }, new { version = "1.1.0", fingerprint = next[id] }],
            install = new { label = id, image = Image, compose, service = "web", port = 8080, database = false, reach = "home" },
        };
        var apps = new[]
        {
            App(Good, "services:\n" + Web("true", false) + "\n" + database + "volumes:\n  rows:\n"),
            App(Changed, "services:\n" + Web("true", false) + "\n"),
            App(Extra, "services:\n" + Web("true", false) + "\n"),
            // healthy only on the old release: the new one never gets healthy
            App(Bad, "services:\n" + Web("grep -q '^3\\\\.16' /etc/alpine-release", true) + "\nvolumes:\n  data:\n"),
        };
        System.IO.File.WriteAllText(Path.Combine(_data, "catalog.json"), JsonSerializer.Serialize(new { apps }));
    }

    private async Task<HttpResponseMessage> DoorAsync(HttpMethod method, string path, string? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        return await _kit!.Client.SendAsync(request, Ct);
    }

    private async Task<InstallView> InstallAsync(string app, bool replace)
    {
        var answer = await DoorAsync(HttpMethod.Post, "/api/install/v1/installs", "{\"app\":\"" + app + "\"" + (replace ? ",\"replace\":true" : "") + "}");
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.IsSuccessStatusCode, app + ": " + text);
        using var doc = JsonDocument.Parse(text);
        var id = doc.RootElement.GetProperty("id").GetString()!;
        var desk = Get<InstallDesk>();
        for (var i = 0; i < 900 && desk.Find(id) is not { Done: true }; i++) await Task.Delay(200, Ct);
        return desk.Find(id)!;
    }

    private static string Told(InstallView v) => v.Outcome + " [" + string.Join("; ", v.Steps.Select(s => s.Key + "=" + s.State + ":" + s.Detail)) + "] " + string.Join(", ", v.Warnings);

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task Several_apps_are_renewed_one_after_another_and_none_loses_anything()
    {
        var old = new Dictionary<string, string> { [Good] = await FingerprintAsync("3.20"), [Changed] = await FingerprintAsync("3.18"), [Bad] = await FingerprintAsync("3.16"), [Extra] = await FingerprintAsync("3.14") };
        var next = new Dictionary<string, string> { [Good] = await FingerprintAsync("3.21"), [Changed] = await FingerprintAsync("3.19"), [Bad] = await FingerprintAsync("3.17"), [Extra] = await FingerprintAsync("3.15") };
        await DockerAsync("pull", "-q", "postgres:17");
        Catalog(old);
        foreach (var app in new[] { Good, Changed, Bad, Extra })
        {
            var made = await InstallAsync(app, false);
            Assert.True(made.Outcome!.StartsWith("ok", StringComparison.Ordinal), app + ": " + Told(made));
        }
        await DockerAsync("exec", Good + "-db-1", "psql", "-h", "127.0.0.1", "-U", "postgres", "-c", "create table keep(v int); insert into keep values (1), (2), (3)");
        await DockerAsync("exec", Bad + "-web-1", "sh", "-c", "echo mine > /data/keep");

        // a person's own change: a published port
        var person = new Actor("person", "Test Owner", null);
        var stored = (await Get<NpgsqlDataSource>().ScalarAsync<string>("select v.compose from stacks s join stack_versions v on v.stack_id = s.id and v.version = s.current_version where s.name = '" + Changed + "'", Ct))!;
        var own = await Get<DeployDesk>().SaveAsync(person, null, Changed, stored.Replace("    command:", "    ports:\n      - 127.0.0.1:18092:80\n    command:", StringComparison.Ordinal), null, "a port of my own", null, true, "stack.edit", Ct, wait: true);
        Assert.True(own.Ok && own.Value!.DeployError is null, own.Error?.Code ?? own.Value?.DeployError);
        var kept = await IdsAsync(Changed);

        // started beside the app with one port no file of the app's says, the image the same
        var folder = Path.Combine(_data, "stacks", Extra);
        var beside = Path.Combine(_data, "beside.yml");
        await System.IO.File.WriteAllTextAsync(beside, "services:\n  web:\n    ports:\n      - 127.0.0.1:18093:80\n", Ct);
        await DockerAsync("compose", "-p", Extra, "-f", Path.Combine(folder, "compose.yml"), "-f", beside, "up", "-d");
        var extra = await IdsAsync(Extra);

        Catalog(old, next);
        await Get<InstallDesk>().LookRenewalsAsync(Ct);
        using (var list = JsonDocument.Parse(await (await DoorAsync(HttpMethod.Get, "/api/install/v1/apps")).Content.ReadAsStringAsync(Ct)))
        {
            Assert.False(list.RootElement.TryGetProperty("renewAll", out _));   // withdrawn until dev versions need a release (decision 255)
            var apps = list.RootElement.GetProperty("apps").EnumerateArray().ToDictionary(a => a.GetProperty("id").GetString()!, a => a);
            Assert.Equal("own_changes", apps[Changed].GetProperty("renewBlocked").GetString());
            Assert.True(apps[Changed].TryGetProperty("renewCheckedAt", out _));
            Assert.False(apps[Good].TryGetProperty("renewBlocked", out var good), good.ToString());
            Assert.False(apps[Bad].TryGetProperty("renewBlocked", out var bad), bad.ToString());
            Assert.Equal("runs_unlike_stored", apps[Extra].GetProperty("renewBlocked").GetString());
        }

        var first = await InstallAsync(Good, true);
        Assert.True(first.Outcome!.StartsWith("ok", StringComparison.Ordinal), Told(first));
        var second = await InstallAsync(Changed, true);
        Assert.True(second.Outcome == "own_changes", Told(second));
        var third = await InstallAsync(Bad, true);
        Assert.True(third.Outcome == "not_running" && third.Warnings.Contains("put_back"), Told(third));

        // another version would drop the port without anybody looking: refused with the list's own word, nothing stopped
        var fourth = await InstallAsync(Extra, true);
        Assert.True(fourth.Outcome == "runs_unlike_stored" && fourth.Warnings.Contains("runs:web ports"), Told(fourth));
        Assert.Equal(extra, await IdsAsync(Extra));

        Assert.EndsWith(next[Good], await ImageOfAsync(Good), StringComparison.Ordinal);
        Assert.Equal("3", (await DockerAsync("exec", Good + "-db-1", "psql", "-h", "127.0.0.1", "-U", "postgres", "-Atc", "select count(*) from keep")).Trim());
        Assert.Equal(kept, await IdsAsync(Changed));
        Assert.EndsWith(old[Bad], await ImageOfAsync(Bad), StringComparison.Ordinal);
        Assert.Equal("mine", (await DockerAsync("exec", Bad + "-web-1", "cat", "/data/keep")).Trim());
        for (var i = 0; i < 60 && (await DockerAsync("inspect", "--format", "{{.State.Health.Status}}", Bad + "-web-1")).Trim() != "healthy"; i++) await Task.Delay(500, Ct);
        Assert.Equal("healthy", (await DockerAsync("inspect", "--format", "{{.State.Health.Status}}", Bad + "-web-1")).Trim());

        // the same version is a repair: it goes on and names what the containers had more
        Catalog(old);
        await Get<InstallDesk>().LookRenewalsAsync(Ct);
        using (var list = JsonDocument.Parse(await (await DoorAsync(HttpMethod.Get, "/api/install/v1/apps")).Content.ReadAsStringAsync(Ct)))
            Assert.False(list.RootElement.GetProperty("apps").EnumerateArray().Single(a => a.GetProperty("id").GetString() == Extra).TryGetProperty("renewBlocked", out var still), still.ToString());
        var repair = await InstallAsync(Extra, true);
        Assert.True(repair.Outcome!.StartsWith("ok", StringComparison.Ordinal) && repair.Warnings.Contains("runs:web ports"), Told(repair));
    }
}
