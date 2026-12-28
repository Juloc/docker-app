using System.Globalization;

namespace Base.Ui;

/// <summary>
/// What the page's <see cref="ActionBar"/>s become in the frame (decision of 2026-12-14, "Ja, base für alle"): the top bar's actions, the same on every app and without a change in the app's code.
/// A page has ONE list of actions and only the way it is drawn differs by the width (decision 1091). The first primary action (a primary <see cref="LinkButton"/> or <see cref="Button"/>) is the ONE main action. From 900 px the list stands in the pill
/// (or, without a dock, in the page's head row); below 900 px the top bar holds the main action, keys for the others as far as its width holds them (decision 1101, CSS alone) and the "⋮" with the rest, in the same order and with the same words as the pill.
/// The "⋮" is a popover, so it opens without script (PAGE-01). The buttons of a bar that shows only on a change (<see cref="ActionBar.ShowOnChangeOf"/>, Save and Cancel) stand beside it as they are, hidden until the form
/// changed. While rows are chosen (<see cref="ActionBar.SelectionForm"/>) the bar turns into the selection bar: clear, "n selected", the actions as icons, the rest behind "⋮".
/// Nothing floats over the content on a phone. The frame writes this in the head (the page's own head on a computer in the menu frame, the top bar in the top bar frame).
/// </summary>
internal sealed class PageActions
{
    private readonly List<IComponent> _rest = [];
    private readonly List<IComponent> _change = [];
    private IComponent? _main, _head;
    private IComponent? _delete;      // the page's one delete key (decision 1015): from 900 px a red key of its own at the end, on a phone the last line of the "⋮"
    private string? _watched;
    private string? _textKey;
    private ActionBar? _selection;
    /// <summary>A bar of the page says <see cref="ActionPlace.Under"/>: the dock stands in the content, not floating over it.</summary>
    public bool Under { get; private set; }
    /// <summary>A bar says <see cref="ActionBar.IconsWhenNarrow"/>: the pill in the content may show signs alone.</summary>
    public bool Icons { get; private set; }
    private bool _signs;      // while such a pill is written

    private PageActions() { }

    /// <summary>The actions of the page's bars, or null when there are none.</summary>
    public static PageActions? Of(IReadOnlyList<ActionBar>? bars)
    {
        if (bars is null || bars.Count == 0) return null;
        var acts = new PageActions { _textKey = bars.Select(static b => b.TextKey).FirstOrDefault(static k => k is not null) };
        foreach (var bar in bars)
        {
            if (bar is { Pill: true, SelectionForm: not null } && acts._selection is null) acts._selection = bar;
            if (bar.Place == ActionPlace.Under) acts.Under = true;
            if (bar.IconsWhenNarrow) acts.Icons = true;
            var first = true;
            foreach (var a in bar.Actions)
            {
                if (bar.FirstIsHeadKey && first && acts._head is null) { acts._head = a; first = false; continue; }
                first = false;
                if (bar.ShowOnChangeOf is { } changing) { acts._watched = changing; acts._change.Add(a); }
                else if (acts._main is null && IsPrimary(a)) acts._main = a;
                else if (acts._delete is null && IsDelete(a)) acts._delete = a;
                else acts._rest.Add(a);
            }
        }
        return acts.Any ? acts : null;
    }

    /// <summary>A destructive action the app has not marked InMenu: the first one of a page is its delete key.</summary>
    private static bool IsDelete(IComponent a) => a is LinkButton { InMenu: false, Kind: ButtonKind.Danger or ButtonKind.QuietDanger } or Button { InMenu: false, Kind: ButtonKind.Danger or ButtonKind.QuietDanger }
        or PostButton { Kind: ButtonKind.Danger or ButtonKind.QuietDanger } or JobKey { Kind: ButtonKind.Danger or ButtonKind.QuietDanger };

    // the delete key with its word: red and filled whatever the app asked for; the stylesheet shows it only from 900 px (class bar-del)
    private void DeleteKey(ref Html h, IComponent a, string cls, string place)
    {
        switch (a)
        {
            case JobKey j: j.WriteBar(ref h, place, ButtonKind.Danger, cls); break;
            case LinkButton l: l.WriteSlot(ref h, false, cls, true, as_: ButtonKind.Danger); break;
            case Button b: b.WriteSlot(ref h, false, cls, true, as_: ButtonKind.Danger); break;
            case PostButton p: h.Open(Tag.Div); h.Class("bar-del-form"u8); p.Write(ref h, ButtonKind.Danger, false); h.Close(Tag.Div); break;
        }
    }

