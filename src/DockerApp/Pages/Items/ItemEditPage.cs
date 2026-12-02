using Base.Core;
using Base.Ui;

namespace DockerApp.Items;

/// <summary>
/// "Edit entry" as a dialog page. The entry is read for the person only: another person's entry (or one that does not exist) is 404 for the page and for the post. Delete is the question
/// before it (a page of its own, bottom left); cancel leads back to the entry.
/// </summary>
[Page("/items/{id:guid}/edit", "items.write")]
public sealed class ItemEditPage(ReadItem read, UpdateItem update) : Page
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
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(update, new ItemChange(id, form.Get("title"), form.Get("note"), form.Get("done") == "1"));
        return result.Ok ? PageResult.Redirect("/items/" + id, "hint.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var id = _item.Id;
        page.Title("items.edit").AddDialog(ItemForm.Dialog("items.edit", $"/items/{id}/edit", $"/items/{id}", Form, "common.save", _item.Title, _item.Note, _item.Done, $"/items/{id}/delete"));
    }
}
