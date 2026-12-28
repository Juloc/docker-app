using System.Globalization;
using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;
using Base.Web.Settings;
using DockerApp.Actions;
using DockerApp.Machine;

namespace DockerApp.Updates;

/// <summary>
/// Updates (slice 6, decision 74): what has a newer image, from where to where, with the notes, in which state; the button "Update now" of a row and the ticks for several (they lead to a question that names the copies); "Fetch the newest" asks the registries now; the update
/// window with its next start, which its card opens in place to edit (<c>?edit=window</c>, the one place of the window: owner's C5); and what was done lately. The look of the agreed mockup: a dense table, no dividing lines, the state as the base's tag. The check itself runs by itself (<see cref="UpdateRunner.TickAsync"/>); this page changes nothing but a check.
/// </summary>
[Page("/updates", "docker.read", MaxBody = 4096), Budget(Trips = 6)]   // the files the list is judged against (decision 219), and the stored icons
public sealed class UpdatesPage(ReadUpdates read, CheckUpdates check, UpdateScanner scanner) : Page
{
    /// <summary>The fields of the update window: on or off, which days, from which hour and for how many hours (in the installation's time zone), and how often the registries are asked. The rule of each setting is the check; a wrong value stands at its field.</summary>
    private UpdatesView _view = UpdatesView.NotRead;
    private bool _canWrite, _canSet;
    private string? _query;
    private Guid? _open;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _canSet = c.Allows(BasePermissions.Settings);
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        if (Guid.TryParse(c.Query("panel"), out var id)) _open = id;
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        // the window is set under the settings (decision 263): an old address leads there
        if (c.Query("edit") == "window" && c.Allows(BasePermissions.Settings)) c.Redirect("/settings/updates");
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(check, default);
        return result.Ok ? PageResult.Redirect("/updates") : PageResult.Again(result.Error!);
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    public override void Define(PageBody page)
    {
        page.Title("upd.title").HeadUnseen().SearchInPage();
        if (_view.Problems.Count > 0) page.Add(UpdatesBodies.NotChecked(_view.Problems));
        var searching = scanner.Searching;
        page.Add(UpdateListPart.Region(_view, _canWrite, _canSet, searching, _query, _open));
        // without script a search that runs is followed by asking the page again
        if (searching is not null) page.Add(new NoScriptRefresh(3));
        // the design's two keys: "Update all" is the main one and the check the quiet one beside it; with nothing to take together the check is the only key
        var all = _canWrite ? UpdatesList.ForAll(_view).Count : 0;
        var fetch = UpdateSearchKey.Of(searching, all >= 2 ? ButtonKind.Tonal : ButtonKind.Primary);
        IComponent[] keys = all >= 2 ? [new LinkButton("/updates/all", "upd.all", ButtonKind.Primary) { IconName = Signs.Update, Dialog = true, Words = [("n", N(all))] }, fetch] : [fetch];
        // with nothing listed there is no bar of a table to hold the way to the settings
        if (_canSet && _view.Rows.Count == 0 && _view.Skipped.Count == 0) keys = [.. keys, new LinkButton("/settings/updates", "upd.settings", ButtonKind.Quiet) { IconName = "sliders" }];
        if (_canWrite) page.Add(new ActionBar(null, null, keys) { Pill = true });
    }
}

/// <summary>"Search now" as base's job key: it shows the search that runs in itself, and how far it is, without the page waiting.</summary>
internal static class UpdateSearchKey
{
    public static JobKey Of(SearchProgress? searching, ButtonKind kind) => new("/updates", "upd.fetch")
    {
        Id = "upd-check", IconName = Ic.Search, Kind = kind, Counts = true,
        State = searching is { } p ? JobKeyState.Running(p.Of > 0 ? p.Done * 100 / p.Of : null, null, Math.Min(p.Done + 1, p.Of), p.Of) : JobKeyState.Ready,
        Source = UpdateSearchPart.Address, Stream = LiveNames.CheckStream, Region = LiveNames.RegionUpdate, RunningKey = "upd.busy",
    };
}

/// <summary>The key of the search as it is now, for the key itself to ask while the search runs.</summary>
[Part("/parts/updates/search", "docker.write")]
public sealed class UpdateSearchPart(UpdateScanner scanner) : Part
{
    public const string Address = "/parts/updates/search";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override IComponent Define() => UpdateSearchKey.Of(scanner.Searching, ButtonKind.Primary);
}