    // the same action as the last line of a menu, with a gap before it; where the key stands the line is hidden
    private void DeleteLine(ref Html h, IComponent a, string place)
    {
        h.Open(Tag.Div); h.Class("del-line"u8);
        WriteMenu(ref h, [a], place, label: false);
        h.Close(Tag.Div);
    }

    /// <summary>A button or link that is not destructive and not marked <c>InMenu</c> (a rare action): the dock shows it as a key of its own.</summary>
    private static bool IsInline(IComponent a) => a is PageKey or JobKey { Kind: not (ButtonKind.Danger or ButtonKind.QuietDanger) } or DaySelectButton { IconName: not null } or LinkButton { InMenu: false, Kind: not (ButtonKind.Danger or ButtonKind.QuietDanger) } or Button { InMenu: false, Kind: not (ButtonKind.Danger or ButtonKind.QuietDanger) };

    /// <summary>The order of the pill: the keys first, then what stands behind its "⋮" from the start (the destructive ones, the ones marked InMenu, what is no button).</summary>
    private IEnumerable<IComponent> InPillOrder => _rest.Where(IsInline).Concat(_rest.Where(a => !IsInline(a)));

    private static bool IsPrimary(IComponent a) => a is LinkButton { Kind: ButtonKind.Primary } or Button { Kind: ButtonKind.Primary } or JobKey { Kind: ButtonKind.Primary };

    // a job key in the bar (decision 1027): filled only as the main action, so there is at most one filled key; every place it is written is a copy of its own
    private void Job(ref Html h, JobKey k, string place, string classes) =>
        k.WriteBar(ref h, place, ReferenceEquals(k, _main) ? ButtonKind.Primary : k.Kind is ButtonKind.Danger or ButtonKind.QuietDanger ? k.Kind : ButtonKind.Tonal, classes);

    public bool Any => _main is not null || _head is not null || _change.Count > 0 || _rest.Count > 0 || _delete is not null || _selection is not null;
    /// <summary>Whether a phone's "⋮" has a line of these actions: every action but the main one and the buttons of a change.</summary>
    public bool HasRest => _head is not null || _rest.Count > 0 || _delete is not null;
    public bool HasSelection => _selection is { SelectionActions: not null };

    /// <summary>The bar of the page when it holds only the selection (a computer in the menu frame keeps the floating selection bar, which the page's head cannot carry while it has scrolled away).</summary>
    public ActionBar? SelectionBar => _selection;

    private void Slot(ref Html h, IComponent a, string cls, string place)
    {
        switch (a)
        {
            case JobKey j: Job(ref h, j, place, cls); break;
            case LinkButton l: l.WriteSlot(ref h, false, l.IconName is null ? cls + " no-icon" : _signs && l.IconOnly ? cls + " pill-icon" : cls, true, tip: _signs && l.IconName is not null); break;
            case Button b: b.WriteSlot(ref h, false, b.IconName is null ? cls + " no-icon" : _signs && b.IconOnly ? cls + " pill-icon" : cls, true, tip: _signs && b.IconName is not null); break;
            case DaySelectButton { IconName: not null } d: d.WriteSlot(ref h, false, cls, true); break;
            case PageKey k: k.WriteKey(ref h, cls); break;
            default: a.Write(ref h); break;
        }
    }

    private void IconOnly(ref Html h, IComponent a, string cls, string place)
    {
        switch (a)
        {
            case JobKey j: Job(ref h, j, place, cls + " jk-icon"); break;
            case LinkButton l when l.IconName is not null: l.WriteSlot(ref h, true, cls); break;
            case Button b when b.IconName is not null: b.WriteSlot(ref h, true, cls); break;
            case DaySelectButton { IconName: not null } d: d.WriteSlot(ref h, true, cls); break;
            default: a.Write(ref h); break;
        }
    }

