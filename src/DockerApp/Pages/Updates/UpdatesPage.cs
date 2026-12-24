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
[Page("/updates", "docker.read", MaxBody = 4096), Budget(Trips = 5)]   // the stored files the list is judged against (decision 219), and ?edit=window reads the installation's settings too
public sealed class UpdatesPage(ReadUpdates read, CheckUpdates check, ReadInstallationSettings readSettings, SaveInstallationSettings saveSettings, SettingRules rules) : Page
{
    /// <summary>The fields of the update window: on or off, which days, from which hour and for how many hours (in the installation's time zone), and how often the registries are asked. The rule of each setting is the check; a wrong value stands at its field.</summary>
    public static readonly SettingField[] WindowFields =
    [
        SettingField.Switch(UpdateRules.WindowOnKey, "upd.set.on", false, "upd.set.on_hint"),
        SettingField.OneOf(UpdateRules.WindowDaysKey, "upd.set.days", [.. UpdateRules.DayWords.Select(w => new Choice(w, "upd.day." + w))], "all"),
        SettingField.Number(UpdateRules.WindowStartKey, "upd.set.start", 0, 23, UpdateRules.DefaultStart, "upd.set.start_hint"),
        SettingField.Number(UpdateRules.WindowHoursKey, "upd.set.hours", 1, UpdateRules.MaxHours, UpdateRules.DefaultHours, "upd.set.hours_hint"),
        SettingField.Number(UpdateRules.CheckHoursKey, "upd.set.check", 1, UpdateRules.MaxCheckHours, UpdateRules.DefaultCheckHours, "upd.set.check_hint"),
    ];

    public const string WindowForm = "window";
    private const string CheckForm = "upd-check";
    private bool _edit, _canEdit;
    private IReadOnlyDictionary<string, string> _stored = new Dictionary<string, string>();
    private UpdatesView _view = UpdatesView.NotRead;
    private bool _canWrite;
    private bool _justChecked;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _justChecked = c.Query("checked") == "1";
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        // the card of the window opens in place for a person who may change the installation's settings
        _canEdit = c.Allows(BasePermissions.Settings);
        _edit = _canEdit && c.Query("edit") == WindowForm;
        if (_edit)
        {
            var settings = await c.Run(readSettings, default);
            if (!settings.Ok) { c.Fail(settings.Error!); return; }
            _stored = settings.Value;
        }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        // the form of the window card: its own save (the service asks for the permission of the settings itself)
        if (c.Query("edit") == WindowForm)
        {
            await Load(c);
            var (input, error) = SettingsGroup.Read(form, WindowFields, rules, SettingScope.Instance);
            if (error is not null) return PageResult.Again(error);
            var saved = await c.Run(saveSettings, input!);
            return saved.Ok ? PageResult.Redirect("/updates", "settings.saved") : PageResult.Again(saved.Error!);
        }
        var result = await c.Run(check, default);
        return result.Ok ? PageResult.Redirect("/updates?checked=1") : PageResult.Again(result.Error!);
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    public override void Define(PageBody page)
    {
        page.Title("upd.title").LargeHeadings();                    // the updates design (22 Dec): a title, the facts under it, no hero
        // the answer of "Fetch the newest" stays on the page as a line of its own (not a toast that is gone): what the check found, and when it was
        if (_justChecked) page.Add(new Notice(_view.Rows.Count > 0 ? "info" : "ok", _view.Rows.Count > 0 ? new Say("upd.checked_n", ("n", N(UpdatesBodies.Count(_view)))) : new T("upd.checked_none")));
        if (_view.Problems.Count > 0) page.Add(UpdatesBodies.NotChecked(_view.Problems));
        var left = UpdateListPart.Region(_view, _canWrite);
        IComponent? editor = _edit ? new SettingsGroup("upd.settings.card", WindowFields, _stored, Form, "/updates?edit=" + WindowForm) { Id = WindowForm } : null;
        page.Add(new El(Tag.Div, left, UpdatesBodies.Side(_view, editor, _canEdit)).Class("dk-grid"));
        // "Fetch the newest" asks the registries now (a form that posts to this page)
        // UpdatesPage.js turns the button into "Check is running…" the moment it is pressed (the registries answer in a few seconds); the word is written here (I18N-01)
        if (_canWrite) page.Add(new El(Tag.Span, new T("upd.busy")).Class("upd-busy").Set(Attr.Hidden, ""));
        // the design's two keys: "Update all" is the main one and the check the quiet one beside it; with nothing to take together the check is the only key
        var all = _canWrite ? UpdatesList.ForAll(_view).Count : 0;
        var fetch = new Button("upd.fetch", all >= 2 ? ButtonKind.Tonal : ButtonKind.Primary) { FormId = CheckForm, IconName = Ic.Search };
        IComponent[] keys = all >= 2 ? [new LinkButton("/updates/all", "upd.all", ButtonKind.Primary) { IconName = Ic.Refresh, Dialog = true, Words = [("n", N(all))] }, fetch] : [fetch];
        if (_canWrite) page.Add(new ActionBar(null, null, keys) { Pill = true, InHeadWide = true });
        if (_canWrite) page.Add(new Form("/updates") { Id = CheckForm, Layout = "" });
    }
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
[Part("/parts/updates/list", "docker.read")]
public sealed class UpdateListPart(ReadUpdates read) : Part
{
    public const string Address = "/parts/updates/list";
    private UpdatesView _view = UpdatesView.NotRead;
    private bool _canWrite;

    public static IComponent Region(UpdatesView view, bool canWrite) =>
        new LiveRegion(LiveNames.RegionUpdate, Address, view.Running is { } going ? LiveNames.UpdateStream(going.Id) : null, Body(view, canWrite));

    private static IComponent Body(UpdatesView view, bool canWrite) => new El(Tag.Div, new UpdatesList(view, canWrite)).Class("stack");

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override IComponent Define() => Body(_view, _canWrite);
}
