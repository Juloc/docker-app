using System.Net;
using DockerApp.Stacks;
using Base.Data;
using Base.Service;
using DockerApp.Versions;

namespace DockerApp.Tests;

/// <summary>The settings page of a stack, its windows and the text page (decision 264): every change is a new version, a secret is in no page without the show step, nobody without docker.write sees a key, and no tool reads a value.</summary>
public partial class VersionTests
{
    [Fact]
    public async Task The_settings_page_shows_a_secret_only_by_name_and_every_window_saves_the_next_version()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web1));
        var (page, response) = await rig.GetAsync("/stacks/demo/settings");
        KeepsItsBudget("/stacks/demo/settings", response);
        Assert.DoesNotContain("hunter2", page);
        Assert.DoesNotContain("TOPSECRET", page);
        Assert.Contains("does not arrive", page);                       // SECRET_TOKEN stands in .env and no service names it
        Assert.Contains("/stacks/demo/change/var", page);
        Assert.Contains("/stacks/demo/text", page);
        Assert.Contains("hunter2", (await rig.GetAsync("/stacks/demo/settings?show=web%2FDB_PASSWORD")).Html);
        Assert.DoesNotContain("hunter2", (await rig.GetAsync("/stacks/demo/change/var?svc=web&var=DB_PASSWORD")).Html);

        var (_, saved) = await rig.PostAsync("/stacks/demo/change/var?svc=web&var=MODE", ("base", "2"), ("value", "slow"));
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        Assert.Equal("/stacks/demo/settings", saved.Headers.Location!.OriginalString);
        var third = await rig.VersionAsync(3);
        Assert.Equal((File1.Replace("MODE: fast", "MODE: slow"), Env1, "env:set MODE"), (third.Compose, third.Env, third.Note));

        // an empty field keeps a secret
        await rig.PostAsync("/stacks/demo/change/var?svc=web&var=DB_PASSWORD", ("base", "3"), ("value", ""));
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));

        await rig.PostAsync("/stacks/demo/change/storage", ("base", "3"), ("add", "storage"), ("svc", "db"), ("kind", "own"), ("new", "pg"), ("target", "/var/lib/postgresql"));
        Assert.Equal(third.Compose.Replace("    image: postgres:18\n", "    image: postgres:18\n    volumes:\n      - pg:/var/lib/postgresql\n\nvolumes:\n  pg:\n"), (await rig.VersionAsync(4)).Compose);

        // the value of no service gets to one
        var (_, reached) = await rig.PostAsync("/stacks/demo/change/var", ("do", "reach"), ("svc", "web"), ("var", "SECRET_TOKEN"), ("base", "4"));
        Assert.Equal(HttpStatusCode.SeeOther, reached.StatusCode);
        Assert.Contains("      SECRET_TOKEN: \"${SECRET_TOKEN}\"\n", (await rig.VersionAsync(5)).Compose);

        var history = string.Concat(await rig.Db.QueryAsync("select coalesce(target,'') || result || action from history", r => r.GetString(0), default));
        Assert.DoesNotContain("TOPSECRET", history);
        Assert.Contains("stack.setting", history);
    }

    [Fact]
    public async Task A_refusal_stands_in_the_window_with_the_key_that_allows_it_and_what_was_typed_stays()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web1, ",\"volumes\":[{\"type\":\"bind\",\"source\":\"/mnt/media\",\"target\":\"/media\"}]"));
        var (window, response) = await rig.PostAsync("/stacks/demo/change/storage", ("base", "2"), ("svc", "web"), ("kind", "folder"), ("path", "/mnt/media"), ("target", "/media"));
        Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Contains("value=\"/mnt/media\"", window);
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stack_exceptions"));

        // the key says yes to exactly what the window named (decision 265); anything else allows nothing
        var shown = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(window, "name=\"allow\" value=\"([^\"]*)\"").Groups[1].Value);
        Assert.StartsWith("bind_mount /mnt/media -> /media rw", shown);
        (string, string)[] typed = [("base", "2"), ("svc", "web"), ("kind", "folder"), ("path", "/mnt/media"), ("target", "/media")];
        await rig.PostAsync("/stacks/demo/change/storage", [.. typed, ("allow", shown.Replace("media", "other"))]);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stack_exceptions"));
        var (_, saved) = await rig.PostAsync("/stacks/demo/change/storage", [.. typed, ("allow", shown)]);
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_exceptions"));
        Assert.Contains("- /mnt/media:/media", (await rig.VersionAsync(3)).Compose);
    }

    [Fact]
    public async Task The_text_page_keeps_a_secret_and_saves_with_one_key()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web1));
        var (page, response) = await rig.GetAsync("/stacks/demo/text");
        KeepsItsBudget("/stacks/demo/text", response);
        Assert.DoesNotContain("hunter2", page);
        Assert.Contains("healthcheck:", page);
        var typed = TextDots.Hide(File1).Replace("interval: 30s", "interval: 20s");
        var (_, saved) = await rig.PostAsync("/stacks/demo/text", ("base", "2"), ("compose", typed));
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        Assert.Equal(File1.Replace("interval: 30s", "interval: 20s"), (await rig.VersionAsync(3)).Compose);
    }

    [Theory]
    [InlineData("/stacks/demo/edit", "/stacks/demo/settings")]
    [InlineData("/stacks/demo/edit?tab=env", "/stacks/demo/settings")]
    [InlineData("/stacks/demo/edit?tab=text", "/stacks/demo/text")]
    [InlineData("/stacks/demo/env/new", "/stacks/demo/settings")]
    [InlineData("/stacks/demo/env/SECRET_TOKEN/edit", "/stacks/demo/settings")]
    [InlineData("/stacks/demo?tab=env", "/stacks/demo/settings")]
    [InlineData("/stacks/demo?tab=compose", "/stacks/demo/settings")]
    public async Task The_old_addresses_lead_to_the_settings(string old, string now)
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var (_, response) = await rig.GetAsync(old);
        Assert.Equal(now, response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_viewer_sees_no_settings_and_no_key_of_them()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var viewer = await rig.Kit.AddPersonAsync("Viewer", "viewer");
        var (overview, _) = await GetAsAsync(rig, "/stacks/demo", viewer.Token);
        Assert.DoesNotContain("/stacks/demo/settings", overview);
        foreach (var url in new[] { "/stacks/demo/settings", "/stacks/demo/text", "/stacks/demo/change/var" })
            Assert.Equal(HttpStatusCode.Forbidden, (await GetAsAsync(rig, url, viewer.Token)).Response.StatusCode);
    }

    [Fact]
    public void No_tool_reads_or_writes_the_settings()
    {
        Assert.False(ToolMarks.IsTool(typeof(ReadStackSettings)));
        Assert.False(ToolMarks.IsTool(typeof(SaveStackSetting)));
        Assert.False(ToolMarks.IsTool(typeof(TakeRunningForEdit)));
    }
}