/// <summary>Starts a run of updates for the stacks named (<c>t</c>): a small post from the "Update now" buttons, the menu and the selection, no question (decision 165; the run copies the volumes of a stack first, as before, and the page of the run shows each stack and why one is left out). A get leads to the list.</summary>
[Page("/updates/run", "docker.write", MaxBody = 16384)]
public sealed class UpdateAskPage(StartUpdates start) : Page
{
    public override ValueTask Load(PageContext c)
    {
        if (c.Request.Method == "GET") c.Redirect("/updates");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(start, new UpdateNow([.. form.GetAll("t").Distinct()]));
        return result.Ok ? PageResult.Redirect("/updates") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page) => ActionFailed.Define(page, "updates", "/updates", Form.Problem);
}

/// <summary>The page of one run: each stack with its steps (copy, update, check, way back) and where it stands. A live region redraws it after every step; without script it shows the state at load.</summary>
[Page("/updates/runs/{id}", "docker.read")]
public sealed class UpdateRunPage(ReadUpdateRun read) : Page
{
    private UpdateRunView _run = null!;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new ActionId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _run = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.WithoutHead().Layout("narrow stack");
        page.Add(new LiveRegion(LiveNames.RegionUpdate, UpdateRunPart.Address(_run.Id), LiveNames.UpdateStream(_run.Id), UpdatesBodies.Run(_run)));
    }
}

/// <summary>The body of the page of a run on its own address.</summary>
[Part("/parts/updates/runs/{id}", "docker.read")]
public sealed class UpdateRunPart(ReadUpdateRun read) : Part
{
    private UpdateRunView _run = null!;

    public static string Address(string id) => "/parts/updates/runs/" + id;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new ActionId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _run = result.Value;
    }

    public override IComponent Define() => UpdatesBodies.Run(_run);
}

/// <summary>The one question before "Update all" (decision 245): how many, and that the apps are away for a moment. The yes starts the run the rows' keys start, for the stacks of <see cref="UpdatesList.ForAll"/>.</summary>
[Page("/updates/all", "docker.write", MaxBody = 4096)]
public sealed class UpdateAllPage(ReadUpdates read, StartUpdates start) : Page
{
    private IReadOnlyList<string> _stacks = [];

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _stacks = [.. UpdatesList.ForAll(result.Value).Take(50)];
        if (_stacks.Count == 0 && c.Request.Method == "GET") c.Redirect("/updates");
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (_stacks.Count == 0) return PageResult.Redirect("/updates");
        var result = await c.Run(start, new UpdateNow([.. _stacks]));
        return result.Ok ? PageResult.Redirect("/updates") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page) => page.Title("upd.all.title").AddDialog(new ConfirmDialog("upd.all.title",
        [new Muted(new TWith("upd.all.text", "n", _stacks.Count.ToString(CultureInfo.InvariantCulture)))], "upd.all.confirm", "/updates/all", "/updates", danger: false, icon: Ic.Refresh, problem: Form.Problem));
}

/// <summary>The list as it is now, for the region of the page: while a run goes, its stream says when to ask again.</summary>
[Part("/parts/updates/list", "docker.read"), Budget(Trips = 6)]        // the marks, what was done, the files, the stored icons
public sealed class UpdateListPart(ReadUpdates read, UpdateScanner scanner) : Part
{
    public const string Address = "/parts/updates/list";
    private UpdatesView _view = UpdatesView.NotRead;
    private bool _canWrite, _canSet;

    public static IComponent Region(UpdatesView view, bool canWrite, bool canSet, SearchProgress? searching, string? query, Guid? open) =>
        new LiveRegion(LiveNames.RegionUpdate, Address, view.Running is { } going ? LiveNames.UpdateStream(going.Id) : LiveNames.CheckStream, Body(view, canWrite, canSet, searching, query, open));

    private static IComponent Body(UpdatesView view, bool canWrite, bool canSet, SearchProgress? searching, string? query = null, Guid? open = null) => new El(Tag.Div, new UpdatesList(view, canWrite, canSet, searching, query, open)).Class("stack");

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _canSet = c.Allows(BasePermissions.Settings);
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override IComponent Define() => Body(_view, _canWrite, _canSet, scanner.Searching);
}

/// <summary>"Skip" and "Show it again" of a row (decision 260): a small post, back to the list. A get leads there too.</summary>
[Page("/updates/skip", "docker.write", MaxBody = 4096)]
public sealed class UpdateSkipPage(SkipUpdate skip) : Page
{
    public override ValueTask Load(PageContext c)
    {
        if (c.Request.Method == "GET") c.Redirect("/updates");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(skip, new SkipInput(form.Get("t") ?? "", form.Get("undo") == "1"));
        return result.Ok ? PageResult.Redirect("/updates") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page) => ActionFailed.Define(page, "updates", "/updates", Form.Problem);
}
