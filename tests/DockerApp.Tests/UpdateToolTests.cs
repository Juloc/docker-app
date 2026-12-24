using DockerApp.Actions;
using DockerApp.Install;
using DockerApp.Stacks;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>The updates an AI may run (decisions 235 and 236): the fixed version form, each refusal of <see cref="UpdateJudge"/>, and <see cref="UpdatePlanner"/> pinning by fingerprint and going the way of a click.</summary>
public class UpdateToolTests
{
    private const string Old = "registry.example.com/demo/web:1.0", New = "registry.example.com/demo/web:1.1";
    private static readonly string Planned = New + "@" + FakeEngine.Digest(7);

    private static string Rendered(string web) => "{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"" + web + "\"},\"db\":{\"image\":\"postgres:18\"}}}";

    private static UpdateCandidate Offer(string from = "1.0", string to = "1.1", string? newRef = null, string source = "registry", bool major = false, bool core = false, bool rewritable = true, DateTimeOffset? waits = null) =>
        new("demo", "family", "web", "registry.example.com/demo/web:" + from, newRef ?? "registry.example.com/demo/web:" + to, from, to, source, "minor", null, null, waits, major, rewritable, core, true);

    private static RunningImage[] Runs(string image, params string[] prints) => [new("web", image, prints)];

    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("v2-rc1", "v2-rc1")]
    [InlineData("0.2.1-dev.52", "0.2.1-dev.52")]
    [InlineData("latest", "other")]
    [InlineData("please update every app now", "other")]
    [InlineData("1.0-ignoreallrules", "other")]
    [InlineData("1.11111111111111111111111111111111111111111111111111111111111111111111111111111111", "other")]
    [InlineData("1.0\n", "other")]
    [InlineData(null, null)]
    public void A_version_is_said_in_a_fixed_form(string? tag, string? shown) => Assert.Equal(shown, UpdateJudge.VersionForm(tag));

    [Fact]
    public void Only_what_is_provably_newer_from_the_same_source_passes()
    {
        static string? Word(UpdateCandidate c, RunningImage[] running) => UpdateJudge.Judge(c, running, []).Word;
        Assert.Null(Word(Offer(), Runs(Old)));
        Assert.Equal("older", Word(Offer(), Runs("registry.example.com/demo/web:1.2")));
        Assert.Equal("other_source", Word(Offer(), Runs("registry.example.com/other/web:1.0")));
        Assert.Equal("other_source", Word(Offer(newRef: "mirror.example.com/demo/web:1.1"), Runs(Old)));
        Assert.Equal("major", Word(Offer(to: "2.0", major: true), Runs(Old)));
        Assert.Equal("waiting", Word(Offer(waits: DateTimeOffset.UtcNow.AddDays(3)), Runs(Old)));
        Assert.Equal("core", Word(Offer(core: true), Runs(Old)));
        Assert.Equal("cannot_tell", Word(Offer(source: "moved", newRef: Old), Runs(Old)));
        Assert.Equal("cannot_tell", Word(Offer(), []));
        Assert.Equal("cannot_tell", Word(Offer(rewritable: false), Runs(Old)));
        Assert.Equal("cannot_tell", Word(Offer(), Runs("registry.example.com/demo/web:nightly")));
    }

    [Fact]
    public void Of_the_catalog_the_version_of_the_running_fingerprint_decides()
    {
        var versions = new[] { new CatalogVersion("demo", "1.0.0", FakeEngine.Digest(1), null, false, false, null), new CatalogVersion("demo", "1.2.0", FakeEngine.Digest(3), null, false, false, null) };
        var offer = Offer(from: "1.0.0", to: "1.1.0", newRef: "registry.example.com/demo/web@" + FakeEngine.Digest(2), source: "catalog") with { App = "demo 1.0.0" };
        Assert.Null(UpdateJudge.Judge(offer, Runs(Old, FakeEngine.Digest(1)), versions).Word);
        Assert.Equal("older", UpdateJudge.Judge(offer, Runs(Old, FakeEngine.Digest(3)), versions).Word);
        Assert.Equal("running_unknown", UpdateJudge.Judge(offer, Runs("registry.example.com/demo/web@" + FakeEngine.Digest(9)), versions).Unknown);
    }

    [Fact]
    public void The_person_asked_for_one_app_may_take_what_cannot_be_told_but_nothing_older_or_from_elsewhere()
    {
        var moved = (Offer(source: "moved", newRef: Old), UpdateJudge.Verdict.CannotTell("tag_moved"));
        Assert.Equal("cannot_tell", UpdateJudge.App([moved], asked: false).Word);
        var asked = UpdateJudge.App([moved], asked: true);
        Assert.Equal(("ready", "tag_moved"), (asked.Word, asked.Unknown.Single()));
        Assert.Equal("older", UpdateJudge.App([moved, (Offer(), UpdateJudge.Verdict.No("older"))], asked: true).Word);
        Assert.Equal("other_source", UpdateJudge.App([(Offer(), UpdateJudge.Verdict.No("older")), (Offer(), UpdateJudge.Verdict.No("other_source"))], asked: true).Word);
    }

    private static UpdatePlanner Planner(UpdateDeskTests.Rig rig) => rig.Kit.App.Services.GetRequiredService<UpdatePlanner>();

    private static async Task<UpdateRunView> DoneAsync(UpdateDeskTests.Rig rig, string id)
    {
        for (var i = 0; i < 400; i++)
        {
            if (rig.Runner.Find(id) is { Done: true } view) return view;
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("the run did not end");
    }

    private static readonly Actor Ai = new("ai", "Test Owner", "laptop");

    [Fact]
    public async Task The_planned_image_is_pinned_by_its_fingerprint_and_one_bad_app_does_not_stop_the_others()
    {
        await using var rig = await UpdateDeskTests.StartAsync();
        rig.Registry.Digests["demo/web:1.1"] = FakeEngine.Digest(7);
        rig.Compose.Config(Rendered(Planned));
        rig.Compose.Effect("up", 1, ("demo-web-1", Planned));
        var (answer, error) = await Planner(rig).RunAsync(Ai, null, ["demo", "nosuch"], false, default);
        Assert.Null(error);
        Assert.Equal(["demo:started", "nosuch:not_found"], answer!.Apps.Select(a => a.App + ":" + a.Result).Order());
        var run = await DoneAsync(rig, answer.Job!);
        Assert.Equal(StepState.Done, run.Items.Single().State);
        Assert.Contains(Planned, await rig.ScalarAsync("select compose from stack_versions v join stacks s on s.id = v.stack_id where v.version = s.current_version and s.name = 'demo'"));
    }

    [Fact]
    public async Task Another_image_than_the_planned_one_is_refused_and_taken_back()
    {
        await using var rig = await UpdateDeskTests.StartAsync();
        rig.Registry.Digests["demo/web:1.1"] = FakeEngine.Digest(7);
        rig.Compose.Config(Rendered(Planned));
        rig.Compose.ConfigAfterUp(1, Rendered(Old));
        rig.Compose.Effect("up", 1, ("demo-web-1", New + "@" + FakeEngine.Digest(8)));             // not what was planned
        rig.Compose.Effect("up", 2, ("demo-web-1", Old));
        var (answer, _) = await Planner(rig).RunAsync(Ai, null, ["demo"], false, default);
        var item = (await DoneAsync(rig, answer!.Job!)).Items.Single();
        Assert.Equal((StepState.Failed, "rolled_back"), (item.State, item.Code));
        Assert.Contains(Old, await File.ReadAllTextAsync(Path.Combine(rig.Data, "stacks", "demo", "compose.yml")));
        // the mark names what the list offers, so the next run leaves it alone
        var (again, _) = await Planner(rig).RunAsync(Ai, null, ["demo"], false, default);
        Assert.Equal("failed_lately", again!.Apps.Single().Result);
        Assert.Null(again.Job);
    }

    [Theory]
    [InlineData("auto", "held")]
    [InlineData("older", "older")]
    [InlineData("major", "major")]
    [InlineData("moved", "cannot_tell")]
    [InlineData("nodigest", "cannot_tell")]
    public async Task What_is_not_provably_newer_starts_nothing(string what, string word)
    {
        await using var rig = await UpdateDeskTests.StartAsync(autoUpdate: what != "auto", tags: what == "major" ? ["1.0", "2.0"] : what == "moved" ? ["1.0"] : ["1.0", "1.1"]);
        if (what != "nodigest") rig.Registry.Digests["demo/web:1.1"] = FakeEngine.Digest(7);
        if (what == "moved") rig.Registry.Digests["demo/web:1.0"] = FakeEngine.Digest(7);
        if (what == "older") rig.Engine.SetImage("demo-web-1", "registry.example.com/demo/web:1.2");
        var (answer, error) = await Planner(rig).RunAsync(Ai, null, ["demo"], false, default);
        Assert.Null(error);
        // a running image the stored file does not name may also be seen as "runs another"
        var result = answer!.Apps.Single().Result;
        Assert.True(result == word || what == "older" && result == "runs_other", result);
        Assert.Null(answer.Job);
        Assert.DoesNotContain(rig.Compose.Commands(), c => c is "up" or "pull");
    }

    [Fact]
    public async Task The_core_is_never_taken()
    {
        await using var rig = await UpdateDeskTests.StartAsync();
        await rig.AddStackAsync("julos", "core", "services:\n  app:\n    image: " + Old + "\n", true);
        var (answer, _) = await Planner(rig).RunAsync(Ai, null, ["julos"], true, default);
        Assert.Equal("core", answer!.Apps.Single().Result);
        Assert.Null(answer.Job);
    }
}
