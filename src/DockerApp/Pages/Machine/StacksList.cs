using System.Globalization;
using Base.Service;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>What the markup of the stacks list needs besides the rows: who may write, the host the port links lead to, and the address of the list (a sheet and a fold are written into it).</summary>
public sealed record ListCtx(bool CanWrite, string Host, string Here, Func<string, string> FoldHref);

/// <summary>
/// The stacks list as ONE markup for a wide screen and for a phone (owner's decision of 11 Dec 2026): rows made of cells in a grid, the same columns for a stack and for its containers below it. A wide screen sets the cells in columns, a phone
/// (under 640 px) sets the same cells as cards (app.css). A stack row opens its containers: with script at once (<c>aria-expanded</c>, the containers come as a part and the address keeps <c>?open=</c>), without script by the chevron's link. The values
/// that change are <c>data-live</c> cells that <c>StacksList.js</c> sets from the stream of <see cref="StackCells"/> (base decision 446); a number's thin bar is a class of twentieths because a page may not write a style.
/// // stopgap until base has a grid table with rows that fold open (CODE-07, C-14): the base's table knows no row with values that folds open to rows in the same columns, and no bottom sheet that is filled by a part.
/// </summary>
public static class StacksMarkup
{
    private static readonly Attr AriaExpanded = Attr.Of("aria-expanded"), DataId = Attr.Data("id"), DataLive = Attr.Data("live"), DataName = Attr.Data("name"), DataStream = Attr.UrlOf("data-stream"),
        DataFold = Attr.UrlOf("data-fold"), DataKids = Attr.UrlOf("data-kids"), AriaDisabled = Attr.Of("aria-disabled"), DataTrouble = Attr.Data("trouble");

    private static string N(long n) => n.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ small parts

    /// <summary>The look of a state word: the class a live cell gets for the state the watcher sends (the script has the same table).</summary>
    public static string StateClass(string state) => state switch { "ok" => "ok", "warn" => "warn", "blocked" => "bad", _ => "neu" };

    private static void Live(ref Html h, string key, StackEntry e, string? cls = null)
    {
        var cell = StackCells.Cell(ref h, key, e);
        h.Open(Tag.Span); if (cls is not null) h.Class(cls); h.Set(DataLive, key);
        if (cell.State is { } state) { h.Class("st"); h.Class(StateClass(state)); }
        h.Text(cell.Text);
        h.Close(Tag.Span);
    }

    /// <summary>The start of a phone card's second line: the state in words where a stack or a container does not simply run, else nothing (a wide row has the state in its own column). The script keeps it up with the <c>state</c> cell.</summary>
    private static void Trouble(ref Html h, StackEntry e)
    {
        var state = StackCells.Cell(ref h, "state", e);
        h.Open(Tag.Span); h.Set(DataTrouble, ""); if (state.State != "ok") h.Text(state.Text + " · "); h.Close(Tag.Span);
    }

    /// <summary>The label tags of a stack: Core, App, Foreign and, when a newer version is known, Update.</summary>
    public static void TagsOf(ref Html h, StackLine s)
    {
        foreach (var l in StackRules.LabelsOf(s)) TagLabel(ref h, l);
    }

    public static void TagLabel(ref Html h, StackLabel l)
    {
        h.Open(Tag.Span); h.Class("stk-tag"); h.Class("tg-" + StackRules.TagWord(l)); h.T("sk.tag." + StackRules.TagWord(l)); h.Close(Tag.Span);
    }

    private static void Bar(ref Html h, double percent) { h.Open(Tag.I); h.Class("stk-bar"); h.Class("w" + N(StackRules.Bar(percent))); h.Close(Tag.I); }

    // ------------------------------------------------------------------ the actions

    private readonly record struct Look(string Label, string Icon);

    private static Look LookOf(RowAct a) => a switch
    {
        RowAct.Logs => new("sk.act.logs", "book"), RowAct.Terminal => new("container.tab_terminal", "monitor"), RowAct.Restart => new("act.restart", Ic.SkipBack), RowAct.Stop => new("act.stop", "power"), RowAct.Start => new("act.start", "play"),
        RowAct.Pause => new("act.pause", "pause"), RowAct.Resume => new("act.unpause", "play"), RowAct.Update => new("sk.act.update", Ic.Refresh), RowAct.Down => new("sk.act.down", "down"), RowAct.Pull => new("act.pull", "download"), RowAct.Forget => new("sk.act.forget", "trash"), RowAct.Compose => new("sk.act.compose", "file"),
        RowAct.Env => new("sk.act.env", "sliders"), RowAct.Versions => new("sk.act.versions", "clock"), RowAct.Exceptions => new("sk.act.exceptions", "alert"), RowAct.Adopt => new("sk.act.adopt", "download"), RowAct.TakeIn => new("sk.act.take_in", "download"), RowAct.Uninstall => new("sk.act.uninstall", "x"), RowAct.UninstallData => new("sk.act.uninstall_data", "trash"),
        RowAct.Inspect => new("sk.act.inspect", "info"), _ => new("sk.act.inspect", "info"),
    };

