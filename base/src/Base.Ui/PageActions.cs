using System.Globalization;

namespace Base.Ui;

/// <summary>
/// What the page's <see cref="ActionBar"/>s become in the frame (decision of 2026-12-14, "Ja, base für alle"): the top bar's actions, the same on every app and without a change in the app's code.
/// The first primary action (a primary <see cref="LinkButton"/> or <see cref="Button"/>) is the ONE main action: an icon on a phone, a button with its text on a computer. A phone's top bar shows as many of the other actions as fit
/// (decision 877: each with an icon, not destructive, not marked InMenu; the stylesheet chooses by the width, so nothing moves after load), the rest stands behind
/// a "⋮" (a popover, so it opens without script, PAGE-01). The buttons of a bar that shows only on a change (<see cref="ActionBar.ShowOnChangeOf"/>, Save and Cancel) stand beside it as they are, hidden until the form
/// changed. While rows are chosen (<see cref="ActionBar.SelectionForm"/>) the bar turns into the selection bar: clear, "n selected", the actions as icons, the rest behind "⋮".
/// Nothing floats over the content on a phone. The frame writes this in the head (the page's own head on a computer in the menu frame, the top bar in the top bar frame).
/// </summary>
internal sealed class PageActions
{
    private readonly List<IComponent> _rest = [];
    private readonly List<IComponent> _change = [];
    private IComponent? _main, _head;
    private string? _watched;
    private string? _textKey;
    private ActionBar? _selection;
    private readonly Dictionary<IComponent, string> _fit = new(ReferenceEqualityComparer.Instance);      // the actions that may leave the bar, with the class that says from which width on they stand in it

    private PageActions() { }

    /// <summary>The actions of the page's bars, or null when there are none.</summary>
    public static PageActions? Of(IReadOnlyList<ActionBar>? bars)
    {
        if (bars is null || bars.Count == 0) return null;
        var acts = new PageActions { _textKey = bars[0].TextKey };
        foreach (var bar in bars)
        {
            if (bar is { Pill: true, SelectionForm: not null } && acts._selection is null) acts._selection = bar;
            var first = true;
            foreach (var a in bar.Actions)
            {
                if (bar.FirstIsHeadKey && first && acts._head is null) { acts._head = a; first = false; continue; }
                first = false;
                if (bar.ShowOnChangeOf is { } changing) { acts._watched = changing; acts._change.Add(a); }
                else if (acts._main is null && IsPrimary(a)) acts._main = a;
                else acts._rest.Add(a);
            }
        }
        return acts.Any ? acts : null;
    }

    /// <summary>A button or link that is not destructive and not marked <c>InMenu</c> (a rare action): the dock shows it as a key of its own.</summary>
    private static bool IsInline(IComponent a) => a is PageKey or DaySelectButton { IconName: not null } or LinkButton { InMenu: false, Kind: not (ButtonKind.Danger or ButtonKind.QuietDanger) } or Button { InMenu: false, Kind: not (ButtonKind.Danger or ButtonKind.QuietDanger) };

    private static bool IsKey(IComponent a) => IsInline(a) && a is LinkButton { IconName: not null } or Button { IconName: not null } or DaySelectButton;

    /// <summary>The main action and the head's own key may leave the bar for the "⋮" (an icon is what a key is).</summary>
    private bool MainMoves => _main is LinkButton { IconName: not null } or Button { IconName: not null };
    private bool HeadMoves => _head is LinkButton { IconName: not null } or Button { IconName: not null };

    /// <summary>The keys that may leave the bar, in the order they keep their place: the main action, the head's key, the page's filters (<paramref name="filters"/>), then the further actions.</summary>
    public int Movable(int filters) => (MainMoves ? 1 : 0) + (HeadMoves ? 1 : 0) + filters + _rest.Count(IsKey);

    /// <summary>What stands behind the "⋮" whatever the width.</summary>
    public bool HasMenuOnly => _rest.Any(a => !IsKey(a));

    /// <summary>Gives every movable action its class (<see cref="BarFit"/>), before the bar is written; the filters take the places between the head's key and the further actions.</summary>
    public void Plan(BarFit fit, int filters)
    {
        var i = 0;
        if (MainMoves) { _fit[_main!] = fit.Main(); i++; }
        if (HeadMoves) _fit[_head!] = fit.Key(++i);
        i += filters;
        foreach (var a in _rest) if (IsKey(a)) _fit[a] = fit.Key(++i);
    }

    /// <summary>The main action and the head's key as lines of the "⋮", shown while their keys are not.</summary>
    public void WriteMovedFirst(ref Html h)
    {
        var moved = new List<IComponent>();
        if (MainMoves && _fit.ContainsKey(_main!)) moved.Add(_main!);
        if (HeadMoves && _fit.ContainsKey(_head!)) moved.Add(_head!);
        WriteMenu(ref h, moved, label: false);
    }

