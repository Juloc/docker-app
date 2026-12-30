using System.Diagnostics;
using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Deploy;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Tests;

/// <summary>
/// What a tool is answered never holds a value of the stack's settings. The tests with "real compose" render with this machine's <c>docker compose config</c>
/// (no engine is asked; the engine is the stand-in).
/// </summary>
public partial class VersionTests
{
    private const string Value = "Zq7Kp2Xv9Lm4Rt8Wc3Bn6Hs";
    private const string Settings = "DB_PASSWORD=" + Value + "\n";

    private static bool RealCompose()
    {
        try
        {
            using var run = Process.Start(new ProcessStartInfo("docker", ["compose", "version"]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            run.WaitForExit(30_000);
            return run.HasExited && run.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private static Task<Rig> StartRealAsync()
    {
        Assert.SkipUnless(RealCompose(), "docker compose is not here");
        return StartAsync(cli: "docker");
    }

    /// <summary>A stack "demo" whose versions have the settings; the last is the one that runs.</summary>
    private static async Task SeedSettingsAsync(Rig rig, string env, params string[] versions)
    {
        await using var tx = await SqlTx.BeginAsync(rig.Db, TestContext.Current.CancellationToken);
        var id = await rig.Store.CreateAsync(tx, new NewStack("demo", "family"), default);
        for (var v = 1; v <= versions.Length; v++)
        {
            await rig.Store.AddVersionAsync(tx, id, new NewVersion(versions[v - 1], env, "v" + v, "person", "Test Owner"), default);
            await rig.Store.SetCurrentAsync(tx, id, v, default);
        }
        await tx.CommitAsync(default);
    }

    private static void HoldsNoPartOfTheValue(object answer)
    {
        var said = JsonSerializer.Serialize(answer);
        for (var i = 0; i + 4 <= Value.Length; i++) Assert.DoesNotContain(Value.Substring(i, 4), said, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("services:\n  web:\n    image: \"x:${DB_PASSWORD}\"\n")]
    [InlineData("services:\n  web:\n    image: \"x:${DB_PASSWORD}\"\n    privileged: true\n    security_opt: [\"seccomp:${DB_PASSWORD}.json\"]\n    ports: [\"8080:80\"]\n")]
    [InlineData("services:\n  web:\n    image: x:1\n    networks: [n]\n    volumes: [\"/srv/${DB_PASSWORD}:/data\"]\nnetworks:\n  n:\n    name: \"${DB_PASSWORD}\"\n    external: true\n")]
    public async Task A_preview_for_a_tool_holds_no_part_of_a_value_of_the_settings_in_any_field_with_real_compose(string text)
    {
        await using var rig = await StartRealAsync();
        await SeedSettingsAsync(rig, Settings, "services:\n  web:\n    image: " + Web1 + "\n");
        var said = await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", text), Via.Token);
        Assert.True(said.Error is null, said.Error?.Code);
        HoldsNoPartOfTheValue(said.Value!);
        // the person's page shows what is there: the same text with the real value
        var person = await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", text));
        Assert.Contains(Value, JsonSerializer.Serialize(person.Value));
    }

    [Fact]
    public async Task A_plan_and_the_words_of_a_refusal_hide_the_values_of_the_settings_from_a_tool_with_real_compose()
    {
        await using var rig = await StartRealAsync();
        await SeedSettingsAsync(rig, Settings, "services:\n  web:\n    image: \"${DB_PASSWORD}\"\n    ports: [\"127.0.0.1:8080:80\"]\n");
        // an exception given for another image: the refusal names the image this service runs
        await using (var tx = await SqlTx.BeginAsync(rig.Db, TestContext.Current.CancellationToken))
        {
            await rig.Service<ExceptionStore>().AddAsync(tx, Guid.NewGuid(), "demo", new StackException("port", "8080", Image: "registry.example.com/demo/other"), "Test Owner", DateTimeOffset.UtcNow, "", default);
            await tx.CommitAsync(default);
        }
        var refused = await rig.RunAsync(rig.Service<PlanStackUpdate>(), new UpdateInput("demo"), Via.Token);
        Assert.Equal("exceptions_need_person", refused.Error!.Code);
        HoldsNoPartOfTheValue(refused.Error.Message);
        Assert.Contains("***", refused.Error.Message);
        await rig.Db.ExecAsync("delete from stack_exceptions", default);
        await rig.Db.ExecAsync("update stack_versions set compose = 'services:' || chr(10) || '  web:' || chr(10) || '    image: \"x:${DB_PASSWORD}\"' || chr(10)", default);
        var plan = await rig.RunAsync(rig.Service<PlanStackUpdate>(), new UpdateInput("demo"), Via.Token);
        Assert.True(plan.Error is null, plan.Error?.Code);
        Assert.Equal("x:***", plan.Value!.Changes.Single().New);
    }

    [Theory]
    [InlineData("include:\n  - oci://registry.example.com/demo/more:1\nservices:\n  web:\n    image: x:1\n")]
    [InlineData("services:\n  web:\n    extends:\n      file: ../other.yml\n      service: web\n")]
    [InlineData("services:\n  web:\n    image: x:1\n    env_file: /proc/self/environ\n")]
    public async Task A_text_with_a_forbidden_word_is_refused_and_compose_is_never_called_for_it(string text)
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web1));
        foreach (var via in new[] { Via.Browser, Via.Token })
        {
            var said = await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", text), via);
            Assert.True(said.Error is null, said.Error?.Code);
            Assert.Contains(said.Value!.Refusals, f => f.Rule.StartsWith("source:", StringComparison.Ordinal));
        }
        var foreign = await rig.RunAsync(rig.Service<DockerApp.Install.PreviewStartForeign>(), new DockerApp.Install.ForeignInput("newone", text, ""), Via.Token);
        Assert.Contains(foreign.Value!.Refusals, f => f.Rule.StartsWith("source:", StringComparison.Ordinal));
        Assert.Empty(rig.Compose.Calls());
        // a save is refused too; what it may render is the stored file, never this one
        Assert.Equal("unsafe_compose", (await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", text, null, 2), Via.Token)).Error!.Code);
        for (var n = 1; n <= rig.Compose.Calls().Count; n++) Assert.DoesNotContain(text, rig.Compose.SeenCompose(n) ?? "");
    }
}
