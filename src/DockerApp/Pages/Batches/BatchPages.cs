using System.Globalization;
using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Databases;
using DockerApp.Machine;

namespace DockerApp.Batches;

/// <summary>The hidden fields of the question before a batch: the verb and every target that may go on. They belong to the form of the dialog (the buttons of its foot name that form), as the tick box of a deletion's question does.</summary>
public sealed class BulkFields(string verb, IEnumerable<string> targets) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "do"); h.Set(Attr.Value, verb); h.Set(Attr.FormId, "confirm-form");
        foreach (var t in targets) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "t"); h.Set(Attr.Value, t); h.Set(Attr.FormId, "confirm-form"); }
    }
}

/// <summary>
/// The question before one verb is done to several rows of a list (slice 3b, decision 70; works without script): the page of the ticked names (<c>/bulk/stacks?do=restart&amp;t=a&amp;t=b</c>, a form that only asks) lists every target and what happens to it, says
/// which ones are left out and why, and its answer starts the batch (one job for each target, one after the other) and leads to its page. At most 50 names, each a plain name (an image is its id); anything else is refused before anything is read.
/// </summary>
[Page("/bulk/{kind}", "docker.write", MaxBody = 16384)]
public sealed class BulkConfirmPage(ReadBulkAsk read, StartBatch start) : Page
{
    private BulkAsk? _ask;
    private string _kind = "";

    private static (string? Scope, string Verb, List<string> Targets) FromQuery(PageContext c) =>
        (BulkRules.ScopeOf(c.Route("kind")), c.Query("do") ?? "", [.. c.Request.Query["t"].Where(t => t is not null).Select(t => t!)]);

    public override async ValueTask Load(PageContext c)
    {
        _kind = c.Route("kind") ?? "";
        var (scope, verb, targets) = FromQuery(c);
        if (scope is null) { c.Fail(Error.NotFound()); return; }
        // the post carries the same fields in its body: the page is shown again with them when a post is refused
        if (targets.Count == 0 && c.Request.HasFormContentType)
        {
            var form = await c.Request.ReadFormAsync(c.Ct);
            verb = form["do"].ToString();
            targets = [.. form["t"].Where(t => t is not null).Select(t => t!)];
        }
        var result = await c.Run(read, new BatchInput(scope, verb, targets));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _ask = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var scope = BulkRules.ScopeOf(c.Route("kind"));
        if (scope is null) return Answers.Failed(Error.NotFound());
        var result = await c.Run(start, new BatchInput(scope, form.Get("do"), [.. form.GetAll("t")]));
        return result.Ok ? PageResult.Redirect("/batches/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string IconOf(string verb) => verb switch { "restart" => "skip-back", "update" => "refresh", "stop" => "power", "start" => "bolt", "remove" => "trash", "pull" => "download", _ => "copy" };

    public override void Define(PageBody page)
    {
        var a = _ask!;
        var back = "/" + _kind;
        var rows = a.Targets.Select(t => ListRow.Of(t.Refusal is null ? IconOf(a.Verb) : "alert", t.Refusal is null ? "" : "d", new Text(t.Label),
            t.Refusal is null ? (t.Size >= 0 ? new SayBytes("confirm.kv.size_value", [("size", t.Size)]) : null) : new T("bulk.refused." + (t.Refusal is "not_found" or "protected" or "in_use" or "no_tag" ? t.Refusal : "other")), null, t.Refusal is not null)).ToList();
        var question = new List<IComponent>
        {
            new Muted(new Say("bulk.text." + a.Verb, ("n", N(a.Allowed.Count)), ("days", N(a.KeepDays)))),
            new Card(null, new RowList(rows)),
        };
        var left = a.Targets.Count - a.Allowed.Count;
        if (left > 0) question.Add(new Notice("warn", new Say("bulk.left_out", ("n", N(left)))));
        if (a.Verb == "copy")
        {
            if (!a.Space.Configured) question.Add(new Notice("warn", new T("copies.no_dir")));
            else if (!CopyRules.Fits(a.AllowedBytes, a.Space.Free)) question.Add(new Notice("danger", new SayBytes("confirm.delete.too_big", [("size", a.AllowedBytes), ("free", a.Space.Free)])));
            else if (a.Space.Warn) question.Add(new Notice("warn", new Say("copies.warn", ("percent", N(a.Space.UsedPercent)))));
        }
        var blocked = a.Allowed.Count == 0 || a.Verb == "copy" && (!a.Space.Configured || !CopyRules.Fits(a.AllowedBytes, a.Space.Free));
        if (blocked)
        {
            page.Title("bulk.title." + a.Verb).AddDialog(new DialogCard("bulk.title." + a.Verb, back, [.. question], [], [new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }], size: 's'));
            return;
        }
        question.Add(new BulkFields(a.Verb, a.Allowed.Select(t => t.Target)));
        page.Title("bulk.title." + a.Verb).AddDialog(new ConfirmDialog("bulk.title." + a.Verb, [.. question], "bulk.verb." + a.Verb, "/bulk/" + _kind, back, danger: a.Verb is "remove" or "stop", icon: IconOf(a.Verb)));
    }
}

/// <summary>The page of one batch: each target with where it stands, a bar, and at the end how many worked. A live region redraws it after every step; without script it shows the state at load.</summary>
[Page("/batches/{id}", "docker.read")]
public sealed class BatchPage(ReadBatch read) : Page
{
    private BatchView _batch = null!;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new ActionId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _batch = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.WithoutHead().Layout("narrow stack");
        page.Add(new LiveRegion(LiveNames.RegionBatch, BatchPart.Address(_batch.Id), LiveNames.BatchStream(_batch.Id), BatchBody.Write(_batch)));
    }
}

