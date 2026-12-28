using Base.Service;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The words and acts of a stack that more than its list needs: its labels, the greyed key with its reason and the actions of its page.</summary>
public static class StacksMarkup
{
    private static readonly Attr AriaDisabled = Attr.Of("aria-disabled");

    /// <summary>Whose a stack is (Core, App, Foreign) and, when a newer version is known, Update: quiet badges of the base.</summary>
    public static void TagsOf(ref Html h, StackLine s)
    {
        foreach (var l in StackRules.LabelsOf(s))
        {
            h.Text(" "); h.Open(Tag.Span); StackTags.Badge(ref h, l == StackLabel.Update ? "warn" : "hidden"); h.T("sk.tag." + StackRules.TagWord(l)); h.Close(Tag.Span);
        }
    }

    private readonly record struct Look(string Label, string Icon);

    private static Look LookOf(RowAct a) => a switch
    {
        RowAct.Logs => new("sk.act.logs", Signs.Logs), RowAct.Terminal => new("container.tab_terminal", Signs.Terminal), RowAct.Restart => new("act.restart", Signs.Restart), RowAct.Stop => new("act.stop", Signs.Stop), RowAct.Start => new("act.start", Signs.Start),
        RowAct.Pause => new("act.pause", Signs.Pause), RowAct.Resume => new("act.unpause", Signs.Resume), RowAct.Update => new("sk.act.update", Signs.Update), RowAct.Down => new("sk.act.down", "down"), RowAct.Pull => new("act.pull", Signs.Pull), RowAct.Forget => new("sk.act.forget", Ic.Trash), RowAct.Compose => new("sk.act.settings", "sliders"),
        RowAct.Versions => new("sk.act.versions", "clock"), RowAct.Exceptions => new("sk.act.exceptions", "alert"), RowAct.Adopt => new("sk.act.adopt", "download"), RowAct.TakeIn => new("sk.act.take_in", "download"), RowAct.Uninstall => new("sk.act.uninstall", "x"), RowAct.UninstallData => new("sk.act.uninstall_data", Ic.Trash),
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
                RowAct.Compose => ("/stacks/" + n + "/settings", null),
                RowAct.Versions => ("/stacks/" + n + "?tab=versions", null),
                RowAct.Exceptions => ("/stacks/" + n + "/settings#exceptions", null),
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


    /// <summary>Where an action leads (a link), or what it posts (a form): the address and, for a post, its fields. Every address is one of the routes that exist.</summary>
    private static (string Url, (string, string)[]? Fields) Target(RowAct a, ActMode mode, StackLine s)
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
            RowAct.Compose => ("/stacks/" + n + "/settings", null),
            RowAct.Versions => ("/stacks/" + n + "?tab=versions", null),
            RowAct.Exceptions => ("/stacks/" + n + "/settings#exceptions", null),
            RowAct.Adopt => ("/adopt/" + n, null),
            RowAct.TakeIn => ("/stacks/" + n + "/take-over", null),
            RowAct.Uninstall => ("/stacks/" + n + "/uninstall", [("do", "uninstall")]),
            RowAct.UninstallData => ("/stacks/" + n + "/uninstall?data=1", null),
            _ => ("/stacks/" + n, null),
        };
    }

    /// <summary>A greyed button with its reason as the title, for a container's page and its fixed slots (the same look as the stacks list: shown, not possible, and why). <paramref name="slot"/> is the small icon of a table row, else a button with its words.</summary>
    public static void Off(ref Html h, ActionSlot a, bool slot)
    {
        var look = LookOf(a.Act);
        h.Open(Tag.Span); h.Class("btn"); if (slot) { h.Class("tbl"); h.Class("icon-only"); } h.Class("quiet"); h.Class("off");
        h.Set(Attr.Role, "button"); h.Set(AriaDisabled, "true"); h.AttrT(Attr.Title, a.Reason ?? look.Label); h.AttrT(Attr.AriaLabel, look.Label);
        Icon.Write(ref h, look.Icon); if (!slot) { h.Open(Tag.Span); h.T(look.Label); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }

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
        var all = StackRules.StackActions(l, canWrite).Where(a => a.Act is not (RowAct.Compose or RowAct.Versions) && a.Mode != ActMode.Disabled).ToList();
        foreach (var a in all.Where(a => IsMain(a.Act)).Concat(all.Where(a => !IsMain(a.Act) && !IsDestructive(a.Act))).Concat(all.Where(a => IsDestructive(a.Act))))
        {
            var look = LookOf(a.Act);
            var danger = IsDestructive(a.Act);
            var kind = danger ? ButtonKind.QuietDanger : ButtonKind.Quiet;
            var inMenu = !IsMain(a.Act) && !danger;   // the rare ones stand behind the dots, with their names (decision 856)
            var (url, fields) = Target(a.Act, a.Mode, l);
            if (fields is null) { acts.Add(new(a.Act, new LinkButton(url, look.Label, kind) { IconName = look.Icon, InMenu = inMenu }, danger, url, null)); continue; }
            var (name, value) = fields[0];
            acts.Add(new(a.Act, new Button(look.Label, kind) { FormId = formId, IconName = look.Icon, InMenu = inMenu, Name = name, Value = value, FormAction = url == "/stacks/" + n ? null : url }, danger, url, (name, value)));
        }
        return acts;
    }

    /// <summary>
    /// The actions of a stack's page (the same set as the "..." sheet of the list, without Settings and Versions, which are this page's tabs) as ONE bar of the page: the base turns it into the top bar (decision 748, UI-25, UI-30).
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
}

/// <summary>A component written straight into the writer.</summary>
public sealed class Raw(RawWriter write) : IComponent
{
    public void Write(ref Html h) => write(ref h);
}

public delegate void RawWriter(ref Html h);
