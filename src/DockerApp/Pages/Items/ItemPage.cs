using Base.Ui;

namespace DockerApp.Items;

/// <summary>
/// One entry: its note, its state and when it was made, with a way back to the list. A person who may write sees the edit icon, the question before deleting, and the button that ticks it off or opens it again
/// (a small form that posts). Another person's entry is 404.
/// </summary>
[Page("/items/{id:guid}", "items.read")]
public sealed class ItemPage(ReadItem read) : Page
{
    private ItemRow _item = new(Guid.Empty, "", "", false, default);
    private bool _canWrite;
    private string _here = "/";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("items.write");
        _here = c.Here;
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _item = result.Value;
    }

    private sealed class Facts(ItemRow item) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Dl); h.Class("facts"u8);
            h.Open(Tag.Dt); h.T("items.col.state"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); Badge.Write(ref h, ItemWords.State(item.Done), ItemWords.BadgeKind(item.Done)); h.Close(Tag.Dd);
            h.Open(Tag.Dt); h.T("items.created"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); h.Moment(item.CreatedAt); h.Close(Tag.Dd);
            h.Close(Tag.Dl);
        }
    }

    public override void Define(PageBody page)
    {
        var id = _item.Id;
        page.TitleOf(_item.Title).Back("/").Layout("narrow stack");
        if (_canWrite) page.Action(new LinkButton($"/items/{id}/edit", "common.edit", ButtonKind.Quiet) { IconName = Ic.Edit, IconOnly = true });
        IComponent note = _item.Note.Length > 0 ? new El(Tag.P, new Text(_item.Note)).Class("pre") : new El(Tag.P, new T("items.no_note")).Class("muted");
        page.Add(new Card(null, note, new Facts(_item)));
        if (!_canWrite) return;
        var toggle = new Form($"/items/{id}/done", new HiddenField("next", _here), new HiddenField("done", _item.Done ? "0" : "1"),
            new Button(ItemWords.Toggle(_item.Done), _item.Done ? ButtonKind.Outline : ButtonKind.Primary) { IconName = _item.Done ? Ic.Refresh : Ic.Check }) { Layout = "" };
        page.Add(new El(Tag.Div, new LinkButton($"/items/{id}/delete", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash }, toggle).Class("cluster").Class("between"));
    }
}