    private static bool IsPrimary(IComponent a) => a is LinkButton { Kind: ButtonKind.Primary } or Button { Kind: ButtonKind.Primary };

    /// <summary>The further actions that may stand in the bar as keys.</summary>
    public int Extras => _rest.Count(IsKey);

    public bool Any => _main is not null || _head is not null || _change.Count > 0 || _rest.Count > 0 || _selection is not null;
    public bool HasRest => _rest.Count > 0;
    public bool HasSelection => _selection is { SelectionActions: not null };

    /// <summary>The bar of the page when it holds only the selection (a computer in the menu frame keeps the floating selection bar, which the page's head cannot carry while it has scrolled away).</summary>
    public ActionBar? SelectionBar => _selection;

    private static void Slot(ref Html h, IComponent a, string cls)
    {
        switch (a)
        {
            case LinkButton l: l.WriteSlot(ref h, false, l.IconName is null ? cls + " no-icon" : cls, true); break;
            case Button b: b.WriteSlot(ref h, false, b.IconName is null ? cls + " no-icon" : cls, true); break;
            case DaySelectButton { IconName: not null } d: d.WriteSlot(ref h, false, cls, true); break;
            case PageKey k: k.WriteKey(ref h, cls); break;
            default: a.Write(ref h); break;
        }
    }

    private static void IconOnly(ref Html h, IComponent a, string cls)
    {
        switch (a)
        {
            case LinkButton l when l.IconName is not null: l.WriteSlot(ref h, true, cls); break;
            case Button b when b.IconName is not null: b.WriteSlot(ref h, true, cls); break;
            case DaySelectButton { IconName: not null } d: d.WriteSlot(ref h, true, cls); break;
            default: a.Write(ref h); break;
        }
    }

    /// <summary>The main action (and the buttons of a change), then the "⋮" of the rest. <paramref name="menuId"/> is the id of that popover.</summary>
    public void WriteButtons(ref Html h, string menuId, string cls, bool dock = false, bool round = false, BarFit? fit = null)
    {
        if (_main is null && _head is null && _change.Count == 0 && _rest.Count == 0) return;
        // the key's own classes: top-act (the size of a bar's key), dock-act in the dock, round where the head keeps the icon at every width
        var act = dock ? "top-act dock-act" : round ? "top-act round" : "top-act";
        h.Open(Tag.Div); h.Class(cls); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, _textKey ?? "bar.actions");
        if (_change.Count > 0)
        {
            h.Use("c/ActionPill.js");
            h.Open(Tag.Span); h.Class("top-change"u8);
            foreach (var a in _change) Slot(ref h, a, a is LinkButton { Kind: ButtonKind.Primary } or Button { Kind: ButtonKind.Primary } ? act + " top-main" : act);
            h.Open(Tag.BChanged); h.Set(Attr.DataSelectForm, _watched!); h.Close(Tag.BChanged);
            h.Close(Tag.Span);
        }
        if (_main is not null) Slot(ref h, _main, _fit.TryGetValue(_main, out var mc) ? act + " top-main top-key " + mc : act + " top-main");
        if (_head is not null) { if (dock) Slot(ref h, _head, act); else IconOnly(ref h, _head, _fit.TryGetValue(_head, out var hc) ? act + " top-key " + hc : act); }       // a phone: an icon in the bar; a computer: a key in the dock
        if (fit is not null)
            foreach (var a in _rest)
                if (_fit.TryGetValue(a, out var kw)) IconOnly(ref h, a, "top-act round top-x top-key " + kw);
        // the dock (owner, 20 Dec: "Why is Import in the dots? There is room."): the other actions stand as keys beside the main one; only the destructive ones, the ones marked InMenu (and what is no button) stay behind the "⋮" from the start,
        // and ActionPill.js moves the last keys into it when the room is short. Without script every key stays (the bar may wrap).
        if (dock) foreach (var a in _rest) if (IsInline(a)) Slot(ref h, a, act);
        var menu = dock ? _rest.Where(a => !IsInline(a)).ToList() : _rest;
        if (_rest.Count > 0)
        {
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("page-more-btn"u8); if (dock) h.Class("dock-act"u8); h.Set(Attr.Type, "button");
            if (dock && menu.Count == 0) h.Set(Attr.Hidden, "");
            h.Set(Attr.PopoverTarget, menuId); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "bar.more"); h.AttrT(Attr.Title, "bar.more");
            Icon.Write(ref h, Ic.More);
            h.Close(Tag.Button);
            h.Open(Tag.Div); h.Class("menu"u8); h.Class("act-menu"u8); h.Set(Attr.Id, menuId); h.Set(Attr.Popover, "");
            WriteMenu(ref h, menu);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    /// <summary>Whether the bars hold an action of their own (else the dock is only the selection bar).</summary>
    public bool HasActions => _main is not null || _head is not null || _change.Count > 0 || _rest.Count > 0;