    private static string Esc(string name) => Uri.EscapeDataString(name);

    /// <summary>Where an action leads (a link), or what it posts (a form): the address and, for a post, its fields. Every address is one of the routes that exist.</summary>
    private static (string Url, (string, string)[]? Fields) Target(RowAct a, ActMode mode, StackLine s, StackKid? k)
    {
        if (k is null)
        {
            var n = Esc(s.Name);
            return a switch
            {
                RowAct.Logs => ("/logs" + string.Concat(StackRules.LogNames(s).Select((c, i) => (i == 0 ? "?c=" : "&c=") + Esc(c))), null),
                RowAct.Restart => ("/stacks/" + n, [("do", "restart")]),
                RowAct.Stop => ("/stacks/" + n, [("do", "stop")]),
                RowAct.Start => ("/stacks/" + n, [("do", "start")]),
                RowAct.Update => mode == ActMode.Post ? ("/stacks/" + n, [("do", "update")]) : ("/updates/run", [("t", s.Name)]),
                RowAct.Pull => ("/stacks/" + n, [("do", "pull")]),
                RowAct.Forget => ("/stacks/" + n, [("do", "forget")]),
                RowAct.Down => ("/stacks/" + n, [("do", "down")]),
                RowAct.Compose => ("/stacks/" + n + "/edit", null),
                RowAct.Env => ("/stacks/" + n + "/edit?tab=env", null),
                RowAct.Versions => ("/stacks/" + n + "?tab=versions", null),
                RowAct.Exceptions => ("/stacks/" + n + "/edit#exceptions", null),
                RowAct.Adopt => ("/adopt/" + n, null),
                RowAct.TakeIn => ("/stacks/" + n + "/take-over", null),
                RowAct.Uninstall => ("/stacks/" + n + "/uninstall", [("do", "uninstall")]),
                RowAct.UninstallData => ("/stacks/" + n + "/uninstall?data=1", null),
                _ => ("/stacks/" + n, null),
            };
        }
        var c = Esc(k.Row.Name);
        return a switch
        {
            RowAct.Logs => ("/logs?c=" + c, null),
            RowAct.Terminal => ("/containers/" + c + "/terminal", null),
            RowAct.Restart => ("/containers/" + c, [("do", "restart")]),
            RowAct.Stop => ("/containers/" + c, [("do", "stop")]),
            RowAct.Start => ("/containers/" + c, [("do", "start")]),
            RowAct.Pause => ("/containers/" + c, [("do", "pause")]),
            RowAct.Resume => ("/containers/" + c, [("do", "unpause")]),
            _ => ("/containers/" + c + ContainerBodies.FromStack, null),
        };
    }

    private static void Icn(ref Html h, string icon) => Icon.Write(ref h, icon);

