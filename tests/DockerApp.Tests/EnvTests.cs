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

        var (_, added) = await rig.PostAsync("/stacks/demo/env/new", ("name", "APP_PORT"), ("value", "8080"), ("service", "web"));
        Assert.Equal(HttpStatusCode.SeeOther, added.StatusCode);
        Assert.Equal("/stacks/demo/edit?tab=env", added.Headers.Location!.OriginalString);
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Contains("APP_PORT=8080", (await rig.VersionAsync(3)).Env);
        Assert.Contains("SECRET_TOKEN=TOPSECRET", (await rig.VersionAsync(3)).Env);
        Assert.Contains("APP_PORT", (await rig.GetAsync("/stacks/demo/edit?tab=env")).Html);
        Assert.Equal("env:add APP_PORT", (await rig.VersionAsync(3)).Note);

        // the same name again is refused; a secret changed with an empty field is kept
        Assert.NotEqual(HttpStatusCode.SeeOther, (await rig.PostAsync("/stacks/demo/env/new", ("name", "APP_PORT"), ("value", "1"), ("service", "web"))).Response.StatusCode);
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
    public async Task The_first_variable_makes_the_file_and_its_line_and_a_protected_stack_is_refused()
    {
        await using var rig = await StartAsync();
        await SeedFileAsync(rig, "# render\nservices:\n  web:\n    image: " + Web1 + "\n");
        var (tab, _) = await rig.GetAsync("/stacks/demo/edit?tab=env");
        Assert.Contains("/stacks/demo/env/new", tab);
        Assert.DoesNotContain("name=\"service\"", (await rig.GetAsync("/stacks/demo/env/new")).Html);   // one service: no question

        var value = "a$b $${c} 'd' #e";
        var (_, added) = await rig.PostAsync("/stacks/demo/env/new", ("name", "Site__Title_With_A_Long_Name"), ("value", value));
        Assert.Equal(HttpStatusCode.SeeOther, added.StatusCode);
        var made = await rig.VersionAsync(2);
        Assert.Contains("environment:\n      Site__Title_With_A_Long_Name: \"${Site__Title_With_A_Long_Name}\"", made.Compose);
        Assert.Equal(value, EnvFile.Parse(made.Env).Vars.Single().Value);

        await rig.PostAsync("/stacks/demo/env/Site__Title_With_A_Long_Name/remove", ("x", "1"));
        var gone = await rig.VersionAsync(3);
        Assert.Equal("# render\nservices:\n  web:\n    image: " + Web1 + "\n", gone.Compose);
        Assert.Empty(EnvFile.Parse(gone.Env).Vars);

        await rig.SeedAsync("julos", "core");
        var refused = await rig.PostAsync("/stacks/julos/env/new", ("name", "A"), ("value", "b"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused.Response.StatusCode);
    }

    private const string Two = "# render\nservices:\n  web:\n    image: " + Web1 + "\n    environment:\n      - \"APP_URL=http://${APP_PORT}\"\n  db:\n    image: postgres:18\n    environment:\n      APP_PORT: \"5\"\n";

    private static async Task SeedFileAsync(Rig rig, string compose, string env = "")
    {
        await using var tx = await SqlTx.BeginAsync(rig.Db, TestContext.Current.CancellationToken);
        var id = await rig.Store.CreateAsync(tx, new NewStack("demo", "family"), default);
        await rig.Store.AddVersionAsync(tx, id, new NewVersion(compose, env, "first", "person", "test"), default);
        await rig.Store.SetCurrentAsync(tx, id, 1, default);
        await tx.CommitAsync(default);
        rig.Compose.Config(Rendered(Web1));
    }

    [Fact]
    public async Task With_several_services_the_person_says_which_one_gets_the_variable()
    {
        await using var rig = await StartAsync();
        await SeedFileAsync(rig, Two);
        var (form, _) = await rig.GetAsync("/stacks/demo/env/new");
        Assert.Contains("name=\"service\"", form);
        Assert.Contains("value=\"db\"", form);
        Assert.Contains("value=\"*\"", form);

        await rig.PostAsync("/stacks/demo/env/new", ("name", "TOKEN_A"), ("value", "1"), ("service", "db"));
        Assert.Equal(Two + "      TOKEN_A: \"${TOKEN_A}\"\n", (await rig.VersionAsync(2)).Compose);

        // every service: web gets the line, db names it with a value of its own and stays
        await rig.PostAsync("/stacks/demo/env/new", ("name", "APP_PORT"), ("value", "8"), ("service", "*"));
        var made = (await rig.VersionAsync(3)).Compose;
        Assert.Contains("      - \"APP_PORT=${APP_PORT}\"\n  db:", made);
        Assert.Contains("APP_PORT: \"5\"", made);

        var (question, _) = await rig.GetAsync("/stacks/demo/env/APP_PORT/remove");
        Assert.Contains("APP_PORT", question);
        await rig.PostAsync("/stacks/demo/env/APP_PORT/remove", ("x", "1"));
        var after = (await rig.VersionAsync(4)).Compose;
        Assert.DoesNotContain("APP_PORT=${APP_PORT}", after);
        Assert.Contains("APP_URL=http://${APP_PORT}", after);
        Assert.Contains("APP_PORT: \"5\"", after);
    }

    [Fact]
    public async Task An_environment_the_app_cannot_change_saves_nothing_and_says_so()
    {
        await using var rig = await StartAsync();
        await SeedFileAsync(rig, "# render\nservices:\n  web:\n    image: " + Web1 + "\n    environment: [\"A=1\"]\n");
        var (html, response) = await rig.PostAsync("/stacks/demo/env/new", ("name", "B"), ("value", "2"));
        Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Contains("Nothing was saved", html);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
    }

    private static string Hidden(string html, string name) =>
        WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(html, "name=\"" + name + "\" value=\"([^\"]*)\"").Groups[1].Value);

    [Fact]
    public async Task What_is_typed_into_the_form_arrives_unchanged_and_a_secret_stands_in_no_file_text()
    {
        await using var rig = await StartAsync();
        await SeedFileAsync(rig, "# render\nservices:\n  web:\n    image: " + Web1 + "\n    environment:\n      - KEEP=a$$b\n      - \"LINK=${SETTING}\"\n", "SETTING=s\n");
        var (form, _) = await rig.GetAsync("/stacks/demo/edit");
        Assert.Contains("KEEP=a$b", form);
        const string typed = "Pa$$w0rd$x";
        var lines = "KEEP=a$b\nLINK=${SETTING}\nDB_PASSWORD=" + typed + "\nNOTE=1$2 ${SETTING}";
        var (review, _) = await rig.PostAsync("/stacks/demo/edit", ("do", "check_form"), ("base", "1"), ("s0_image", Web1), ("s0_restart", ""), ("s0_ports", ""), ("s0_env", lines), ("s0_volumes", ""));
        var compose = Hidden(review, "compose");
        Assert.DoesNotContain("w0rd", WebUtility.HtmlDecode(review));
        Assert.Contains("KEEP=a$$b", compose);
        Assert.Contains("LINK=${SETTING}", compose);
        Assert.Contains("DB_PASSWORD=${DB_PASSWORD}", compose);
        Assert.Contains("NOTE=1$$2 ${SETTING}", compose);

        var (_, saved) = await rig.PostAsync("/stacks/demo/edit", ("do", "save"), ("base", "1"), ("compose", compose), ("note", ""), ("sealed", Hidden(review, "sealed")));
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        var version = await rig.VersionAsync(2);
        Assert.Equal(compose, version.Compose);
        Assert.Equal(typed, EnvFile.Parse(version.Env).Vars.Single(v => v.Name == "DB_PASSWORD").Value);

        // nobody else's values: a changed seal saves nothing
        var (_, forged) = await rig.PostAsync("/stacks/demo/edit", ("do", "save"), ("base", "2"), ("compose", compose), ("note", ""), ("sealed", "AAAA"));
        Assert.NotEqual(HttpStatusCode.SeeOther, forged.StatusCode);
    }

    [Fact]
    public void No_tool_reads_or_writes_the_settings()
    {
        Assert.False(ToolMarks.IsTool(typeof(PreviewStackSealed)));
        Assert.False(ToolMarks.IsTool(typeof(SaveStackSealed)));
        Assert.False(ToolMarks.IsTool(typeof(ReadStackEnv)));
        Assert.False(ToolMarks.IsTool(typeof(SaveStackEnv)));
        Assert.False(ToolMarks.IsTool(typeof(TakeRunningForEdit)));
    }
}
