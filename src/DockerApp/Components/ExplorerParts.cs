using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Ui;

namespace DockerApp;

// STOPGAPS for the base (CODE-07), the parts around the explorer table (decision 424, UI-17 to UI-23) that the base's table cannot do for rows that are named, not numbered: its panel and its "⋯" menu take a Guid per row, and
// the rows of this app are a stack, a container, a volume, an image (a name or a hash). A row's id is made from its path; the menu's links go to /go/<id>/<what>, which leads on. The base chief has been told (docs/DECISIONS.md).

/// <summary>
/// The id of a row for the base's table: a Guid made of the row's path (<c>/containers/shop-web-1</c>), the same every time, so a panel's address is stable. The path is kept in memory (as far as it has been written on a page), so that
/// <see cref="GoPage"/> can lead a "⋯" link of the row to its page. A name is never read back from the address: only a path this process wrote.
/// </summary>
public static class RowIds
{
    private static readonly ConcurrentDictionary<Guid, string> Paths = new();
    private const int Limit = 20000;

    public static Guid Of(string path)
    {
        var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(path)).AsSpan(0, 16));
        if (Paths.Count < Limit) Paths.TryAdd(id, path);
        return id;
    }

    public static string? PathOf(Guid id) => Paths.TryGetValue(id, out var path) ? path : null;
}

