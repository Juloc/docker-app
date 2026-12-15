using Base.Core;
using Base.Ui;

namespace DockerApp;

/// <summary>
/// What an action endpoint (a page that only takes a post, decision 165: the button is the confirmation) shows when the action was refused: the reason in a small card with a way back. A get of such an address never gets here: it leads to the page of the thing.
/// </summary>
public static class ActionFailed
{
    public static void Define(PageBody page, string name, string back, Error? problem) =>
        page.TitleOf(name).AddDialog(RefusedDialog.Card("act.failed.title", name, [new ProblemNotice(problem)], back));
}
