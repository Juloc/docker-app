using DockerApp.Install;
using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>The refusals of taking a running, hand-installed stack into the store (decision 117), in their order, on plain facts. Pure: no Docker, no database.</summary>
public class TakeIntoStoreRulesTests
{
    private static readonly CatalogInstall Block = new("remote", "Remote", "registry.example.com/remote/web", "x", "web", 8080, false, "home", false, [new StackException("port", "8080"), new StackException("network", "lan")]);
    private const string Rendered = "services:\n  web:\n    image: registry.example.com/remote/web@sha256:1\n    environment:\n      - TOKEN=${TOKEN}\n      - MODE=${MODE:-prod}\n";
    private const string Config = "{\"name\":\"remote\",\"services\":{},\"volumes\":{\"data\":{\"name\":\"remote_data\"},\"cache\":{},\"own\":{\"name\":\"keep_me\"}}}";

    private static readonly HashSet<string> Volumes = ["remote_data", "remote_cache", "keep_me"];

    private static TakeInFacts Facts(Func<TakeInFacts, TakeInFacts>? change = null)
    {
        var facts = new TakeInFacts("remote", false, Block, Rendered, Config, true, StackReach.InPlace, null, Volumes, ["TOKEN"], []);
        return change is null ? facts : change(facts);
    }

    private static string? Refusal(Func<TakeInFacts, TakeInFacts> change) => TakeIntoStoreRules.Decide(Facts(change)).Refusal;

    [Fact]
    public void A_stack_that_fits_goes_on_and_lists_the_exceptions_that_are_not_granted_yet()
    {
        var ok = TakeIntoStoreRules.Decide(Facts());
        Assert.True(ok.Ok);
        Assert.Equal(["port 8080", "network lan"], ok.Grant.Select(x => x.Short));
        // what is granted already is not asked again; a stack that is kept (foreign or core) may be taken in too
        var some = TakeIntoStoreRules.Decide(Facts(f => f with { Granted = [new("port", "8080", Image: "registry.example.com/remote/web")], RowKind = "foreign", Reach = StackReach.Kept }));
        Assert.True(some.Ok);
        Assert.Equal(["network lan"], some.Grant.Select(x => x.Short));
        Assert.True(TakeIntoStoreRules.Decide(Facts(f => f with { RowKind = "core" })).Ok);
    }

    [Fact]
    public void Every_refusal_has_its_code()
    {
        Assert.Equal("self", Refusal(f => f with { IsSelf = true }));
        Assert.Equal("self", Refusal(f => f with { App = ComposeContext.SelfStack }));
        Assert.Equal("not_in_catalog", Refusal(f => f with { Block = null }));
        Assert.Equal("no_version", Refusal(f => f with { Rendered = null }));
        Assert.Equal("not_running", Refusal(f => f with { Running = false }));
        Assert.Equal("unreachable_file", Refusal(f => f with { Reach = StackReach.EngineOnly }));
        Assert.Equal("already_store", Refusal(f => f with { RowKind = "family", Reach = StackReach.Kept }));
        Assert.Equal("database_take_over", Refusal(f => f with { Block = Block with { Database = true } }));
    }

    [Fact]
    public void A_volume_of_the_block_that_does_not_exist_is_listed_by_its_key_whether_it_has_its_own_name_or_the_project_name()
    {
        var gone = TakeIntoStoreRules.Decide(Facts(f => f with { Volumes = new HashSet<string> { "remote_data" } }));
        Assert.Equal("volume_missing", gone.Refusal);
        Assert.Equal(["cache", "own"], gone.MissingVolumes);                                   // `own` has a name: of its own; `cache` is remote_cache
        Assert.Empty(TakeIntoStoreRules.Decide(Facts()).MissingVolumes);
        // a block that declares no volume has nothing missing
        Assert.True(TakeIntoStoreRules.Decide(Facts(f => f with { BlockConfig = "{\"services\":{}}", Volumes = new HashSet<string>() })).Ok);
        Assert.Equal([("cache", "remote_cache"), ("data", "remote_data"), ("own", "keep_me")], TakeIntoStoreRules.VolumeKeys(Config, "remote"));
    }

    [Fact]
    public void A_setting_the_block_needs_and_nobody_gives_is_listed_by_name_and_one_with_a_fallback_is_not()
    {
        var none = TakeIntoStoreRules.Decide(Facts(f => f with { EnvNames = [] }));
        Assert.Equal("env_missing", none.Refusal);
        Assert.Equal(["TOKEN"], none.MissingEnv);                                              // MODE has a fallback
        Assert.True(TakeIntoStoreRules.Decide(Facts(f => f with { EnvNames = ["TOKEN", "OTHER"] })).Ok);
    }

    [Fact]
    public void The_first_refusal_wins_in_the_order_of_the_rules()
    {
        // everything wrong at once: self comes before everything, then the catalog, then the machine, then the kind, the database, the volumes, the settings
        var all = Facts(f => f with { IsSelf = true, Block = Block with { Database = true }, Running = false, Reach = StackReach.EngineOnly, RowKind = "family", Volumes = new HashSet<string>(), EnvNames = [] });
        Assert.Equal("self", TakeIntoStoreRules.Decide(all).Refusal);
        Assert.Equal("not_running", TakeIntoStoreRules.Decide(all with { IsSelf = false }).Refusal);
        Assert.Equal("unreachable_file", TakeIntoStoreRules.Decide(all with { IsSelf = false, Running = true }).Refusal);
        Assert.Equal("already_store", TakeIntoStoreRules.Decide(all with { IsSelf = false, Running = true, Reach = StackReach.Kept }).Refusal);
        Assert.Equal("database_take_over", TakeIntoStoreRules.Decide(all with { IsSelf = false, Running = true, Reach = StackReach.Kept, RowKind = "foreign" }).Refusal);
        Assert.Equal("volume_missing", TakeIntoStoreRules.Decide(all with { IsSelf = false, Running = true, Reach = StackReach.Kept, RowKind = "foreign", Block = Block }).Refusal);
        Assert.Equal("env_missing", TakeIntoStoreRules.Decide(all with { IsSelf = false, Running = true, Reach = StackReach.Kept, RowKind = "foreign", Block = Block, Volumes = Volumes }).Refusal);
    }

    [Fact]
    public void The_steps_of_the_job_are_known_to_the_install_page()
    {
        Assert.Equal(TakeIntoStoreRules.Steps, InstallRules.NewSteps("take_over", false).Select(s => s.Key));
        Assert.Contains("copy", TakeIntoStoreRules.Steps);
        // the stop comes before the copy and the copy before the start; the file is checked (the stack step) before anything is stopped
        var steps = TakeIntoStoreRules.Steps.ToList();
        Assert.True(steps.IndexOf("stack") < steps.IndexOf("stop") && steps.IndexOf("stop") < steps.IndexOf("copy") && steps.IndexOf("copy") < steps.IndexOf("start"));
        foreach (var code in new[] { "self", "not_in_catalog", "not_running", "unreachable_file", "already_store", "database_take_over", "volume_missing", "env_missing", "failed_way_back", "confirm_take_over" })
            Assert.Equal("err." + code, InstallRules.ErrKey(code));
    }
}