/// <summary>
/// Leads the "⋯" menu of a row on: <c>/go/&lt;id&gt;/&lt;what&gt;</c> is a GET that goes to the row's path with a fixed ending (<c>page</c>, <c>restart</c>, <c>stop</c>, <c>remove</c>, <c>pull</c>, <c>copy</c>, <c>delete</c>, <c>versions</c>, <c>run</c>), or a POST of
/// <c>start</c> that starts the container or the stack (or of <c>unpause</c> that lets a paused container go on). An id this process has not written is 404. Both only lead to a page or a service that asks the permission itself.
/// </summary>
[Page("/go/{id}/{what}", "docker.read", MaxBody = 4096)]
public sealed class GoPage(DockerApp.Actions.StartAction start, MachineSnapshot machine, DockerApp.Images.PullImage pullImage, DockerApp.Images.RemoveImage removeImage, DockerApp.Networks.RemoveNetwork removeNetwork,
    DockerApp.Copies.CopyVolume copyVolume, DockerApp.Versions.RestoreStackVersion restoreVersion, DockerApp.Updates.StartUpdates startUpdates, DockerApp.Deploy.UpdateStackByPerson updateStack, DockerApp.Updates.SkipUpdate skipUpdate, ActionRunner runner, DockerApp.Deploy.DeployDesk deploy) : Page
{
    private string? _noRoom;      // the stack whose update found no room for its copy: the question stands over an empty page

    private static readonly Dictionary<string, string> Ends = new()
    {
        ["page"] = "", ["restart"] = "", ["pause"] = "", ["stop"] = "", ["remove"] = "/confirm/remove", ["pull"] = "", ["copy"] = "", ["delete"] = "/confirm/delete",
        ["versions"] = "?tab=versions", ["update"] = "", ["skip"] = "", ["unskip"] = "", ["settings"] = "/settings", ["logs"] = "?tab=logs", ["terminal"] = "/terminal", ["edit"] = "/edit", ["remove-db"] = "/remove", ["remove-env"] = "/remove", ["limit-db"] = "/limit", ["run"] = "", ["restore"] = "/restore",
    };

    private static string? Resolve(PageContext c) => Guid.TryParse(c.Route("id"), out var id) ? RowIds.PathOf(id) : null;

    public override ValueTask Load(PageContext c)
    {
        if (Resolve(c) is not { } path || !Ends.TryGetValue(c.Route("what") ?? "", out var end)) { c.Fail(Error.NotFound()); return ValueTask.CompletedTask; }
        // one menu serves stack rows and container rows of the stacks list (the base's menu is one for all rows): what a kind of row does not have leads to its own page, and a stack's "remove" is its uninstall page
        var isStack = path.StartsWith("/stacks/", StringComparison.Ordinal);
        var what = c.Route("what");
        // a container's "edit" is the edit page of its stack (the containers list has it in its fixed places)
        if (!isStack && what == "edit" && DockerApp.Machine.StackMath.FindContainer(machine.Current, path["/containers/".Length..]) is { } found && found.Stack.Name != DockerApp.Machine.StackMath.Apps) { c.Redirect("/stacks/" + Uri.EscapeDataString(found.Stack.Name) + "/settings"); return ValueTask.CompletedTask; }
        // the logs are one view: the container (or the containers of the stack) chosen in it
        if (what == "logs")
        {
            List<string> names = isStack ? DockerApp.Machine.StackMath.Find(machine.Current, path["/stacks/".Length..]) is { } shown ? shown.Containers.Select(x => x.Name).Take(8).ToList() : [] : [path["/containers/".Length..]];
            if (names.Count > 0) { c.Redirect("/logs" + string.Concat(names.Select((n, i) => (i == 0 ? "?c=" : "&c=") + Uri.EscapeDataString(n)))); return ValueTask.CompletedTask; }
        }
        if (isStack && what == "terminal" || !isStack && what is "edit" or "run") end = "";
        else if (isStack && what == "remove") end = "/uninstall";
        c.Redirect(path + end);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The menu's actions that need no question (decision 165: the button is the confirmation) are posts to <c>/go/&lt;id&gt;/&lt;what&gt;</c>: start, restart, stop, pause and unpause of a container or a stack, pull and remove of an image, remove of a network, copy of a volume, restore of
    /// a version. The row's path says what it is; the answer is the job's page, or the page of the versions for a restore. Only deleting data (a volume, a database, a copy, an uninstall, a container) asks first and is a link.
    /// </summary>
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!c.Allows("docker.write")) return PageResult.From(Error.Forbidden());
        if (Resolve(c) is not { } path) return PageResult.From(Error.NotFound());
        var what = c.Route("what") ?? "";
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && parts[0] is "containers" or "stacks" && what is "start" or "unpause" or "restart" or "stop" or "pause")
        {
            var scope = parts[0] == "containers" ? "container" : "project";
            if (what is "unpause" or "pause" && scope != "container") return PageResult.From(Error.NotFound());
            var started = await c.Run(start, new DockerApp.Actions.StartActionInput(scope, what, parts[1]));
            return started.Ok ? await Stay.Came(c, runner, form, "/" + parts[0], started.Value.Id) : PageResult.From(started.Error!);
        }
        if (parts.Length == 2 && parts[0] == "stacks" && what is "skip" or "unskip")
        {
            var done = await c.Run(skipUpdate, new DockerApp.Updates.SkipInput(parts[1], what == "unskip"));
            return done.Ok ? PageResult.Redirect("/updates") : PageResult.From(done.Error!);
        }
        if (parts.Length == 2 && parts[0] == "stacks" && what == "update")
        {
            var done = await c.Run(updateStack, new DockerApp.Deploy.StackCallInput(parts[1]));
            if (done.Ok) return await Stay.Came(c, runner, form, "/stacks", done.Value.Job);
            if (done.Error!.Code != "backup_space") return PageResult.From(done.Error);
            _noRoom = parts[1];
            return PageResult.Again(done.Error);
        }
        if (parts.Length == 2 && parts[0] == "images" && what is "pull" or "remove")
        {
            var input = new DockerApp.Images.ImageIdInput(parts[1]);
            var done = what == "pull" ? await c.Run(pullImage, input) : await c.Run(removeImage, input);
            return done.Ok ? await Stay.Came(c, runner, form, "/" + parts[0], done.Value.Id) : PageResult.From(done.Error!);
        }
        if (parts.Length == 2 && parts[0] == "networks" && what == "remove")
        {
            var done = await c.Run(removeNetwork, new DockerApp.Networks.NetworkName(parts[1]));
            return done.Ok ? await Stay.Came(c, runner, form, "/" + parts[0], done.Value.Id) : PageResult.From(done.Error!);
        }
        if (parts.Length == 2 && parts[0] == "volumes" && what == "copy")
        {
            var done = await c.Run(copyVolume, new DockerApp.Copies.VolumeName(parts[1]));
            return done.Ok ? await Stay.Came(c, runner, form, "/volumes", done.Value.Job) : PageResult.From(done.Error!);
        }
        if (parts.Length == 2 && parts[0] == "stacks" && what == "run")
        {
            var done = await c.Run(startUpdates, new DockerApp.Updates.UpdateNow([parts[1]]));
            return done.Ok ? PageResult.Redirect("/updates") : PageResult.From(done.Error!);
        }
        if (parts.Length == 4 && parts[0] == "stacks" && parts[2] == "versions" && what == "restore" && int.TryParse(parts[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n))
        {
            // a core stack is put back only after the short question on the version's own page (decision 183)
            if (deploy.IsCore(parts[1])) return PageResult.Redirect("/stacks/" + parts[1] + "/versions/" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/restore");
            var done = await c.Run(restoreVersion, new DockerApp.Deploy.RestoreInput(parts[1], n));
            return done.Ok ? PageResult.Redirect("/stacks/" + parts[1] + "?tab=versions", done.Value.DeployError is not null ? "edit.saved_not_started" : DockerApp.Versions.Saved.Hint(done.Value)) : PageResult.From(done.Error!);
        }
        return PageResult.From(Error.NotFound());
    }

    public override void Define(PageBody page)
    {
        if (_noRoom is null) return;
        var stack = "/stacks/" + Uri.EscapeDataString(_noRoom);
        page.TitleOf(_noRoom).Back("/stacks");
        page.AddDialog(NoRoomDialog.Of(stack, "/stacks", "backup.nospace.yes_update", ("do", "update")));
    }
}

