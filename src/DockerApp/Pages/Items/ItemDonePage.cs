using Base.Service;
using Base.Ui;

namespace DockerApp.Items;

/// <summary>
/// What the tick of a row and the button of the entry's page post: <c>done=1</c> ticks the entry off, <c>done=0</c> opens it again, and <c>next</c> is the page the person was on, so the list keeps its
/// search and its place. It has no page of its own (a get answers 405). Another person's entry is 404.
/// </summary>
[Page("/items/{id:guid}/done", "items.write", PostOnly = true, MaxBody = 4096)]
public sealed class ItemDonePage(SetItemDone set) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(set, new DoneChange(c.RouteGuid("id") ?? Guid.Empty, form.Get("done") == "1"));
        return result.Ok ? PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("next")) ?? "/", "hint.saved") : PageResult.From(result.Error!);
    }
}