    /// <summary>Whether the selection bar written after the page holds buttons of its own.</summary>
    public bool HasBulk => _selection is { SelectionForm: not null, SelectionActions.Count: > 0 };

    /// <summary>
    /// The dock of a wide screen (<c>BaseAppOptions.ActionsDock</c>): ONE floating bar at the bottom with the page's main action and "⋮" (<see cref="WriteButtons"/>), which the selection pill of the page's ActionBar replaces while rows are chosen
    /// (the script marks the bar <c>selecting</c>). Without actions of its own it is only the selection bar. Drawn from 900 px; a phone keeps the top bar.
    /// </summary>
    public void WriteDock(ref Html h, string menuId)
    {
        var acts = HasActions;
        h.Use("c/ActionPill.js");      // fits the dock: names beside the icons, or icons only when the names do not fit
        h.Open(Tag.Div); h.Class("action-bar"u8); h.Class("float-bar"u8); h.Class("action-pill"u8); h.Class("actions-dock"u8); if (!acts) h.Class("sel-only"u8);
        h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, _textKey ?? "bar.actions");
        WriteButtons(ref h, menuId, "dock-acts", dock: true);
        _selection?.WriteSelection(ref h);
        h.Close(Tag.Div);
    }

    /// <summary>The other actions, as the lines of a menu (the "⋮" of the phone's head holds them above the bell, the settings and the account).</summary>
    public void WriteRest(ref Html h) => WriteMenu(ref h, _rest);

    private void WriteMenu(ref Html h, List<IComponent> items, bool label = true)
    {
        if (items.Count == 0) return;
        if (label && _textKey is not null) { h.Open(Tag.Div); h.Class("menu-label"u8); h.T(_textKey); h.Close(Tag.Div); }
        // a button of the menu is a line of the menu (the existing menu item), not a button in a list
        foreach (var a in items)
        {
            var twin = _fit.TryGetValue(a, out var n) ? "fit-twin " + n : null;
            switch (a)
            {
                case LinkButton l: l.WriteSlot(ref h, false, twin, menu: true); break;
                case Button b: b.WriteSlot(ref h, false, twin, menu: true); break;
                case PostButton p: p.WriteAsMenuItem(ref h); break;
                case DaySelectButton { IconName: not null } d: d.WriteSlot(ref h, false, twin, menu: true); break;
                case PageKey k: k.WriteMenu(ref h); break;
                case PrintButton p: p.WriteAsMenuItem(ref h); break;
                default: a.Write(ref h); break;
            }
        }
    }

    /// <summary>The selection bar, written hidden: the script (<c>b-pillsel</c>) shows it while a check box of the form is ticked and the head hides what it holds. Up to three actions stand as icons, more: two and a "⋮".</summary>
    public void WriteSelection(ref Html h, string menuId)
    {
        if (_selection is not { SelectionActions: { } actions, SelectionForm: { } form }) return;
        h.Use("c/ActionPill.js");
        h.Open(Tag.BPillSel); h.Class("pill-sel"u8); h.Class("top-sel"u8); h.Set(Attr.Hidden, ""); h.Set(Attr.DataSelectForm, form);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("pill-sel-clear"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, "bar.clear"); h.AttrT(Attr.Title, "bar.clear");
        Icon.Write(ref h, Ic.X);
        h.Close(Tag.Button);
        h.Open(Tag.Span); h.Class("pill-sel-count"u8); h.Set(Attr.AriaLive, "polite");
        h.Open(Tag.B); h.Class("pill-sel-n"u8); h.Text("0"); h.Close(Tag.B);
        h.Open(Tag.Span); h.T("bar.selected"); h.Close(Tag.Span);
        h.Close(Tag.Span);
        var direct = actions.Count <= 3 ? actions.Count : 2;
        for (var i = 0; i < direct; i++) IconOnly(ref h, actions[i], "top-act bare");
        if (actions.Count > direct)
        {
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("page-more-btn"u8); h.Set(Attr.Type, "button");
            h.Set(Attr.PopoverTarget, menuId); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "bar.more"); h.AttrT(Attr.Title, "bar.more");
            Icon.Write(ref h, Ic.More);
            h.Close(Tag.Button);
            h.Open(Tag.Div); h.Class("menu"u8); h.Class("act-menu"u8); h.Set(Attr.Id, menuId); h.Set(Attr.Popover, "");
            for (var i = direct; i < actions.Count; i++)
                switch (actions[i])
                {
                    case LinkButton l: l.WriteSlot(ref h, false, null, menu: true); break;
                    case Button b: b.WriteSlot(ref h, false, null, menu: true); break;
                    case PostButton p: p.WriteAsMenuItem(ref h); break;
                    default: actions[i].Write(ref h); break;
                }
            h.Close(Tag.Div);
        }
        h.Close(Tag.BPillSel);
    }
}
