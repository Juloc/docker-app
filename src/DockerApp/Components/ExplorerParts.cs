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
public sealed class GoPage(DockerApp.Actions.StartAction start, MachineSnapshot machine) : Page
{
    private static readonly Dictionary<string, string> Ends = new()
    {
        ["page"] = "", ["restart"] = "/confirm/restart", ["pause"] = "/confirm/pause", ["stop"] = "/confirm/stop", ["remove"] = "/confirm/remove", ["pull"] = "/confirm/pull", ["copy"] = "/confirm/copy", ["delete"] = "/confirm/delete",
        ["versions"] = "?tab=versions", ["logs"] = "?tab=logs", ["terminal"] = "/terminal", ["edit"] = "/edit", ["remove-db"] = "/remove", ["limit-db"] = "/limit", ["run"] = "", ["restore"] = "/restore",
    };

    private static string? Resolve(PageContext c) => Guid.TryParse(c.Route("id"), out var id) ? RowIds.PathOf(id) : null;

    public override ValueTask Load(PageContext c)
    {
        if (Resolve(c) is not { } path || !Ends.TryGetValue(c.Route("what") ?? "", out var end)) { c.Fail(Error.NotFound()); return ValueTask.CompletedTask; }
        // an update of a stack: the question page of the updates, with this stack ticked
        if (c.Route("what") == "run" && path.StartsWith("/stacks/", StringComparison.Ordinal)) { c.Redirect("/updates/run?t=" + Uri.EscapeDataString(path["/stacks/".Length..])); return ValueTask.CompletedTask; }
        // one menu serves stack rows and container rows of the stacks list (the base's menu is one for all rows): what a kind of row does not have leads to its own page, and a stack's "remove" is its uninstall page
        var isStack = path.StartsWith("/stacks/", StringComparison.Ordinal);
        var what = c.Route("what");
        // a container's "edit" is the edit page of its stack (the containers list has it in its fixed places)
        if (!isStack && what == "edit" && DockerApp.Machine.StackMath.FindContainer(machine.Current, path["/containers/".Length..]) is { } found && found.Stack.Name != DockerApp.Machine.StackMath.Apps) { c.Redirect("/stacks/" + Uri.EscapeDataString(found.Stack.Name) + "/edit"); return ValueTask.CompletedTask; }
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

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!c.Allows("docker.write")) return PageResult.From(Error.Forbidden());
        if (Resolve(c) is not { } path || c.Route("what") is not ("start" or "unpause")) return PageResult.From(Error.NotFound());
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var scope = parts is [{ } kind, _] ? kind switch { "containers" => "container", "stacks" => "project", _ => null } : null;
        if (scope is null) return PageResult.From(Error.NotFound());
        var verb = c.Route("what")!;
        if (verb == "unpause" && scope != "container") return PageResult.From(Error.NotFound());
        var result = await c.Run(start, new DockerApp.Actions.StartActionInput(scope, verb, parts[1]));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page) { }
}

/// <summary>
/// The question of the selection of a list is a form of the base's table, which posts the ticked names (<c>t</c>) and the verb (<c>do</c>); this page only leads them to the page that asks first (<c>/bulk/&lt;kind&gt;</c>, or for the
/// updates <c>/updates/run</c>), as an address that a form of method get would have made. Nothing is started here.
/// </summary>
[Page("/bulk/{kind}/ask", "docker.write", MaxBody = 16384)]
public sealed class BulkAskPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect("/" + (c.Route("kind") == "updates" ? "updates" : c.Route("kind") ?? ""));
        return ValueTask.CompletedTask;
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var kind = c.Route("kind") ?? "";
        if (kind is not ("stacks" or "containers" or "images" or "volumes" or "updates")) return ValueTask.FromResult(PageResult.From(Error.NotFound()));
        var query = string.Join('&', form.GetAll("t").Take(50).Select(t => "t=" + Uri.EscapeDataString(t)));
        var address = kind == "updates" ? "/updates/run" + (query.Length > 0 ? "?" + query : "") : "/bulk/" + kind + "?do=" + Uri.EscapeDataString(form.Get("do")) + (query.Length > 0 ? "&" + query : "");
        return ValueTask.FromResult(PageResult.Redirect(address));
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
