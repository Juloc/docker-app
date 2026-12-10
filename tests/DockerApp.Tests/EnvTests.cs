using Base.Data;
using Base.Service;
using DockerApp.Machine;
using System.Net;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Tests;

/// <summary>The settings (.env) of a stack (decision 89): the pure file model, and the tab with its pages. A secret's value is in no page without the show step, and in no note or history line.</summary>
public partial class VersionTests
{
    [Fact]
    public void The_env_file_reads_quotes_and_comments_and_a_change_touches_only_its_line()
    {
        var text = "# header\nA=1\nB=\"two words\" # note\nC='x$y'\n\nSECRET_KEY=abc # not part\n";
        var parsed = EnvFile.Parse(text);
        Assert.Null(parsed.Why);
        Assert.Equal(["A", "B", "C", "SECRET_KEY"], parsed.Vars.Select(v => v.Name));
        Assert.Equal(["1", "two words", "x$y", "abc"], parsed.Vars.Select(v => v.Value));
        var set = EnvFile.Set(text, "A", "9")!;
        Assert.Equal(text.Replace("A=1", "A=9"), set);
        var removed = EnvFile.Remove(text, "A")!;
        Assert.Equal(text.Replace("A=1\n", ""), removed);
        var added = EnvFile.Set(text, "NEW_ONE", "v")!;
        Assert.StartsWith(text, added);
        Assert.Contains("NEW_ONE=v", added);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("two words")]
    [InlineData("a\"b'c$d\\e")]
    [InlineData("")]
    [InlineData("# not a comment")]
    public void A_value_survives_encode_and_parse(string value)
    {
        var line = EnvFile.Encode("X", value);
        Assert.Equal(value, EnvFile.Parse(line + "\n").Vars.Single().Value);
    }

    [Fact]
    public void A_value_over_several_lines_makes_the_file_text_only_and_names_are_checked()
    {
        Assert.NotNull(EnvFile.Parse("A=\"one\ntwo\"\n").Why);
        Assert.True(EnvFile.ValidName("APP_PORT"));
        Assert.False(EnvFile.ValidName("1APP"));
        Assert.False(EnvFile.ValidName("A B"));
        Assert.False(EnvFile.ValidValue("a\nb"));
    }

    [Fact]
    public async Task The_env_tab_masks_a_secret_shows_it_only_by_name_and_every_change_is_a_new_version_without_a_value_in_the_note_or_the_history()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        // the seed has SECRET_TOKEN=TOPSECRET; add a plain one by the page
        rig.Compose.Config(Rendered(Web1));
        var (tab, response) = await rig.GetAsync("/stacks/demo/edit?tab=env");
        KeepsItsBudget("/stacks/demo/edit?tab=env", response);
        Assert.Contains("SECRET_TOKEN", tab);
        Assert.Contains("••••", tab);
        Assert.DoesNotContain("TOPSECRET", tab);
        Assert.Contains("tab=env&amp;show=SECRET_TOKEN", tab);
        var (shown, _) = await rig.GetAsync("/stacks/demo/edit?tab=env&show=SECRET_TOKEN");
        Assert.Contains("TOPSECRET", shown);
        Assert.DoesNotContain("TOPSECRET", (await rig.GetAsync("/stacks/demo/edit?tab=env&show=OTHER")).Html);
        Assert.DoesNotContain("TOPSECRET", (await rig.GetAsync("/stacks/demo/env/SECRET_TOKEN/edit")).Html);

        var (_, added) = await rig.PostAsync("/stacks/demo/env/new", ("name", "APP_PORT"), ("value", "8080"));
        Assert.Equal(HttpStatusCode.SeeOther, added.StatusCode);
        Assert.Equal("/stacks/demo/edit?tab=env", added.Headers.Location!.OriginalString);
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Contains("APP_PORT=8080", (await rig.VersionAsync(3)).Env);
        Assert.Contains("SECRET_TOKEN=TOPSECRET", (await rig.VersionAsync(3)).Env);
        Assert.Contains("APP_PORT", (await rig.GetAsync("/stacks/demo/edit?tab=env")).Html);
        Assert.Equal("env:add APP_PORT", (await rig.VersionAsync(3)).Note);

        // the same name again is refused; a secret changed with an empty field is kept
        Assert.NotEqual(HttpStatusCode.SeeOther, (await rig.PostAsync("/stacks/demo/env/new", ("name", "APP_PORT"), ("value", "1"))).Response.StatusCode);
        await rig.PostAsync("/stacks/demo/env/SECRET_TOKEN/edit", ("value", ""));
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        await rig.PostAsync("/stacks/demo/env/SECRET_TOKEN/edit", ("value", "NEWSECRET"));
        Assert.Contains("SECRET_TOKEN=NEWSECRET", (await rig.VersionAsync(4)).Env);
        await rig.PostAsync("/stacks/demo/env/APP_PORT/remove", ("x", "1"));
        Assert.DoesNotContain("APP_PORT", (await rig.VersionAsync(5)).Env);

        // no value in any note, history line or the list of versions
        var notes = string.Concat(await rig.Db.QueryAsync("select note from stack_versions", r => r.GetString(0), default));
        var history = string.Concat(await rig.Db.QueryAsync("select coalesce(target,'') || result || action from history", r => r.GetString(0), default));
        foreach (var value in new[] { "TOPSECRET", "NEWSECRET", "8080" }) { Assert.DoesNotContain(value, notes); Assert.DoesNotContain(value, history); }
        Assert.DoesNotContain("NEWSECRET", (await rig.GetAsync("/stacks/demo?tab=versions")).Html);
        Assert.True(history.Contains("stack.env"), history);
    }

    [Fact]
    public async Task A_stack_without_a_settings_file_offers_to_make_it_and_a_protected_stack_is_refused()
    {
        await using var rig = await StartAsync();
        await using (var tx = await SqlTx.BeginAsync(rig.Db, TestContext.Current.CancellationToken))
        {
            var id = await rig.Store.CreateAsync(tx, new NewStack("demo", "family"), default);
            await rig.Store.AddVersionAsync(tx, id, new NewVersion(File1, "", "first", "adopt", "test"), default);
            await rig.Store.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(default);
        }
        var (tab, _) = await rig.GetAsync("/stacks/demo/edit?tab=env");
        Assert.Contains("/stacks/demo/env/create", tab);
        rig.Compose.Config(Rendered(Web1));
        var (_, made) = await rig.PostAsync("/stacks/demo/env/create", ("x", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, made.StatusCode);
        Assert.StartsWith("#", (await rig.VersionAsync(2)).Env);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await rig.PostAsync("/stacks/demo/env/create", ("x", "1"))).Response.StatusCode);   // it exists now

        await rig.SeedAsync("julos", "core");
        var refused = await rig.PostAsync("/stacks/julos/env/new", ("name", "A"), ("value", "b"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused.Response.StatusCode);
    }
}