/// <summary>
/// The selection of a list is a form of the base's table, which posts the ticked names (<c>t</c>) and the verb (<c>do</c>). Decision 165: the button is the confirmation, so the batch starts at once (one job for each target, one after the other) and
/// leads to its page; only removing containers asks first (<c>/bulk/containers</c>, a question page), and the updates lead to the page where they are chosen (<c>/updates/run</c>). At most 50 names, each a plain name (an image is its id).
/// </summary>
[Page("/bulk/{kind}/ask", "docker.write", MaxBody = 16384)]
public sealed class BulkAskPage(DockerApp.Batches.StartBatch start, DockerApp.Updates.StartUpdates startUpdates) : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect("/" + (c.Route("kind") == "updates" ? "updates" : c.Route("kind") ?? ""));
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var kind = c.Route("kind") ?? "";
        if (kind is not ("stacks" or "containers" or "images" or "volumes" or "updates")) return PageResult.From(Error.NotFound());
        var query = string.Join('&', form.GetAll("t").Take(50).Select(t => "t=" + Uri.EscapeDataString(t)));
        if (kind == "updates")
        {
            var run = await c.Run(startUpdates, new DockerApp.Updates.UpdateNow([.. form.GetAll("t").Take(50).Distinct()]));
            return run.Ok ? PageResult.Redirect("/updates") : PageResult.From(run.Error!);
        }
        var verb = form.Get("do");
        if (kind == "containers" && verb == "remove") return PageResult.Redirect("/bulk/" + kind + "?do=" + Uri.EscapeDataString(verb) + (query.Length > 0 ? "&" + query : ""));
        var result = await c.Run(start, new DockerApp.Batches.BatchInput(DockerApp.Batches.BulkRules.ScopeOf(kind) ?? "", verb, [.. form.GetAll("t").Take(50)]));
        return result.Ok ? PageResult.Redirect("/batches/" + result.Value.Id) : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) { }
}