    /// <summary>The main action (and the buttons of a change), then the "⋮" of the rest. <paramref name="menuId"/> is the id of that popover.</summary>
    public void WriteButtons(ref Html h, string menuId, string cls, bool dock = false, bool round = false)
    {
        if (_main is null && _head is null && _change.Count == 0 && _rest.Count == 0 && _delete is null) return;
        // the key's own classes: top-act (the size of a bar's key), dock-act in the dock, round where the head keeps the icon at every width
        var act = dock ? "top-act dock-act" : round ? "top-act round" : "top-act";
        h.Open(Tag.Div); h.Class(cls); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, _textKey ?? "bar.actions");
        if (_change.Count > 0)
        {
            h.Use("c/ActionPill.js");
            h.Open(Tag.Span); h.Class("top-change"u8);
            foreach (var a in _change) Slot(ref h, a, a is LinkButton { Kind: ButtonKind.Primary } or Button { Kind: ButtonKind.Primary } ? act + " top-main" : act, cls);
            h.Open(Tag.BChanged); h.Set(Attr.DataSelectForm, _watched!); h.Close(Tag.BChanged);
            h.Close(Tag.Span);
        }
        // the main action has its word on a computer everywhere, also in the menu frame's head, whose other keys are round icons (decision 1015)
        var mainAct = dock ? act : "top-act";
        if (_main is not null) Slot(ref h, _main, mainAct + " top-main", cls);
        if (_head is not null) { if (dock) Slot(ref h, _head, act, cls); else IconOnly(ref h, _head, act + " top-wide", cls); }       // a phone has it in the "⋮"; a computer has a key
        // the dock (owner, 20 Dec: "Why is Import in the dots? There is room."): the other actions stand as keys beside the main one; only the destructive ones, the ones marked InMenu (and what is no button) stay behind the "⋮" from the start,
        // and ActionPill.js moves the last keys into it when the room is short. Without script every key stays (the bar may wrap).
        if (dock) foreach (var a in _rest) if (IsInline(a)) Slot(ref h, a, act, cls);
        var menu = dock ? _rest.Where(a => !IsInline(a)).ToList() : InPillOrder.ToList();
        // the delete key is a line of this menu only where the key itself is not drawn (below 900 px; the dock is not drawn there at all)
        var lines = dock ? null : _delete;
        if (_rest.Count > 0 || _delete is not null)
        {
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("page-more-btn"u8); if (dock) h.Class("dock-act"u8); else if (menu.Count == 0) h.Class("del-only"u8); h.Set(Attr.Type, "button");
            if (dock && menu.Count == 0) h.Set(Attr.Hidden, "");
            h.Set(Attr.PopoverTarget, menuId); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "bar.more"); h.AttrT(Attr.Title, "bar.more");
            Icon.Write(ref h, Ic.More);
            h.Close(Tag.Button);
            h.Open(Tag.Div); h.Class("menu"u8); h.Class("act-menu"u8); h.Set(Attr.Id, menuId); h.Set(Attr.Popover, "");
            WriteMenu(ref h, menu, cls + "-more");
            if (lines is not null) DeleteLine(ref h, lines, cls + "-del");
            h.Close(Tag.Div);
        }
        if (_delete is not null) DeleteKey(ref h, _delete, dock ? "top-act dock-act bar-del" : "top-act bar-del", cls + "-key");
        h.Close(Tag.Div);
    }

    /// <summary>Whether the bars hold an action of their own (else the dock is only the selection bar).</summary>
    public bool HasActions => _main is not null || _head is not null || _change.Count > 0 || _rest.Count > 0 || _delete is not null;

    /// <summary>Whether the selection bar written after the page holds buttons of its own.</summary>
    public bool HasBulk => _selection is { SelectionForm: not null, SelectionActions.Count: > 0 };

    /// <summary>
    /// The dock of a wide screen (<c>BaseAppOptions.ActionsDock</c>): ONE floating bar at the bottom with the page's main action and "⋮" (<see cref="WriteButtons"/>), which the selection pill of the page's ActionBar replaces while rows are chosen
    /// (the script marks the bar <c>selecting</c>). Without actions of its own it is only the selection bar. Drawn from 900 px; a phone keeps the top bar.
    /// </summary>
    public void WriteDock(ref Html h, string menuId, bool under = false)
    {
        var acts = HasActions;
        h.Use("c/ActionPill.js");      // fits the dock: names beside the icons, or icons only when the names do not fit
        h.Open(Tag.Div); h.Class("action-bar"u8); h.Class("float-bar"u8); h.Class("action-pill"u8); h.Class("actions-dock"u8); if (under) h.Class("under"u8); if (!acts) h.Class("sel-only"u8);
        if (under && Icons) { h.Class("pill-icons"u8); h.Class(WordSteps[(WordsStep(ref h) - StepFirst) / StepSize]); }
        h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, _textKey ?? "bar.actions");
        _signs = under && Icons;
        WriteButtons(ref h, menuId, "dock-acts", dock: true);
        _signs = false;
        _selection?.WriteSelection(ref h);
        h.Close(Tag.Div);
    }

    // the widths of the pill's keys in px (Button.css: 68 for the sign and the paddings of a key, then its letters), a little generous so the words never overflow into the "⋮" where signs would have fitted; PillIcons.css has one rule per step
    private const int KeySign = 50, KeyRoom = 68, Letter = 8, KeyGap = 4, PillEdges = 18, StepFirst = 320, StepSize = 40, StepLast = 1600;
    private static readonly string[] WordSteps = [.. Enumerable.Range(0, (StepLast - StepFirst) / StepSize + 1).Select(i => "pn-" + (StepFirst + i * StepSize).ToString(CultureInfo.InvariantCulture))];

    /// <summary>The column width, rounded up to a step, from which on every key of the pill has its word.</summary>
    private int WordsStep(ref Html h)
    {
        var need = PillEdges;
        var keys = new List<IComponent>(_change);
        if (_main is not null) keys.Add(_main);
        if (_head is not null) keys.Add(_head);
        foreach (var a in _rest) if (IsInline(a)) keys.Add(a);
        foreach (var a in keys)
            need += KeyGap + a switch
            {
                LinkButton { IconName: not null, IconOnly: true } or Button { IconName: not null, IconOnly: true } => KeySign,
                LinkButton l => KeyRoom + h.Plain(l.LabelKey).Length * Letter,
                Button b => KeyRoom + h.Plain(b.LabelKey).Length * Letter,
                _ => KeyRoom * 2,
            };
        if (_rest.Any(a => !IsInline(a))) need += KeyGap + KeySign;
        if (_delete is LinkButton or Button) need += KeyGap + KeyRoom + 10 + h.Plain(_delete is LinkButton d ? d.LabelKey : ((Button)_delete).LabelKey).Length * Letter;
        else if (_delete is not null) need += KeyGap + KeyRoom * 3;
        return Math.Clamp((need + StepSize - 1) / StepSize * StepSize, StepFirst, StepLast);
    }

    // every action of the phone's "⋮" in its order (the delete key apart): the head's key, then the others in the order of the pill
    private List<IComponent> Rest => _head is null ? InPillOrder.ToList() : [_head, .. InPillOrder];

    /// <summary>An action that may stand as an icon key of its own in a phone's bar (decision 1101): it has an icon, is not red and is not one the app put behind the "⋮" (<c>InMenu</c>).</summary>
    private static bool CanBeKey(IComponent a) => IsInline(a) && a is LinkButton { IconName: not null } or Button { IconName: not null } or DaySelectButton { IconName: not null } or JobKey;

    /// <summary>The actions a phone's bar may show as keys, in the order of the pill.</summary>
    public List<IComponent> PhoneCandidates() => Rest.FindAll(CanBeKey);

    /// <summary>Whether the phone's "⋮" keeps a line when <paramref name="keys"/> of the candidates are keys at most: the delete action, or an action that is never one.</summary>
    public bool HasFixedLines(int keys) => _delete is not null || Rest.Count > keys;

    /// <summary>The places the main action and the buttons of a change take in a phone's bar: one for a round key, more for a worded one.</summary>
    public int PhoneSlots(ref Html h)
    {
        var slots = 0;
        foreach (var a in _change) slots += Slots(ref h, a);
        if (_main is not null) slots += Slots(ref h, _main);
        return slots;
    }

    private static int Slots(ref Html h, IComponent a) => a switch
    {
        LinkButton { IconName: null } l => Math.Clamp((h.Plain(l.LabelKey).Length * 9 + 36 + 43) / 44, 2, 4),
        Button { IconName: null } b => Math.Clamp((h.Plain(b.LabelKey).Length * 9 + 36 + 43) / 44, 2, 4),
        _ => 1,
    };

    /// <summary>One action as a key of the phone's bar: a round icon key named for a screen reader and as a tooltip; the accent is the main action's alone.</summary>
    public void WritePhoneKey(ref Html h, IComponent a, string cls)
    {
        cls = "top-act round " + cls;
        switch (a)
        {
            case LinkButton l: l.WriteSlot(ref h, true, cls, as_: ButtonKind.Quiet); break;
            case Button b: b.WriteSlot(ref h, true, cls, as_: ButtonKind.Quiet); break;
            default: IconOnly(ref h, a, cls, "top-keys"); break;
        }
    }

    /// <summary>Every action but the main one, as the lines of the phone's "⋮": the head's key, then the others in the order of the pill (the delete key is written last, <see cref="WriteDelete"/>).
    /// <paramref name="classes"/> names the lines that the bar may show as keys instead, <paramref name="label"/> the heading when all of them may.</summary>
    public void WriteRest(ref Html h, IReadOnlyDictionary<IComponent, string>? classes = null, string? label = null) => WriteMenu(ref h, Rest, "lines", classes: classes, labelClass: label);

    /// <summary>The delete action as the very last line of the phone's "⋮", after the page's own lines (decision 1015).</summary>
    public void WriteDelete(ref Html h) { if (_delete is not null) DeleteLine(ref h, _delete, "lines-del"); }

    private void WriteMenu(ref Html h, List<IComponent> items, string place, bool label = true, IReadOnlyDictionary<IComponent, string>? classes = null, string? labelClass = null)
    {
        if (items.Count == 0) return;
        if (label && _textKey is not null) { h.Open(Tag.Div); h.Class("menu-label"u8); if (labelClass is not null) h.Class(labelClass); h.T(_textKey); h.Close(Tag.Div); }
        // a button of the menu is a line of the menu (the existing menu item), not a button in a list
        foreach (var a in items)
        {
            var cls = classes?.GetValueOrDefault(a);
            switch (a)
            {
                case JobKey j: Job(ref h, j, place, cls ?? ""); break;
                case LinkButton l: l.WriteSlot(ref h, false, cls, menu: true); break;
                case Button b: b.WriteSlot(ref h, false, cls, menu: true); break;
                case PostButton p: p.WriteAsMenuItem(ref h); break;
                case DaySelectButton { IconName: not null } d: d.WriteSlot(ref h, false, cls, menu: true); break;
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
        // the delete key stands apart (decision 1015): from 900 px a red key with its word at the end, below that the last line of the "⋮"
        IComponent? delete = null;
        var others = new List<IComponent>(actions.Count);
        foreach (var a in actions) if (delete is null && IsDelete(a)) delete = a; else others.Add(a);
        var direct = actions.Count <= 3 ? others.Count : 2;
        direct = Math.Min(direct, others.Count);
        for (var i = 0; i < direct; i++) IconOnly(ref h, others[i], "top-act bare", "sel");
        if (others.Count > direct || delete is not null)
        {
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("page-more-btn"u8); if (others.Count == direct) h.Class("del-only"u8); h.Set(Attr.Type, "button");
            h.Set(Attr.PopoverTarget, menuId); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "bar.more"); h.AttrT(Attr.Title, "bar.more");
            Icon.Write(ref h, Ic.More);
            h.Close(Tag.Button);
            h.Open(Tag.Div); h.Class("menu"u8); h.Class("act-menu"u8); h.Set(Attr.Id, menuId); h.Set(Attr.Popover, "");
            for (var i = direct; i < others.Count; i++)
                switch (others[i])
                {
                    case LinkButton l: l.WriteSlot(ref h, false, null, menu: true); break;
                    case Button b: b.WriteSlot(ref h, false, null, menu: true); break;
                    case PostButton p: p.WriteAsMenuItem(ref h); break;
                    default: others[i].Write(ref h); break;
                }
            if (delete is not null) DeleteLine(ref h, delete, "sel-del");
            h.Close(Tag.Div);
        }
        if (delete is not null) DeleteKey(ref h, delete, "top-act bar-del", "sel-key");
        h.Close(Tag.BPillSel);
    }
}