/// <summary>The body of the page of a batch on its own address.</summary>
[Part("/parts/batches/{id}", "docker.read")]
public sealed class BatchPart(ReadBatch read) : Part
{
    private BatchView _batch = null!;

    public static string Address(string id) => "/parts/batches/" + id;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new ActionId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _batch = result.Value;
    }

    public override IComponent Define() => BatchBody.Write(_batch);
}

/// <summary>What the page of a batch shows.</summary>
public static class BatchBody
{
    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    public static IComponent Write(BatchView b)
    {
        var body = new Sequence();
        body.Add(new El(Tag.H1, new T("bulk.verb." + b.Verb), new Text(" · "), new Counted("bulk.n_" + b.Scope, b.Items.Count)).Class("page-title"));
        body.Add(new El(Tag.P, b.Done ? new Say("batch.done_text", ("ok", N(b.Worked)), ("failed", N(b.Failed))) : new Say("batch.progress", ("done", N(b.Ended)), ("n", N(b.Items.Count)))).Class("page-sub"));
        body.Add(new Card(null, new RowList(b.Items.Select(Item))));
        if (!b.Done) body.Add(new Meter(b.Percent, 100) { LabelKey = "act.progress" });
        body.Add(new QuietLine(Ic.Lock, new SayAt("act.audited", "when", b.Started, ("person", b.Person))));
        body.Add(new LinkButton("/" + BulkRules.KindOf(b.Scope), "act.done_button", b.Done ? ButtonKind.Primary : ButtonKind.Tonal) { Wide = true });
        return body;
    }

    private static ListRow Item(BatchItem i)
    {
        var (icon, badge, kind) = i.State switch
        {
            StepState.Done => ("check-circle", "act.state.done", "ok"), StepState.Run => ("refresh", "act.state.run", "wait"), StepState.Failed => ("alert", "act.state.failed", "danger"), _ => ("clock", "act.state.wait", "no"),
        };
        IComponent? sub = i.Code is { } code ? new T("act.err." + ActionPlan.Word(code)) : null;
        return ListRow.Of(icon, i.State == StepState.Failed ? "d" : "", new Text(i.Label), sub, i.JobId is { } job ? "/actions/" + job : null, i.State == StepState.Failed, null, [new Badge(badge, kind)]);
    }
}
