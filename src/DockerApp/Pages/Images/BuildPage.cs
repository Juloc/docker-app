using System.Globalization;
using Base.Core;
using Base.Ui;
using DockerApp.Machine;
using DockerApp.Databases;
using Base.Service;
using Base.Web;

namespace DockerApp.Images;

/// <summary>The hidden fields of a post of a page's pill (the fields stand in a form of their own, the button in the pill names it).</summary>
internal sealed class Hidden(params (string Name, string Value)[] fields) : IComponent
{
    public void Write(ref Html h)
    {
        foreach (var (name, value) in fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
    }
}

/// <summary>
/// The newest build of a recipe (decision 208, the drafts he chose): while it runs, the steps and one bar with the log folded; done, what to write into a stack, size and duration; failed, why and the last lines. The page can be left, the build goes on.
/// </summary>
[Page("/images/recipes/{id}/build", "docker.read", MaxBody = 4096)]
public sealed class BuildPage(ReadImageBuild read, ReadImageRecipes recipes, BuildImage build, StopImageBuild stop, JobRuns runs) : Page
{
    private const int LastLines = 8;
    private BuildView? _view;
    private StepJobView? _job;
    private string _name = "", _revision = "";
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        if (!Guid.TryParse(c.Route("id"), out var id)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new BuildLogInput(id, BuildLog.MaxLines));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var list = await c.Run(recipes, default(None));
        if (list.Ok && list.Value.Recipes.FirstOrDefault(r => r.Id == id) is { } recipe) (_name, _revision) = (recipe.Name, recipe.Revision);
        if (_view.Build?.Job is { } job && await runs.ReadViewAsync(job, c.Ct) is { } found) _job = found.View;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (RecipePaths.Id(c) is not { } id) return PageResult.From(Error.NotFound());
        if (form.Get("do") == "stop")
        {
            var stopped = await c.Run(stop, new RecipeKey(id));
            return stopped.Ok ? PageResult.Redirect(RecipePaths.Recipe(id, "/build")) : Answers.Failed(stopped.Error!);
        }
        var started = await c.Run(build, new BuildInput(id, form.Get("revision")));
        return started.Ok ? PageResult.Redirect(RecipePaths.Recipe(id, "/build")) : Answers.Failed(started.Error!);
    }

    public override void Define(PageBody page)
    {
        var v = _view!;
        page.TitleOf(_name).Back("/images").Layout("narrow stack");
        page.Add(new ProblemNotice(Form.Problem));
        var b = v.Build;
        var running = b?.State is BuildWords.Queued or BuildWords.Running;
        if (b is null) page.Add(new EmptyState(Ic.List, "bld.none"));
        else
        {
            page.Add(new El(Tag.H2, new Say("bld.state." + b.State, ("image", b.Image))));
            if (_job is not null) page.Add(new JobPanel(_job, ImageDoors.JobHref(b.Job!.Value)) { StepPrefix = "imgbuild.step." });
            if (b.State == BuildWords.Running && v is { StepNumber: { } step, Steps: { } of })
                page.Add(new Muted(new Say("bld.step", ("step", step.ToString(CultureInfo.InvariantCulture)), ("total", of.ToString(CultureInfo.InvariantCulture)), ("what", v.Instruction ?? ""))));
            if (running) page.Add(new Muted(new T(b.State == BuildWords.Queued ? "bld.queued_note" : "bld.note")));
            if (b.State == BuildWords.Ok) Done(page, b);
            if (b.State == BuildWords.Failed)
            {
                page.Add(new Notice("danger", new Raw((ref Html h) => { if (b.Code is null || !h.TryT("err.ib_" + b.Code)) h.T("err.ib_failed"); })));
                if (v.Lines.Count > 0) page.Add(new Card("bld.last_lines", new ZonedLastLines([.. v.Lines.TakeLast(LastLines)])));
            }
            var href = RecipePaths.Recipe(v.Id, "/build");
            page.Add(new FoldCard("bld.log", new ZonedBuildLog(v.Lines, running ? LiveNames.ImageBuildStream(b.Id) : null, ImageDoors.LogHref(b.Id))) { SubPlural = ("bld.lines", v.Lines.Count), Id = "log" });
        }
        if (!_canWrite || _name.Length == 0) return;
        var path = RecipePaths.Recipe(v.Id);
        page.Add(new Form(path + "/build", new Hidden(("do", running ? "stop" : "build"), ("revision", _revision))) { Id = "build-form" });
        var edit = new LinkButton(path, "img.edit", ButtonKind.Quiet) { IconName = Ic.Edit, InMenu = true };
        IComponent main = running
            ? new Button("bld.stop", ButtonKind.Quiet) { FormId = "build-form", IconName = Ic.X, InMenu = true }
            : new Button(b is null ? "img.build" : "bld.again", ButtonKind.Primary) { FormId = "build-form", IconName = b is null ? "play" : Ic.Refresh };
        page.Add(new ActionBar(null, null, main, edit) { Pill = true });
    }

    private static void Done(PageBody page, BuildRow b)
    {
        page.Add(new Notice("ok", new Sequence().Add(new Say("bld.built_line", ("image", b.Image))).Add(new Text(" ")).Add(new El(Tag.Code, new Text("image: " + b.Image)))));
        var seconds = b is { StartedAt: { } from, EndedAt: { } to } ? Math.Max(0, (int)(to - from).TotalSeconds) : 0;
        page.Add(new Card(null, new Facts(
            ("col.size", new Raw((ref Html h) => { if (b.Size is { } size) h.Text(Fmt.Bytes(ref h, size)); else h.Text("–"); })),
            ("bld.duration", new Say("bld.duration_value", ("minutes", (seconds / 60).ToString(CultureInfo.InvariantCulture)), ("seconds", (seconds % 60).ToString(CultureInfo.InvariantCulture)))))));
    }

    private static List<Base.Ui.LogLine> Shown(IReadOnlyList<BuildLine> lines, TimeZoneInfo zone) =>
        [.. lines.Select(l => new Base.Ui.LogLine(l.Error ? "error" : "info", l.Text, TimeZoneInfo.ConvertTime(l.At, zone).ToString("HH:mm:ss", CultureInfo.InvariantCulture)))];

    private sealed class ZonedLastLines(IReadOnlyList<BuildLine> lines) : IComponent
    {
        public void Write(ref Html h) => new LogView("bld.last_lines", Shown(lines, h.Context.Zone)).Write(ref h);
    }

    /// <summary>The base's live log with the clock of each line in the person's zone (the zone is known only while writing).</summary>
    private sealed class ZonedBuildLog(IReadOnlyList<BuildLine> lines, string? stream, string download) : IComponent
    {
        public void Write(ref Html h)
        {
            new LiveLog("bld.log", Shown(lines, h.Context.Zone)) { Stream = stream, DownloadHref = download }.Write(ref h);
        }
    }
}
