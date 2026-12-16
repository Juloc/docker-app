using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Machine;
using DockerApp.Stacks;
using static DockerApp.Databases.Answers;

namespace DockerApp.Exceptions;

/// <summary>The bodies of the exception pages (slice 3c, DECISIONS 71): the one sentence that says what a stack may do with an exception, the list of a stack's exceptions, the address that asks for one. Kit classes and <c>Assets/app.css</c> only.</summary>
internal static class ExceptionBodies
{
    /// <summary>One plain sentence of what the stack may do when this exception is allowed (the text key is <c>exceptions.say.&lt;kind&gt;</c>).</summary>
    public static IComponent Sentence(StackException e)
    {
        var key = "exceptions.say." + e.Kind + (e.Kind == "bind_mount" ? (e.Below ? "_below" : "") + (e.ReadOnly ? "_ro" : "_rw") : "");
        return new Say(key, ("value", e.Value), ("target", e.Target ?? ""));
    }

    /// <summary>Which image the exception is for (decision 180), one plain line; an exception without one covers nothing and says so.</summary>
    public static IComponent ImageLine(StackException e) => e.Image is { } image ? new TWith("exceptions.for_image", "image", image) : new T("exceptions.no_image");

    /// <summary>The address of the question that grants this refusal; <paramref name="from"/> is where "back" leads (<c>adopt</c> or empty).</summary>
    public static string AskAddress(string stack, StackException e, string from) =>
        "/stacks/" + stack + "/exceptions/new?kind=" + Uri.EscapeDataString(e.Kind) + "&value=" + Uri.EscapeDataString(e.Value) + (e.Target is { } t ? "&target=" + Uri.EscapeDataString(t) : "") + (e.ReadOnly ? "&ro=1" : "") + (e.Image is { } im ? "&image=" + Uri.EscapeDataString(im) : "") + (from.Length > 0 ? "&from=" + from : "");

    public static string BackAddress(string stack, string from) => from == "adopt" ? "/adopt/" + stack : from == "edit" ? "/stacks/" + stack + "/edit" : "/stacks/" + stack + "?tab=exceptions";

    public static IComponent List(ExceptionList list, bool canWrite)
    {
        var head = new El(Tag.Div, new El(Tag.Span, new T("stack.tab_exceptions"))).Class("dk-dpanel-h");
        if (list.Rows.Count == 0) return new El(Tag.Section, head, new El(Tag.Div, new QuietLine("check-circle", new T("exceptions.none"))).Class("dk-pad")).Class("panel");
        var rows = list.Rows.Select(r => (IComponent)new El(Tag.Li,
            new Icon("alert"),
            new El(Tag.Div, new El(Tag.B, ExceptionBodies.Sentence(r.Grant)), new El(Tag.Div, ExceptionBodies.ImageLine(r.Grant)).Class("quiet"),
                new El(Tag.Div, new Text(r.GrantedBy + " · "), new Moment(r.GrantedAt), (IComponent)(r.Note.Length > 0 ? new Text(" · " + r.Note) : new Text(""))).Class("quiet")).Class("t"),
            canWrite ? (IComponent)new LinkButton("/stacks/" + list.Stack + "/exceptions/" + r.Id.ToString("N") + "/remove", "exceptions.remove", ButtonKind.Quiet) { IconName = Ic.Trash } : new Text(""))
            .Class("exc-row")).ToArray();
        return new El(Tag.Section, head, new El(Tag.Ul, rows).Class("mini-list").Class("ml-exc"), new El(Tag.P, new T("exceptions.hint")).Class("quiet").Class("dk-pad")).Class("panel");
    }
}

/// <summary>
/// The question before an exception is allowed (slice 3c, DECISIONS 71; works without script): what a refusal needs comes in the address, the page says in one sentence what the stack may do then, takes a note and asks once. Only a person in the browser
/// may say yes (the service refuses anything else). The stack need not be taken over yet: the refusal is also seen on the page of the take-over, and <c>from=adopt</c> leads back there.
/// </summary>
[Page("/stacks/{name}/exceptions/new", "docker.write", MaxBody = 4096)]
public sealed class ExceptionNewPage(GrantException grant) : Page
{
    private string _name = "", _from = "";
    private StackException? _need;

