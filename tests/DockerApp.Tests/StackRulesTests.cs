using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>The rules of the stacks list (pure): the tags, the chips, the counts of the strip, the grouping, and which actions a row offers, disables or asks for (owner's decision of 11 Dec 2026).</summary>
public class StackRulesTests
{
    private static readonly StackTag Ok = new("ok", "state.tag.running", "check-circle"), Warn = new("warn", "state.tag.partly", "pause"), Off = new("off", "state.tag.stopped", "pause");

    private static StackLine Line(string name, string kind = "foreign", StackTag? tag = null, int running = 2, int total = 2, string? update = null, bool adopted = true, bool prot = false, bool own = false) =>
        new(name, kind, tag ?? Ok, running, total, 0, 0, update, null, adopted, prot, null, null, own);

    private static ContainerRow Box(string name, string state = "running") =>
        new("id" + name, name, "s", null, null, "a/b:1", state, state == "running", "none", 0, false, 0, null, [], null, CatalogHint.None);

    private static StackKid Kid(string name, string state = "running", bool own = false) => new(Box(name, state), Ok, null, 0, null, own);

    [Fact]
    public void A_stack_has_one_primary_tag_and_update_beside_it()
    {
        Assert.Equal([StackLabel.Core], StackRules.LabelsOf(Line("caddy", "core", prot: true)));
        Assert.Equal([StackLabel.Core], StackRules.LabelsOf(Line("docker-app", "family", prot: true, own: true)));
        Assert.Equal([StackLabel.App, StackLabel.Update], StackRules.LabelsOf(Line("calendar", "family", update: "2.0")));
        Assert.Equal([StackLabel.Foreign], StackRules.LabelsOf(Line("ai")));
    }

    [Fact]
    public void Chips_and_tags_cut_the_list_and_combine()
    {
        var lines = new[] { Line("a", "core", prot: true), Line("b", "family", update: "2"), Line("c", tag: Off, running: 0), Line("d", "family", tag: Warn, running: 1) };
        Assert.Equal(["a", "b"], lines.Where(l => StackRules.Matches(l, "running", null)).Select(l => l.Name));
        Assert.Equal(["c", "d"], lines.Where(l => StackRules.Matches(l, "problems", null)).Select(l => l.Name));
        Assert.Equal(["b"], lines.Where(l => StackRules.Matches(l, "update", null)).Select(l => l.Name));
        Assert.Equal(["d"], lines.Where(l => StackRules.Matches(l, "problems", StackLabel.App)).Select(l => l.Name));
        Assert.Equal(4, lines.Count(l => StackRules.Matches(l, null, null)));
        Assert.Null(StackRules.ParseChip("junk"));
        Assert.Equal(StackLabel.Foreign, StackRules.ParseTag("foreign"));
        Assert.Null(StackRules.ParseTag("update"));
    }

    [Fact]
    public void The_strip_counts_running_partly_stopped_updates_and_containers()
    {
        var lines = new[] { Line("a", "core", prot: true, total: 3, running: 3), Line("b", "family", update: "2", total: 1, running: 1), Line("c", tag: Off, running: 0, total: 1), Line("d", "family", tag: Warn, running: 1, total: 3) };
        var n = StackRules.Count(lines);
        Assert.Equal(new StackCounts(4, 2, 1, 1, 2, 1, 1, 2, 1, 8), n);
    }

    [Fact]
    public void Grouping_by_tag_makes_core_app_foreign_and_leaves_out_empty_groups()
    {
        var lines = new[] { Line("z", "family"), Line("a", "core", prot: true), Line("m"), Line("b", "family") };
        var groups = StackRules.Group(lines, "tag");
        Assert.Equal([StackLabel.Core, StackLabel.App, StackLabel.Foreign], groups.Select(g => g.Label!.Value));
        Assert.Equal(["b", "z"], groups[1].Lines.Select(l => l.Name));
        var plain = Assert.Single(StackRules.Group(lines, null));
        Assert.Null(plain.Label);
        Assert.Equal(["a", "b", "m", "z"], plain.Lines.Select(l => l.Name));
        Assert.Equal(["a"], StackRules.Group([Line("a", "core", prot: true), Line("b", "core", prot: true)], "tag").Single().Lines.Select(l => l.Name).Take(1));
        Assert.Null(StackRules.ParseGroup("x"));
    }

    private static ActionSlot Of(IReadOnlyList<ActionSlot> acts, RowAct a) => acts.Single(x => x.Act == a);

    [Fact]
    public void A_foreign_stack_is_acted_on_by_the_button_and_asks_only_to_go_down()
    {
        var acts = StackRules.StackActions(Line("paperless"), true);
        Assert.Equal(ActMode.Post, Of(acts, RowAct.Restart).Mode);
        Assert.Equal(ActMode.Post, Of(acts, RowAct.Stop).Mode);
        Assert.Equal(ActMode.Question, Of(acts, RowAct.Down).Mode);
        Assert.Equal(ActMode.Link, Of(acts, RowAct.Update).Mode);
        Assert.Contains(acts, a => a.Act == RowAct.Compose);
        Assert.DoesNotContain(acts, a => a.Act == RowAct.Adopt);
    }

    [Fact]
    public void Taking_into_the_store_is_offered_as_a_link_only_where_the_line_says_so_and_never_to_a_reader()
    {
        Assert.DoesNotContain(StackRules.StackActions(Line("remote"), true), a => a.Act == RowAct.TakeIn);
        Assert.Equal(ActMode.Link, Of(StackRules.StackActions(Line("remote") with { TakeIn = true }, true), RowAct.TakeIn).Mode);
        Assert.Equal(ActMode.Link, Of(StackRules.StackActions(Line("caddy", "core", prot: true) with { TakeIn = true }, true), RowAct.TakeIn).Mode);
        Assert.DoesNotContain(StackRules.StackActions(Line("remote") with { TakeIn = true }, false), a => a.Act == RowAct.TakeIn);
    }

    [Fact]
    public void An_update_that_is_known_is_posted_and_a_stopped_stack_offers_start()
    {
        Assert.Equal(ActMode.Post, Of(StackRules.StackActions(Line("a", update: "2"), true), RowAct.Update).Mode);
        var stopped = StackRules.StackActions(Line("a", tag: Off, running: 0), true);
        Assert.Equal(ActMode.Post, Of(stopped, RowAct.Start).Mode);
        Assert.DoesNotContain(stopped, a => a.Act == RowAct.Stop);
    }

    [Fact]
    public void A_core_stack_asks_once_for_its_stop_and_the_apps_own_stack_cannot_be_stopped_or_taken_down()
    {
        var core = StackRules.StackActions(Line("caddy", "core", prot: true), true);
        Assert.Equal(ActMode.Question, Of(core, RowAct.Stop).Mode);
        Assert.Equal(ActMode.Post, Of(core, RowAct.Restart).Mode);
        Assert.DoesNotContain(core, a => a.Act == RowAct.Adopt);
        var own = StackRules.StackActions(Line("docker-app", "core", prot: true, own: true), true);
        Assert.Equal(new ActionSlot(RowAct.Stop, ActMode.Disabled, "sk.why.own"), Of(own, RowAct.Stop));
        Assert.Equal(ActMode.Disabled, Of(own, RowAct.Down).Mode);
        Assert.Equal(ActMode.Post, Of(own, RowAct.Restart).Mode);
    }

    [Fact]
    public void A_stack_that_is_not_kept_can_be_taken_over_and_a_reader_gets_only_what_reads()
    {
        Assert.Contains(StackRules.StackActions(Line("x", adopted: false), true), a => a.Act == RowAct.Adopt);
        Assert.DoesNotContain(StackRules.StackActions(Line("x", adopted: false), true), a => a.Act == RowAct.Compose);
        Assert.Equal([RowAct.Logs, RowAct.Versions], StackRules.StackActions(Line("x"), false).Select(a => a.Act));
        Assert.Equal([RowAct.Logs], StackRules.StackActions(Line(StackMath.Apps, "family"), true).Select(a => a.Act));
    }

    [Fact]
    public void A_container_has_terminal_pause_and_its_own_rules()
    {
        var stack = Line("s");
        var acts = StackRules.KidActions(stack, Kid("web"), true);
        Assert.Equal([RowAct.Logs, RowAct.Terminal, RowAct.Restart, RowAct.Stop, RowAct.Pause, RowAct.Inspect], acts.Select(a => a.Act));
        Assert.All(acts.Where(a => a.Act is RowAct.Restart or RowAct.Stop or RowAct.Pause), a => Assert.Equal(ActMode.Post, a.Mode));
        var stopped = StackRules.KidActions(stack, Kid("web", "exited"), true);
        Assert.Contains(stopped, a => a.Act == RowAct.Start);
        Assert.DoesNotContain(stopped, a => a.Act is RowAct.Terminal or RowAct.Pause);
        Assert.Contains(StackRules.KidActions(stack, Kid("web", "paused"), true), a => a.Act == RowAct.Resume);
        var own = StackRules.KidActions(Line("docker-app", "core", prot: true, own: true), Kid("docker-app", own: true), true);
        Assert.Equal(ActMode.Disabled, Of(own, RowAct.Stop).Mode);
        Assert.Equal(ActMode.Disabled, Of(own, RowAct.Pause).Mode);
        Assert.Equal(ActMode.Post, Of(own, RowAct.Restart).Mode);
        Assert.Equal(ActMode.Question, Of(StackRules.KidActions(Line("caddy", "core", prot: true), Kid("caddy"), true), RowAct.Stop).Mode);
        Assert.Equal([RowAct.Logs, RowAct.Inspect], StackRules.KidActions(stack, Kid("web"), false).Select(a => a.Act));
    }

    [Fact]
    public void A_core_kid_a_loose_kid_and_a_sibling_of_the_own_stack_get_the_one_rule_of_the_list()
    {
        // a core container: Terminal, Restart, Pause and a Stop that asks (the question page)
        var core = StackRules.KidActions(Line("caddy", "core", prot: true), Kid("caddy"), true);
        Assert.Equal([RowAct.Logs, RowAct.Terminal, RowAct.Restart, RowAct.Stop, RowAct.Pause, RowAct.Inspect], core.Select(a => a.Act));
        Assert.Equal([ActMode.Link, ActMode.Link, ActMode.Post, ActMode.Question, ActMode.Post, ActMode.Link], core.Select(a => a.Mode));
        // a loose container of the family (stack apps): the same, Stop is the button itself
        var loose = StackRules.KidActions(Line(StackMath.Apps, "family"), Kid("todo"), true);
        Assert.Equal([RowAct.Logs, RowAct.Terminal, RowAct.Restart, RowAct.Stop, RowAct.Pause, RowAct.Inspect], loose.Select(a => a.Act));
        Assert.Equal(ActMode.Post, Of(loose, RowAct.Stop).Mode);
        Assert.Equal(ActMode.Post, Of(loose, RowAct.Pause).Mode);
        // a second container of the app's own project counts as own: Stop and Pause greyed with the reason, Restart and Terminal stay
        var view = new StackView("docker-app", [Box("docker-app-app-1"), Box("docker-app-worker-1")]);
        var line = OverviewBuild.Line(view, LoadView.NotRead, [], new HashSet<string> { "docker-app" }, new HashSet<string> { "docker-app-app-1", "docker-app" });
        var sibling = StackRules.KidActions(line, line.Kids!.Single(k => k.Row.Name == "docker-app-worker-1"), true);
        Assert.Equal(new ActionSlot(RowAct.Stop, ActMode.Disabled, "sk.why.own"), Of(sibling, RowAct.Stop));
        Assert.Equal(new ActionSlot(RowAct.Pause, ActMode.Disabled, "sk.why.own"), Of(sibling, RowAct.Pause));
        Assert.Equal(ActMode.Post, Of(sibling, RowAct.Restart).Mode);
        Assert.Contains(sibling, a => a.Act == RowAct.Terminal);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.01, 1)]
    [InlineData(12.5, 10)]
    [InlineData(25, 20)]
    [InlineData(90, 20)]
    public void The_bar_under_a_cpu_number_is_in_twentieths(double percent, int width) => Assert.Equal(width, StackRules.Bar(percent));

    [Theory]
    [InlineData("s:demo", "/stacks/demo")]
    [InlineData("c:demo-web-1", "/containers/demo-web-1")]
    [InlineData("c:../x", null)]
    [InlineData("x:s", null)]
    [InlineData("s:", null)]
    [InlineData(null, null)]
    public void An_old_sheet_address_leads_to_the_page_of_its_stack_or_container(string? key, string? expected) => Assert.Equal(expected, StacksPage.OldSheetTarget(key));

    [Theory]
    [InlineData("/stacks?f=running", "/stacks?f=running")]
    [InlineData("/stacks", "/stacks")]
    [InlineData("//evil.example/stacks", "/stacks")]
    [InlineData("/containers", "/containers")]                    // a container's sheet also opens on the containers list (C3)
    [InlineData("/containers?f=running&sort=cpu", "/containers?f=running&sort=cpu")]
    [InlineData("/containersx", "/stacks")]
    [InlineData("/stacks/demo", "/stacks/demo")]                  // a stack's page: its overview is a place actions come back to (C11)
    [InlineData("/stacks/demo?sheet=c%3Ademo-web-1", "/stacks/demo?sheet=c%3Ademo-web-1")]
    [InlineData("/stacks/demo/edit", "/stacks")]
    [InlineData("/stacks/bad%20name", "/stacks")]
    [InlineData("/stacks//evil.example", "/stacks")]
    [InlineData("https://evil.example", "/stacks")]
    [InlineData(null, "/stacks")]
    public void A_part_is_given_back_only_an_address_of_the_list(string? here, string expected) => Assert.Equal(expected, StacksPage.SafeHere(here));

    [Fact]
    public void Opening_a_stack_rewrites_only_the_open_words_of_the_address()
    {
        var open = new HashSet<string> { "a" };
        Assert.Equal("/stacks?f=running&open=a%2Cb", StacksPage.FoldAddress("/stacks?f=running&open=a", open, "b"));
        Assert.Equal("/stacks?f=running", StacksPage.FoldAddress("/stacks?f=running&open=a", open, "a"));
        Assert.Equal("/stacks?q=x&open=a", StacksPage.FoldAddress("/stacks?q=x&sheet=s%3Aa", new HashSet<string>(), "a"));
    }
}
