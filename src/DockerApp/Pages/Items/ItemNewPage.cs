using Base.Ui;

namespace DockerApp.Items;

/// <summary>
/// "New entry" as a dialog page (DIALOG-01): title, note and done, sent by the browser itself. Cancel leads back to the list. A wrong input shows the form again with every wrong field named (FORM-02);
/// a good one saves and leads to the list with a hint.
/// </summary>
[Page("/items/new", "items.write")]
public sealed class ItemNewPage(CreateItem create) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(create, new NewItem(form.Get("title"), form.Get("note"), form.Get("done") == "1"));
        return result.Ok ? PageResult.Redirect("/", "hint.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) => page.Title("items.new").AddDialog(ItemForm.Dialog("items.new", "/items/new", "/", Form, "items.add", "", "", false, null));
}

/// <summary>The form of an entry, shared by the page of a new one and the page of an existing one.</summary>
internal static class ItemForm
{
    public static DialogCard Dialog(string titleKey, string action, string closeHref, FormState state, string saveKey, string title, string note, bool done, string? deleteHref)
    {
        const string id = "dialog-form";
        return new DialogCard(titleKey, closeHref,
            [new Form(action,
                new FormControl("title", "items.col.title", state, maxLength: 200, start: title).Required().Hints("off"),
                new FormControl("note", "items.col.note", state, ControlKind.Multiline, maxLength: 4000, start: note).Hint("items.field.note_hint"),
                new FormCheck("done", "items.col.done", state, done)) { Id = id }],
            deleteHref is null ? [] : [new LinkButton(deleteHref, "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash }],
            [new LinkButton(closeHref, "common.cancel", ButtonKind.Quiet), new Button(saveKey, ButtonKind.Primary) { FormId = id }]);
    }
}
