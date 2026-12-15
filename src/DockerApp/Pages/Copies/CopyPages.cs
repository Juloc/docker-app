using System.Globalization;
using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;

namespace DockerApp.Copies;

/// <summary>
/// The tick box "Make a copy first (7 days)" of the question before a deletion (decision 69). It is ticked; it stands beside the form of the dialog (the buttons of the foot name that form), so the box names it too. Only a person can untick it:
/// the service that takes the answer (<see cref="DeleteVolumeByPerson"/>) refuses a caller that is no person in the browser and says "without". A STOPGAP for a check box with a hint inside a dialog (CODE-07).
/// </summary>
public sealed class CopyCheck(int days, long size) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Label); h.Class("check"u8); h.Class("dk-copy"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "copy"); h.Set(Attr.Value, "1"); h.Flag(Attr.Checked); h.Set(Attr.FormId, "confirm-form");
        h.Open(Tag.Span); h.Class("switch-text"u8);
        h.Open(Tag.Span); h.T("confirm.copy.label", "days", days.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("field-hint"u8);
        h.T("confirm.copy.hint", ("size", size >= 0 ? Fmt.Bytes(ref h, size) : "?"), ("days", days.ToString(CultureInfo.InvariantCulture)));
        h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.Label);
    }
}

/// <summary>
/// The question before a volume is deleted (DECISIONS 52, 67, 69: one click and one question, no step-up; works without script). It says what changes: the name, the size, the stack, who uses it, and that a copy is made first (the tick box, ticked).
/// A volume that a container uses, or that belongs to the core, shows why it cannot be deleted and has no button. The answer starts the job (the copy, then the deletion) and leads to its page.
/// </summary>
[Page("/volumes/{name}/confirm/delete", "docker.write", MaxBody = 4096)]
public sealed class VolumeDeleteConfirmPage(ReadVolumeAsk read, DeleteVolumeByPerson delete, ActionRunner runner) : Page
{
    private string _name = "";
    private VolumeAsk? _ask;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        var result = await c.Run(read, new VolumeName(_name));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _ask = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(delete, new DeleteVolumeInput(c.Route("name") ?? "", form.Get("copy") == "1"));
        return result.Ok ? await Stay.Came(c, runner, form, "/volumes", result.Value.Job) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var a = _ask!;
        var back = "/volumes";
        var kv = new List<ValueLine>
        {
            new ValueLine(new T("confirm.kv.name"), new Text(a.Name)),
            new ValueLine(new T("confirm.kv.size"), new SayBytes("confirm.kv.size_value", [("size", a.Size)])),
            new ValueLine(new T("confirm.kv.stack"), a.Stack is { } s ? new Text(s) : new T("confirm.kv.no_stack")),
            new ValueLine(new T("confirm.kv.used_by"), a.UsedBy.Count == 0 ? new T("store.unused") : new Text(string.Join(", ", a.UsedBy))),
        };
        var question = new List<IComponent> { new Muted(new TWith("confirm.delete.volume", "name", a.Name)), new ValuesBox([.. kv]) };
        if (a.Refusal is { } refusal)
        {
            question.Add(new Notice("warn", new T("confirm.delete.refused." + refusal)));
            page.TitleOf(a.Name).AddDialog(RefusedDialog.Card("confirm.delete.title", a.Name, [.. question], back));
            return;
        }
        if (!a.Space.Configured) question.Add(new Notice("warn", new T("confirm.delete.no_dir")));
        else if (!a.Fits) question.Add(new Notice("danger", new SayBytes("confirm.delete.too_big", [("size", a.Size), ("free", a.Space.Free)])));
        else if (a.Space.Warn) question.Add(new Notice("warn", new Say("copies.warn", ("percent", a.Space.UsedPercent.ToString(CultureInfo.InvariantCulture)))));
        question.Add(new CopyCheck(a.KeepDays, a.Size));
        page.TitleOf(a.Name).AddDialog(new ConfirmDialog("confirm.delete.title", [.. question], "act.delete_named", "/volumes/" + a.Name + "/confirm/delete", back, danger: true, icon: Ic.Trash) { TitleValues = [("name", a.Name)] });
    }
}

/// <summary>
/// Puts a copy back as a volume (the undo of a deletion, DECISIONS 52, 69, 165): a small post from the history or the page of the job, no question (nothing is removed). The copy must still be kept and the name must be free; the service says why not.
/// The address only leads to the history; the answer is the job's page.
/// </summary>
[Page("/copies/{id}/restore", "docker.write", MaxBody = 4096)]
public sealed class CopyRestorePage(RestoreVolumeCopy restore, ActionRunner runner) : Page
{
    private static Guid IdOf(PageContext c) => Guid.TryParse(c.Route("id"), out var id) ? id : Guid.Empty;

    public override ValueTask Load(PageContext c)
    {
        if (c.Request.Method == "GET") c.Redirect("/history");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(restore, IdOf(c));
        return result.Ok ? await Stay.Came(c, runner, form, "/history", result.Value.Job) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page) => ActionFailed.Define(page, "restore", "/history", Form.Problem);
}

/// <summary>Makes a copy of a volume (slice 3b, decision 70, 165): a small post from the row, the panel or the menu, no question (nothing is removed). The service says when there is no room or no backup folder. The address only leads to the volume list; the answer is the job's page.</summary>
[Page("/volumes/{name}/copy", "docker.write", MaxBody = 4096)]
public sealed class VolumeCopyPage(CopyVolume copy, ActionRunner runner) : Page
{
    private string _name = "";

    public override ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        if (c.Request.Method == "GET") c.Redirect("/volumes");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(copy, new VolumeName(c.Route("name") ?? ""));
        return result.Ok ? await Stay.Came(c, runner, form, "/volumes", result.Value.Job) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page) => ActionFailed.Define(page, _name, "/volumes", Form.Problem);
}