    /// <summary>One action as a button: a link, a form that posts (the button is the confirmation), or a greyed one with its reason. <paramref name="labelled"/> puts the words under the icon (the sheet).</summary>
    private static void Act(ref Html h, ActionSlot a, StackLine s, StackKid? k, string cls, bool labelled, string? wrap = null, string? back = null)
    {
        var look = LookOf(a.Act);
        if (a.Mode == ActMode.Disabled)
        {
            h.Open(Tag.Span); h.Class(cls); h.Class("off"); if (wrap is not null) h.Class(wrap); h.Set(Attr.Role, "button"); h.Set(AriaDisabled, "true"); h.AttrT(Attr.Title, a.Reason!); h.AttrT(Attr.AriaLabel, look.Label);
            Icn(ref h, look.Icon); if (labelled) { h.Open(Tag.Span); h.T(look.Label); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            return;
        }
        var (url, fields) = Target(a.Act, a.Mode, s, k);
        if (fields is null)
        {
            h.Open(Tag.A); h.Class(cls); if (wrap is not null) h.Class(wrap); h.Set(Attr.Href, url);
            h.AttrT(Attr.Title, look.Label); h.AttrT(Attr.AriaLabel, look.Label);
            Icn(ref h, look.Icon); if (labelled) { h.Open(Tag.Span); h.T(look.Label); h.Close(Tag.Span); }
            h.Close(Tag.A);
            return;
        }
        h.Open(Tag.Form); h.Class("stk-f"); if (wrap is not null) h.Class(wrap); h.Set(Attr.Method, "post"); h.Set(Attr.Action, url);
        if (h.FormToken is { } token) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, RequestChecks.TokenField); h.Set(Attr.Value, token); }
        foreach (var (name, value) in fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
        // a stack's action from the list comes back to the list it was clicked in, with a note (F9, F15)
        if (back is not null && k is null) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "h"); h.Set(Attr.Value, back); }
        h.Open(Tag.Button); h.Class(cls); h.Set(Attr.Type, "submit"); h.AttrT(Attr.Title, look.Label); h.AttrT(Attr.AriaLabel, look.Label);
        Icn(ref h, look.Icon); if (labelled) { h.Open(Tag.Span); h.T(look.Label); h.Close(Tag.Span); }
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    /// <summary>A greyed button with its reason as the title, for a container's page and its fixed slots (the same look as the stacks list: shown, not possible, and why). <paramref name="slot"/> is the small icon of a table row, else a button with its words.</summary>
    public static void Off(ref Html h, ActionSlot a, bool slot)
    {
        var look = LookOf(a.Act);
        h.Open(Tag.Span); h.Class("btn"); if (slot) { h.Class("sm"); h.Class("icon-only"); } h.Class("quiet"); h.Class("off");
        h.Set(Attr.Role, "button"); h.Set(AriaDisabled, "true"); h.AttrT(Attr.Title, a.Reason ?? look.Label); h.AttrT(Attr.AriaLabel, look.Label);
        Icn(ref h, look.Icon); if (!slot) { h.Open(Tag.Span); h.T(look.Label); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }

    private static void Gap(ref Html h) { h.Open(Tag.Span); h.Class("ab"); h.Class("gap"); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }

    /// <summary>
    /// The "..." of a row: the base's row menu (a menu next to its button on a wide screen, a sheet from below on a phone; C12) with every action of the row. A question opens as the base's dialog; an action that is not possible stays out and
    /// its reason stands at the foot of the menu (F34). The wrapper's class <c>row-more</c> gives the base's top-layer menu and phone sheet outside the explorer table (base 2.0.1, decision 539).
    /// </summary>
    public static void RowMenu(ref Html h, StackLine s, StackKid? k, string here, IReadOnlyList<ActionSlot> acts, string wrap = "row-more q-more")
    {
        var items = new List<MenuItem>();
        foreach (var a in acts.Where(a => a.Mode != ActMode.Disabled))
        {
            var look = LookOf(a.Act);
            var (url, fields) = Target(a.Act, a.Mode, s, k);
            var danger = a.Act is RowAct.Down or RowAct.Forget or RowAct.UninstallData;
            if (fields is null) items.Add(MenuItem.Link(look.Label, url, look.Icon, danger));
            else items.Add(MenuItem.Post(look.Label, url, look.Icon, danger, k is null ? fields.Append(("h", here)).ToArray() : fields));
        }
        var why = acts.Where(a => a.Mode == ActMode.Disabled && a.Reason is not null).Select(a => a.Reason!).Distinct().ToList();
        if (why.Count > 0) { items.Add(MenuItem.Separator()); items.AddRange(why.Select(MenuItem.Heading)); }
        h.Open(Tag.Span); foreach (var cls in wrap.Split(' ')) h.Class(cls);
        new Menu("sk.act.more", [.. items]) { IconName = "more" }.Write(ref h);
        h.Close(Tag.Span);
    }

    /// <summary>The icons of a row's last cell: five places (a stack: Logs, Restart, Stop or Start, Update, "⋯"; a container: Logs, Terminal, Restart, Stop or Start, "⋯"); a place the row lacks is empty, so the icons stay under each other.</summary>
    private static void Icons(ref Html h, StackLine s, StackKid? k, ListCtx c)
    {
        var acts = k is null ? StackRules.StackActions(s, c.CanWrite) : StackRules.KidActions(s, k, c.CanWrite);
        ActionSlot? Of(params RowAct[] any) => acts.FirstOrDefault(a => any.Contains(a.Act));
        h.Open(Tag.Div); h.Class("stk-acts");
        var logs = Of(RowAct.Logs); if (logs is not null) Act(ref h, logs, s, k, "ab", false, k is null ? null : "q-logs"); else Gap(ref h);
        if (k is null)
        {
            var restart = Of(RowAct.Restart); if (restart is not null) Act(ref h, restart, s, k, "ab", false, "q-run", c.Here); else Gap(ref h);
            var stop = Of(RowAct.Stop, RowAct.Start); if (stop is not null) Act(ref h, stop, s, k, "ab", false, stop.Act == RowAct.Start ? "q-stopped" : null, c.Here); else Gap(ref h);
            var up = Of(RowAct.Update); if (up is not null) { h.Open(Tag.Span); h.Class("stk-up"); if (s.Update is not null) h.Class("hi"); Act(ref h, up, s, k, "ab", false, null, c.Here); h.Close(Tag.Span); } else Gap(ref h);
        }
        else
        {
            var term = Of(RowAct.Terminal); if (term is not null) Act(ref h, term, s, k, "ab", false); else Gap(ref h);
            var restart = Of(RowAct.Restart); if (restart is not null) Act(ref h, restart, s, k, "ab", false); else Gap(ref h);
            var stop = Of(RowAct.Stop, RowAct.Start); if (stop is not null) Act(ref h, stop, s, k, "ab", false); else Gap(ref h);
        }
        RowMenu(ref h, s, k, c.Here, acts);
        h.Close(Tag.Div);
    }

    // ------------------------------------------------------------------ ports

    private static void PortLink(ref Html h, string host, PortMap p, bool arrow)
    {
        h.Open(Tag.A); h.Class("stk-port"); h.Set(Attr.Href, "http://" + host + ":" + N(p.HostPort)); h.NewTab();
        h.Text(arrow ? N(p.HostPort) + "→" + N(p.Port) : N(p.HostPort)); h.Close(Tag.A);
    }

    private static IReadOnlyList<PortMap> Published(StackLine s) =>
        [.. ContainerCells.Published([.. (s.Kids ?? []).SelectMany(k => k.Row.Ports ?? [])]).DistinctBy(p => p.HostPort)];

    private static void Ports(ref Html h, StackLine s, StackKid? k, string host)
    {
        h.Open(Tag.Div); h.Class("stk-ports");
        var ports = k is null ? Published(s) : ContainerCells.Published(k.Row.Ports);
        if (ports.Count == 0) { h.Open(Tag.Span); h.Class("stk-none"); h.Text("–"); h.Close(Tag.Span); }
        foreach (var p in ports.Take(2)) PortLink(ref h, host, p, k is not null);
        if (ports.Count > 2) { h.Open(Tag.Span); h.Class("stk-extra"); h.Text("+" + N(ports.Count - 2)); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }

    /// <summary>The ports in the phone's second line: <c>:3000 :8080</c>.</summary>
    private static void PortsLine(ref Html h, StackLine s, StackKid? k)
    {
        var ports = k is null ? Published(s) : ContainerCells.Published(k.Row.Ports);
        foreach (var p in ports.Take(3)) { h.Text(" · "); h.Text(k is null ? ":" + N(p.HostPort) : N(p.HostPort) + "→" + N(p.Port)); }
    }

    // ------------------------------------------------------------------ rows

    private static string Image(StackKid k) => Display.ShortImage(k.Row.Image) is var s && s.LastIndexOf('/') is var i ? s[(i + 1)..] : "–";

    /// <summary>The header of the columns (a wide screen only).</summary>
    public static void Head(ref Html h)
    {
        h.Open(Tag.Div); h.Class("stk-head"); h.Set(Attr.Role, "row");
        string[] cols = ["col.name", "sk.col.image", "sk.col.status", "sk.col.health", "sk.col.uptime", "col.cpu", "sk.col.mem", "sk.col.net", "sk.col.ports", "sk.col.actions"];
        string[] cls = ["c-name", "c-img", "c-state", "c-health", "c-up num", "c-cpu num", "c-mem num", "c-net num", "c-ports", "c-act"];
        for (var i = 0; i < cols.Length; i++) { h.Open(Tag.Span); h.Class(cls[i]); h.Set(Attr.Role, "columnheader"); h.T(cols[i]); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }

    public static void GroupHead(ref Html h, StackGroup g)
    {
        h.Open(Tag.Div); h.Class("stk-grp"); h.Set(Attr.Role, "row");
        if (g.Label is { } l) TagLabel(ref h, l);
        h.Open(Tag.Span); h.Class("n"); h.Number(g.Lines.Count); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    /// <summary>A stack: its row and, when it is open, its containers and the foot line. The whole block is <c>.stk-s</c>, so a script can open and close it.</summary>
    public static void Stack(ref Html h, StackLine s, ListCtx c, bool open)
    {
        var e = new StackEntry(s);
        h.Open(Tag.Div); h.Class("stk-s"); if (open) h.Class("open"); h.Set(DataName, s.Name);
        h.Open(Tag.Div); h.Class("stk-row"); h.Class("s"); if (s.Running == 0) h.Class("stopped"); h.Set(Attr.Role, "row"); h.Set(DataId, StackCells.LiveId(e)); h.Set(AriaExpanded, open ? "true" : "false"); h.Set(DataFold, c.FoldHref(s.Name));
        h.Open(Tag.A); h.Class("stk-chev"); h.Set(Attr.Href, c.FoldHref(s.Name)); h.AttrT(Attr.AriaLabel, "stacks.fold"); Icn(ref h, "right"); h.Close(Tag.A);
        h.Open(Tag.Div); h.Class("c-name"); h.Set(Attr.Role, "cell");
        h.Open(Tag.A); h.Class("stk-nm"); h.Set(Attr.Href, "/stacks/" + Esc(s.Name)); if (s.Name == StackMath.Apps) h.T("stack.apps"); else h.Text(s.Name); h.Close(Tag.A);
        TagsOf(ref h, s);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-img"); h.Set(Attr.Role, "cell"); h.Plural("sk.services", s.Total); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-state"); h.Set(Attr.Role, "cell"); Live(ref h, "state", e); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-health"); h.Set(Attr.Role, "cell"); Live(ref h, "ready", e); h.Text(" "); h.Open(Tag.Span); h.Class("mut"); h.T("sk.ready"); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-up"); h.Class("num"); h.Set(Attr.Role, "cell"); Live(ref h, "runtime", e); h.Close(Tag.Div);
        Cpu(ref h, e);
        h.Open(Tag.Div); h.Class("c-mem"); h.Class("num"); h.Set(Attr.Role, "cell"); Live(ref h, "ram", e); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-net"); h.Class("num"); h.Set(Attr.Role, "cell"); Live(ref h, "net", e); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-ports"); h.Set(Attr.Role, "cell"); Ports(ref h, s, null, c.Host); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-act"); h.Set(Attr.Role, "cell"); Icons(ref h, s, null, c); h.Close(Tag.Div);
        // the second line of a phone's card: "3/3 · CPU · RAM · :ports", with the state in words in front where the stack does not simply run
        h.Open(Tag.Div); h.Class("c-line"); h.Set(Attr.AriaHidden, "true");
        Trouble(ref h, e); Live(ref h, "ready", e); h.Text(" · "); Live(ref h, "cpu", e); h.Text(" · "); Live(ref h, "ram", e);
        if (s.Tag.Kind == "ok") PortsLine(ref h, s, null);       // the state word takes the ports' place: the line stays one line
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("stk-kids"); h.Set(DataKids, "/parts/stacks-list/" + Esc(s.Name) + "?h=" + Uri.EscapeDataString(c.Here));
        if (open) Kids(ref h, s, c);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Cpu(ref Html h, StackEntry e)
    {
        var cpu = e.Kid is { } k ? (k.Load is null ? 0 : k.Cpu) : (e.Stack.Running == 0 ? 0 : e.Stack.Cpu);
        h.Open(Tag.Div); h.Class("c-cpu"); h.Class("num"); h.Set(Attr.Role, "cell");
        Live(ref h, "cpu", e, "v"); h.Open(Tag.I); h.Class("stk-bar"); h.Class("w" + N(StackRules.Bar(cpu))); h.Set(DataLive, "bar"); h.Close(Tag.I);
        h.Close(Tag.Div);
    }

    /// <summary>The containers of an open stack under its row, in the same columns, with the phone's row of actions first and the foot line last.</summary>
    public static void Kids(ref Html h, StackLine s, ListCtx c, bool strip = true)
    {
        // a stack's own overview has the stack's actions in its head, so it leaves the phone's strip out
        if (strip)
        {
            h.Open(Tag.Div); h.Class("stk-pacts");
            foreach (var a in StackRules.StackActions(s, c.CanWrite).Where(a => a.Act is RowAct.Restart or RowAct.Stop or RowAct.Start or RowAct.Update or RowAct.Compose or RowAct.Logs))
                if (a.Act == RowAct.Restart && s.Running == 0) continue; else Act(ref h, a, s, null, "stk-pa", true, null, c.Here);
            h.Close(Tag.Div);
        }
        foreach (var k in s.Kids ?? []) Kid(ref h, s, k, c);
        Foot(ref h, s, c);
    }

    private static void Kid(ref Html h, StackLine s, StackKid k, ListCtx c)
    {
        var e = new StackEntry(s, k);
        h.Open(Tag.Div); h.Class("stk-row"); h.Class("k"); h.Set(Attr.Role, "row"); h.Set(DataId, StackCells.LiveId(e));
        h.Open(Tag.Div); h.Class("c-name"); h.Set(Attr.Role, "cell");
        h.Open(Tag.A); h.Class("stk-nm"); h.Set(Attr.Href, "/containers/" + Esc(k.Row.Name) + ContainerBodies.FromStack); h.Text(k.Row.Name); h.Close(Tag.A);
        h.Open(Tag.Span); h.Class("mono"); h.Class("mut"); h.Class("kimg"); h.Set(Attr.Title, k.Row.Image ?? ""); h.Text(Image(k)); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-img"); h.Class("mono"); h.Set(Attr.Role, "cell"); h.Set(Attr.Title, k.Row.Image ?? ""); h.Text(Image(k)); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-state"); h.Set(Attr.Role, "cell"); Live(ref h, "state", e); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-health"); h.Set(Attr.Role, "cell"); Live(ref h, "health", e); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-up"); h.Class("num"); h.Set(Attr.Role, "cell"); Live(ref h, "runtime", e); h.Close(Tag.Div);
        Cpu(ref h, e);
        h.Open(Tag.Div); h.Class("c-mem"); h.Class("num"); h.Set(Attr.Role, "cell"); Live(ref h, "ram", e); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-net"); h.Class("num"); h.Set(Attr.Role, "cell"); Live(ref h, "net", e); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-ports"); h.Set(Attr.Role, "cell"); Ports(ref h, s, k, c.Host); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-act"); h.Set(Attr.Role, "cell"); Icons(ref h, s, k, c); h.Close(Tag.Div);
        // a phone's card: two number lines
        h.Open(Tag.Div); h.Class("c-line"); h.Set(Attr.AriaHidden, "true");
        Trouble(ref h, e); Live(ref h, "cpu", e); h.Text(" · "); Live(ref h, "ram", e); h.Text(" · "); Live(ref h, "net", e);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("c-line"); h.Class("l3"); h.Set(Attr.AriaHidden, "true");
        Live(ref h, "runtime", e); h.Text(" · "); Live(ref h, "healthw", e); PortsLine(ref h, s, k);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    /// <summary>The foot line of an open stack: what it is made of (version, volumes, network) and the ways on (its page's tabs, the logs of all containers).</summary>
    private static void Foot(ref Html h, StackLine s, ListCtx c)
    {
        var n = Esc(s.Name);
        h.Open(Tag.Div); h.Class("stk-foot"); h.Set(Attr.Role, "row");
        h.Open(Tag.Span); h.Class("stk-ff");
        if (s.Foot is { Version: { } v }) { h.Open(Tag.Span); h.Class("mut"); h.T("sk.foot.version"); h.Close(Tag.Span); h.Text(" " + N(v)); }
        else if (s.Name != StackMath.Apps) { h.T("stack.not_adopted"); }
        if (s.Foot is { Volumes: > 0 } f) { h.Open(Tag.Span); h.Class("sep"); h.Text("·"); h.Close(Tag.Span); h.Open(Tag.Span); h.Class("mut"); h.T("sk.foot.volumes"); h.Close(Tag.Span); h.Text(" " + N(f.Volumes)); if (f.VolumeBytes > 0) { h.Text(" · "); h.Text(Fmt.Bytes(ref h, f.VolumeBytes)); } }
        if (s.Name != StackMath.Apps) { h.Open(Tag.Span); h.Class("sep"); h.Text("·"); h.Close(Tag.Span); h.Open(Tag.Span); h.Class("mut"); h.T("sk.foot.net"); h.Close(Tag.Span); h.Text(" " + s.Name + "_default"); }
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("links");
        if (s.Name != StackMath.Apps && c.CanWrite && s.Adopted)
        {
            h.Open(Tag.A); h.Set(Attr.Href, "/stacks/" + n + "/edit"); h.T("sk.act.compose"); h.Close(Tag.A);
            h.Open(Tag.A); h.Set(Attr.Href, "/stacks/" + n + "/edit?tab=env"); h.T("sk.act.env"); h.Close(Tag.A);
        }
        if (s.Name != StackMath.Apps) { h.Open(Tag.A); h.Set(Attr.Href, "/stacks/" + n + "?tab=versions"); h.T("sk.act.versions"); h.Close(Tag.A); }
        if (StackRules.LogNames(s).Count > 0) { h.Open(Tag.A); h.Set(Attr.Href, Target(RowAct.Logs, ActMode.Link, s, null).Url); h.T("sk.act.logs_all"); h.Close(Tag.A); }
        h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    // ------------------------------------------------------------------ the page of one stack

    /// <summary>
    /// The head of a stack's page (owner's decision of 11 Dec 2026): its name with its tags and state, the actions that fit it (the buttons are the confirmation), the link to its containers on the list, and the four tabs Compose, Env, Versions, History.
    /// The same head stands on the editor's page, so the tabs are one page to a person.
    /// </summary>
    private static void TabLink(ref Html h, string tab, string key, string href, string name) { h.Open(Tag.A); h.Set(Attr.Href, href); if (tab == name) { h.Class("on"); h.Set(Attr.AriaCurrent, "page"); } h.T(key); h.Close(Tag.A); }

    /// <summary>One action of a stack's page bar: what it is, the component the base gets, whether it is a destructive one, and where it leads (a post names its field).</summary>
    public sealed record PageAct(RowAct Act, IComponent Comp, bool Danger, string Url, (string Name, string Value)? Field);

    /// <summary>The main actions of a stack's page: they stand as keys of the pill, with icon and name, and come first so that base drops the last keys first when the room is short.</summary>
    private static bool IsMain(RowAct a) => a is RowAct.Logs or RowAct.Restart or RowAct.Stop or RowAct.Start or RowAct.Update;

    private static bool IsDestructive(RowAct a) => a is RowAct.Down or RowAct.Uninstall or RowAct.UninstallData or RowAct.Forget;

    /// <summary>The actions of a stack's page, the main four first (Logs, Restart, Stop or Start, Update), then the other plain ones (Pull, Adopt, TakeIn, Exceptions: InMenu, so base keeps them behind the dots with their names), the destructive ones last, each in the order of <see cref="StackRules.StackActions"/>.</summary>
    public static IReadOnlyList<PageAct> PageActionList(StackLine? l, bool canWrite)
    {
        if (l is null) return [];
        const string formId = "stack-acts";
        var n = Esc(l.Name);
        List<PageAct> acts = [];
        var all = StackRules.StackActions(l, canWrite).Where(a => a.Act is not (RowAct.Compose or RowAct.Env or RowAct.Versions) && a.Mode != ActMode.Disabled).ToList();
        foreach (var a in all.Where(a => IsMain(a.Act)).Concat(all.Where(a => !IsMain(a.Act) && !IsDestructive(a.Act))).Concat(all.Where(a => IsDestructive(a.Act))))
        {
            var look = LookOf(a.Act);
            var danger = IsDestructive(a.Act);
            var kind = danger ? ButtonKind.QuietDanger : ButtonKind.Quiet;
            var inMenu = !IsMain(a.Act) && !danger;   // the rare ones stand behind the dots, with their names (decision 856)
            var (url, fields) = Target(a.Act, a.Mode, l, null);
            if (fields is null) { acts.Add(new(a.Act, new LinkButton(url, look.Label, kind) { IconName = look.Icon, InMenu = inMenu }, danger, url, null)); continue; }
            var (name, value) = fields[0];
            acts.Add(new(a.Act, new Button(look.Label, kind) { FormId = formId, IconName = look.Icon, InMenu = inMenu, Name = name, Value = value, FormAction = url == "/stacks/" + n ? null : url }, danger, url, (name, value)));
        }
        return acts;
    }

    /// <summary>
    /// The actions of a stack's page (the same set as the "..." sheet of the list, without Compose, Env and Versions, which are this page's tabs) as ONE bar of the page: the base turns it into the top bar (decision 748, UI-25, UI-30).
    /// None is primary. The main four (Logs, Restart, Stop or Start, Update) stand first, so the dock shows them as keys with icon and name; the destructive ones (Down, Uninstall, Uninstall with data, Forget) are
    /// <see cref="ButtonKind.QuietDanger"/>, which base keeps behind "..." from the start; the others keep their order after the main four and are keys that the dock moves behind "..." when the room is short (decision 199).
    /// On a phone all stand behind "...". A link is a LinkButton; a post is a Button that names the one small form after the bar (it carries the token); the button is the confirmation.
    /// An action that is not possible is left out (a button of the bar cannot be greyed; the list's menu says why).
    /// </summary>
    public static IComponent[] PageActions(StackLine? l, bool canWrite)
    {
        var acts = PageActionList(l, canWrite);
        if (acts.Count == 0) return [];
        return [new ActionBar(null, null, [.. acts.Select(a => a.Comp)]), new Form("/stacks/" + Esc(l!.Name)) { Id = "stack-acts", Layout = "" }];
    }

    public static void Header(ref Html h, string name, StackLine? line, bool canWrite, string tab)
    {
        var n = Esc(name);
        var here = "/stacks/" + n;
        h.Open(Tag.Div); h.Class("stk-ph");
        h.Open(Tag.Div); h.Class("stk-pt");
        h.Open(Tag.A); h.Class("btn"); h.Class("quiet"); h.Class("icon-only"); h.Set(Attr.Href, "/stacks"); h.AttrT(Attr.AriaLabel, "common.back"); h.AttrT(Attr.Title, "common.back"); Icn(ref h, "left"); h.Close(Tag.A);
        if (line is { } s)
        {
            var e = new StackEntry(s);
            h.Open(Tag.H1); h.Class("stk-h1"); if (name == StackMath.Apps) h.T("stack.apps"); else h.Text(name); h.Close(Tag.H1);
            TagsOf(ref h, s);
            var state = StackCells.Cell(ref h, "state", e);
            h.Open(Tag.Span); h.Class("st"); h.Class(StateClass(state.State ?? "hidden")); h.Text(state.Text); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("mut"); h.Text(StackRules.Ready(s)); h.Text(" "); h.T("sk.ready"); h.Close(Tag.Span);
        }
        else { h.Open(Tag.H1); h.Class("stk-h1"); h.Text(name); h.Close(Tag.H1); }
        h.Close(Tag.Div);
        h.Open(Tag.Nav); h.Class("stk-tabs"); h.AttrT(Attr.AriaLabel, "stack.tabs");
        TabLink(ref h, tab, "sk.tab.overview", here, "overview");
        if (canWrite) { TabLink(ref h, tab, "sk.tab.compose", here + "/edit", "compose"); TabLink(ref h, tab, "sk.tab.env", here + "/edit?tab=env", "env"); }
        TabLink(ref h, tab, "sk.tab.versions", here + "?tab=versions", "versions");
        TabLink(ref h, tab, "sk.tab.history", here + "?tab=history", "history");
        h.Close(Tag.Nav);
        h.Close(Tag.Div);
    }

    /// <summary>
    /// A stack's overview (owner's C11): what runs (the containers in the list's own columns, with their row actions and live values), then its facts. The same markup as an open row of the list.
    /// </summary>
    public static void Overview(ref Html h, StackLine s, ListCtx c)
    {
        h.Use("p/StacksList.js");
        h.Open(Tag.Div); h.Class("stk-card");
        h.Open(Tag.Div); h.Class("stk"); h.Set(Attr.Role, "table"); h.AttrT(Attr.AriaLabel, "stacks.label"); h.Set(DataStream, LiveNames.StreamStackCells);
        Head(ref h);
        h.Open(Tag.Div); h.Class("stk-s"); h.Class("open"); h.Set(DataName, s.Name);
        h.Open(Tag.Div); h.Class("stk-kids"); Kids(ref h, s, c, false); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("stk-ov-facts"); Facts(ref h, s, null, new StackEntry(s)); h.Close(Tag.Div);
    }

    // ------------------------------------------------------------------ the sheet

    /// <summary>The facts of a stack or a container: status, CPU and memory, network, ports, address. The sheet and a stack's overview show the same words.</summary>
    public static void Facts(ref Html h, StackLine s, StackKid? k, StackEntry e)
    {
        h.Open(Tag.Dl); h.Class("stk-facts");
        var stateWord = k is null ? StackCells.Words(ref h, "state", e) + " " + StackCells.Words(ref h, "ready", e) : StackCells.Words(ref h, "state", e) + (StackCells.Words(ref h, "runtime", e) is { } up && up != "–" ? " " + up : "") + " · " + StackCells.Words(ref h, "healthw", e);
        var ports = k is null ? Published(s) : ContainerCells.Published(k.Row.Ports);
        FactRow(ref h, "sk.fact.status", stateWord);
        FactRow(ref h, "sk.fact.cpu_mem", StackCells.Words(ref h, "cpu", e) + " · " + StackCells.Words(ref h, "ramfull", e));
        FactRow(ref h, "sk.fact.net", StackCells.Words(ref h, "netfull", e));
        FactRow(ref h, "sk.fact.ports", ports.Count == 0 ? "–" : string.Join(", ", ports.Select(p => k is null ? N(p.HostPort) : N(p.HostPort) + "→" + N(p.Port))));
        if (k is null && s.Address is { Length: > 0 } host)
        {
            // the stored address is a link to the app (decision 175)
            h.Open(Tag.Div); h.Open(Tag.Dt); h.T("sk.fact.address"); h.Close(Tag.Dt); h.Open(Tag.Dd);
            h.Open(Tag.A); h.Set(Attr.Href, "https://" + host); h.Set(Attr.Rel, "noopener noreferrer"); h.Text(host); h.Close(Tag.A);
            h.Close(Tag.Dd); h.Close(Tag.Div);
        }
        else FactRow(ref h, "sk.fact.address", k is null ? "–" : k.Row.Ip ?? "–");
        h.Close(Tag.Dl);
    }


    private static void FactRow(ref Html h, string key, string value) { h.Open(Tag.Div); h.Open(Tag.Dt); h.T(key); h.Close(Tag.Dt); h.Open(Tag.Dd); h.Text(value); h.Close(Tag.Dd); h.Close(Tag.Div); }
}

