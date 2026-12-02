using Base.Core;
using Base.Ui;

namespace DockerApp.Items;

/// <summary>
/// The question before an entry is deleted for good (DIALOG-01): the button names the action, cancel leads back to the entry. The entry is read for the person only, so another person's entry is 404 here
/// and for the post.
/// </summary>
[Page("/items/{id:guid}/delete", "items.write", MaxBody = 4096)]
public sealed class ItemDeletePage(ReadItem read, DeleteItem delete) : Page
{
    private ItemRow _item = new(Guid.Empty, "", "", false, default);

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _item = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(delete, c.RouteGuid("id") ?? Guid.Empty);
        return result.Ok ? PageResult.Redirect("/", "hint.deleted") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("items.delete_title").AddDialog(new Confirm("items.delete_title", "items.delete_text", "title", _item.Title, "common.delete", $"/items/{_item.Id}/delete", $"/items/{_item.Id}") { IconName = Ic.Trash });
}