    private static StackException? Needs(PageContext c) =>
        new NewException(c.Route("name") ?? "", c.Query("kind") ?? "", c.Query("value") ?? "", c.Query("target") ?? "", c.Query("ro") == "1", false, "", c.Query("image")) is { } n && n.Check() is null ? n.Grant() : null;

    public override ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _from = c.Query("from") is "adopt" or "edit" ? c.Query("from")! : "";
        _need = Needs(c);
        if (_need is null) c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        var from = form.Get("from") is "adopt" or "edit" ? form.Get("from") : "";
        var result = await c.Run(grant, new NewException(name, form.Get("kind"), form.Get("value"), form.Get("target"), form.Get("ro") == "1", form.Get("below") == "1", form.Get("note"), form.Get("image")));
        return result.Ok ? PageResult.Redirect(ExceptionBodies.BackAddress(name, from), "exceptions.granted") : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var need = _need!;
        page.Title("exceptions.new.title").Sub("exceptions.new.sub").Back(ExceptionBodies.BackAddress(_name, _from)).Layout("narrow stack");
        page.Add(new ProblemNotice(Form.Problem));
        var fields = new List<IComponent> { new HiddenField("kind", need.Kind), new HiddenField("value", need.Value), new HiddenField("target", need.Target ?? ""), new HiddenField("image", need.Image ?? ""), new HiddenField("from", _from) };
        if (need.ReadOnly) fields.Add(new HiddenField("ro", "1"));
        fields.Add(new El(Tag.P, new El(Tag.B, ExceptionBodies.Sentence(need))));
        fields.Add(new El(Tag.P, ExceptionBodies.ImageLine(need)).Class("quiet"));
        fields.Add(new El(Tag.P, new T("exceptions.risk." + need.Kind)).Class("quiet"));
        if (need.Kind == "bind_mount") fields.Add(new FormCheck("below", "exceptions.below", Form));
        fields.Add(new FormControl("note", "adopt.note", Form, maxLength: 500).Hint("exceptions.note_hint"));
        page.Add(new El(Tag.Section,
            new El(Tag.Div, new El(Tag.Span, new TWith("exceptions.for", "name", _name))).Class("dk-dpanel-h"),
            new El(Tag.Div, new Form(ExceptionBodies.AskAddress(_name, need, _from), [.. fields]) { Id = "exception-new" }).Class("dk-pad")).Class("panel"));
        page.Add(new ActionBar(null, null, new LinkButton(ExceptionBodies.BackAddress(_name, _from), "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("exceptions.allow", ButtonKind.Primary) { FormId = "exception-new", IconName = "check" }) { Pill = true });
    }
}

/// <summary>The question before an exception is taken back (slice 3c, DECISIONS 71; works without script): the next check of the stack refuses again what it covered. Nothing running is touched; a deploy that needs it fails its check.</summary>
[Page("/stacks/{name}/exceptions/{id}/remove", "docker.write", MaxBody = 4096)]
public sealed class ExceptionRemovePage(ReadExceptions read, RemoveException remove) : Page
{
    private string _name = "";
    private StackExceptionRow? _row;

    private static Guid IdOf(PageContext c) => Guid.TryParse(c.Route("id"), out var id) ? id : Guid.Empty;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        var result = await c.Run(read, new StackName(_name));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _row = result.Value.Rows.FirstOrDefault(r => r.Id == IdOf(c));
        if (_row is null) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(remove, new ExceptionId(IdOf(c), c.Route("name") ?? ""));
        return result.Ok ? PageResult.Redirect("/stacks/" + (c.Route("name") ?? "") + "?tab=exceptions", "exceptions.removed") : Failed(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("exceptions.remove.title").AddDialog(new ConfirmDialog("exceptions.remove.title", [new Muted(ExceptionBodies.Sentence(_row!.Grant)), new Muted("exceptions.remove.text")], "exceptions.remove",
            "/stacks/" + _name + "/exceptions/" + _row.Id.ToString("N") + "/remove", "/stacks/" + _name + "?tab=exceptions", danger: true, icon: Ic.Trash));
}