/// <summary>A component written straight into the writer (the parts of this list are markup with classes of app.css; each is one small method above).</summary>
public sealed class Raw(RawWriter write) : IComponent
{
    public void Write(ref Html h) => write(ref h);
}

public delegate void RawWriter(ref Html h);

/// <summary>The whole list: the header of the columns, then the groups (one without a label when nothing is grouped) with their stacks. The stream is the one of <see cref="StackCells"/>.</summary>
public sealed class StacksListView(IReadOnlyList<StackGroup> groups, ListCtx ctx, IReadOnlySet<string> open) : IComponent
{
    private static readonly Attr DataStream = Attr.UrlOf("data-stream");

    public void Write(ref Html h)
    {
        h.Use("p/StacksList.js");
        h.Open(Tag.Div); h.Class("stk-card");
        h.Open(Tag.Div); h.Class("stk"); h.Set(Attr.Role, "table"); h.AttrT(Attr.AriaLabel, "stacks.label"); h.Set(DataStream, LiveNames.StreamStackCells);
        StacksMarkup.Head(ref h);
        foreach (var g in groups)
        {
            if (g.Label is not null) StacksMarkup.GroupHead(ref h, g);
            foreach (var s in g.Lines) StacksMarkup.Stack(ref h, s, ctx, open.Contains(s.Name));
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>The containers of one open stack and its foot line: the part a script fetches when a stack is opened, and what the list writes for a stack that the address names.</summary>
public sealed class KidsView(StackLine s, ListCtx ctx) : IComponent
{
    public void Write(ref Html h) => StacksMarkup.Kids(ref h, s, ctx);
}

/// <summary>The part of an open stack: <c>/parts/stacks-list/{name}?h=&lt;address of the list&gt;</c>.</summary>
[Part("/parts/stacks-list/{name}", "docker.read")]
public sealed class StackKidsPart(ReadOverview read) : Part
{
    private StackLine? _line;
    private ListCtx _ctx = null!;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new StackFilter());
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (result.Value.Stacks.FirstOrDefault(x => x.Name == c.Route("name")) is not { } line) { c.Fail(Base.Core.Error.NotFound()); return; }
        _line = line;
        _ctx = StacksPage.Ctx(c, StacksPage.SafeHere(c.Query("h")), new HashSet<string>());
    }

    public override IComponent Define() => new KidsView(_line!, _ctx);
}
