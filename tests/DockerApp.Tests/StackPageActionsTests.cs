using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>The action pill of a stack's page (decision 199): the main four first and plain, the destructive ones marked so that base keeps them behind the dots, nothing lost.</summary>
public class StackPageActionsTests
{
    private static readonly StackTag Ok = new("ok", "state.tag.running", "check-circle");

    private static StackLine Kept(bool adopted = true, bool takeIn = false) =>
        new("shop", "family", Ok, 2, 2, 0, 0, "2.0", null, adopted, false, null, null, false, new StackFoot(3, 2, 0), takeIn, true, true);

    [Fact]
    public void A_kept_app_shows_the_main_four_first_and_marks_the_destructive_ones()
    {
        var acts = StacksMarkup.PageActionList(Kept(), true);
        Assert.Equal([RowAct.Logs, RowAct.Restart, RowAct.Stop, RowAct.Update, RowAct.Pull, RowAct.Down, RowAct.Uninstall, RowAct.UninstallData, RowAct.Exceptions], acts.Select(a => a.Act));
        Assert.Equal([RowAct.Down, RowAct.Uninstall, RowAct.UninstallData], acts.Where(a => a.Danger).Select(a => a.Act));
        Assert.All(acts.Take(4), a => Assert.False(a.Danger));
        Assert.All(acts.Take(4), a => Assert.True(a.Comp is Base.Ui.Button or Base.Ui.LinkButton));
    }

    [Fact]
    public void A_foreign_stack_offers_adopt_and_take_in_after_the_main_four()
    {
        var l = Kept(adopted: false, takeIn: true) with { Kind = "foreign", Uninstallable = false, Update = null };
        var acts = StacksMarkup.PageActionList(l, true);
        Assert.Equal([RowAct.Logs, RowAct.Restart, RowAct.Stop, RowAct.Update, RowAct.Pull, RowAct.Down, RowAct.Adopt, RowAct.TakeIn, RowAct.Exceptions], acts.Select(a => a.Act));
        Assert.Equal([RowAct.Down], acts.Where(a => a.Danger).Select(a => a.Act));
    }

    [Fact]
    public void The_set_of_addresses_and_fields_is_the_set_of_the_stack_actions()
    {
        var l = Kept();
        var expected = StackRules.StackActions(l, true).Where(a => a.Act is not (RowAct.Compose or RowAct.Env or RowAct.Versions) && a.Mode != ActMode.Disabled).Count();
        var acts = StacksMarkup.PageActionList(l, true);
        Assert.Equal(expected, acts.Count);
        Assert.Equal(
            [("/logs", null), ("/stacks/shop", "restart"), ("/stacks/shop", "stop"), ("/stacks/shop", "update"), ("/stacks/shop", "pull"), ("/stacks/shop", "down"), ("/stacks/shop/uninstall", "uninstall")],
            acts.Take(7).Select(a => (a.Url, a.Field?.Value)));
        Assert.Equal(2, StacksMarkup.PageActions(l, true).Length);   // one bar and the one small form
    }
}