/// <summary>The facts of a row in a side panel: a label and a value each, as the start app's panel writes them (<c>dl.facts</c>).</summary>
public sealed class FactList(IReadOnlyList<(string KeyKey, IComponent Value)> facts) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Dl); h.Class("facts"u8);
        foreach (var (key, value) in facts)
        {
            h.Open(Tag.Dt); h.T(key); h.Close(Tag.Dt);
            h.Open(Tag.Dd); value.Write(ref h); h.Close(Tag.Dd);
        }
        h.Close(Tag.Dl);
    }
}

/// <summary>What the explorer tables of the app share: the bar's head, the foot, the sort and the address of a list.</summary>
public static class Explorer
{
    /// <summary>
    /// The address of a list with the words that stay in it (a null or empty value is left out). <paramref name="path"/> may already carry a query (<c>/stacks?open=demo</c>): its words stay, except one the pairs name again, and the
    /// result has exactly one <c>?</c> (user test F16: gluing <c>?sheet=</c> onto it made an address with two).
    /// </summary>
    public static string Address(string path, params (string Name, string? Value)[] pairs)
    {
        var q = path.IndexOf('?');
        var basePath = q < 0 ? path : path[..q];
        var parts = q < 0 ? [] : path[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).Where(w => !pairs.Any(p => w.StartsWith(p.Name + "=", StringComparison.Ordinal))).ToList();
        parts.AddRange(pairs.Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value!)));
        return parts.Count == 0 ? basePath : basePath + "?" + string.Join('&', parts);
    }

    /// <summary>The content of the one bar of the table (C4): the search, which asks and keeps the filter and the sort, and the chips.</summary>
    public static IComponent Head(string labelKey, string action, string? query, string placeholderKey, IReadOnlyList<(string, string)> keep, IComponent? chips, IComponent? buttons = null)
    {
        var parts = new List<IComponent> { new Toolbar(labelKey, action) { SearchValue = query ?? "", SearchPlaceholderKey = placeholderKey, Keep = keep } };
        if (chips is not null) parts.Add(chips);
        if (buttons is not null) parts.Add(buttons);
        return new El(Tag.Div, [.. parts]).Class("table-bar-head");
    }

    /// <summary>The foot of the card: how many rows are shown, the pager where there is one, and a line of the page's own (when Docker was last asked).</summary>
    public static IComponent Foot(int shown, string? next = null, IComponent? line = null) =>
        new El(Tag.Div, new Say("table.shown", ("n", shown.ToString(System.Globalization.CultureInfo.InvariantCulture))), new Pager(next), line ?? new Text("")).Class("table-foot-row");

    /// <summary>The rows in the order of the column the person chose. The keys are the page's own, a key it did not offer is the default (the address can never name another column).</summary>
    public static IReadOnlyList<T> Sorted<T>(IReadOnlyList<T> rows, string key, bool descending, IReadOnlyDictionary<string, Func<T, IComparable>> keys)
    {
        if (!keys.TryGetValue(key, out var by)) return rows;
        var ordered = descending ? rows.OrderByDescending(by) : rows.OrderBy(by);
        return [.. ordered];
    }

    /// <summary>The sort a query asks for: only a key of <paramref name="keys"/> passes.</summary>
    public static (string Key, bool Descending) ParseSort(PageContext c, IReadOnlyDictionary<string, string> keys, string defaultKey) =>
        TableSort.Parse(c.Query("sort"), c.Query("dir"), keys.Keys.ToArray(), defaultKey, false);

    /// <summary>The buttons of a panel's foot: a row of the kit's buttons (one primary at most, the rest quiet).</summary>
    public static IComponent PanelFoot(params IComponent[] buttons) => new El(Tag.Div, buttons).Class("cluster").Class("between");

    public static string Hex(string text) => Regex.Replace(text, "^sha256:", "");
}
