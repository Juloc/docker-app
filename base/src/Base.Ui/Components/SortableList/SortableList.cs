namespace Base.Ui;

/// <summary>One row of a <see cref="SortableList"/>: the key it is saved by, its words (a text key or a text of the data), a second line, and whether it is shown.</summary>
public readonly record struct SortItem(string Key, string? TextKey, bool Shown, string? Text = null, string? SubKey = null, string? SubText = null);

/// <summary>
/// A list the person puts in order and switches on and off (the sections of a start page, the columns of a table). It is rows of a <see cref="RowList"/>'s look inside a form the PAGE makes: every row posts its key under
/// <c>orderName</c> (in the order it stands), its switch posts the key under <c>shownName</c> when it is on, and its two buttons "up" and "down" are submit buttons that post <c>key:up</c> or <c>key:down</c> under
/// <c>moveName</c>. So it works WITHOUT script (PAGE-01): a move is a post, the page reads it with <see cref="Read"/>, saves or shows the list again in the new order, and the page's own save button posts the rest. With script
/// <see cref="Result"/> is what the page shows again after a move (not what it saved earlier): it draws the list from <c>Result.Order</c> and <c>Result.Shown</c>, so a pressed move and the switches the person had already set are kept.
/// A hidden default button stands before the move buttons, so Enter in a field of the form sends the form (the page's save), never a move.
/// With script (<c>SortableList.js</c>) the two buttons give way to a grip: a finger drags by the grip, a mouse by the whole row, the arrow keys on the grip move the row; the order stays in the form either way.
/// After every move that changed the order the element dispatches a bubbling <c>sorted</c> event, <c>detail { key, before }</c>: the row's <c>data-key</c> and the one of the row that now follows it (null at the end); a page that saves at once listens for it.
/// Two forms (decision 984, <see cref="PartForms.Sortable"/>): A (the default) every row a raised card with the grip in front, a hollow where the dragged one lands; B one set-in surface with numbered rows and the grip at the end, only the held row a coloured key.
/// </summary>
public sealed class SortableList(string orderName, string shownName, string moveName, string labelKey, params SortItem[] items) : IComponent
{
    private static readonly Attr DataKey = Attr.Data("key"), DataMoved = Attr.Data("moved"), DataDrop = Attr.Data("drop"), DataSwipes = Attr.Data("swipes");

    /// <summary>The form of this list: <see cref="PartForm.App"/> (the default) is what <see cref="Look.Forms"/> says.</summary>
    public PartForm Form { get; init; }

    /// <summary>What a posted form says: the keys in their new order, with a pressed move already applied, and the keys that are switched on.</summary>
    public readonly record struct Result(IReadOnlyList<string> Order, IReadOnlyList<string> Shown, bool Moved);

    /// <summary>
    /// Reads the post against the keys that were offered (a forged form cannot add a row): the order is the posted keys that are offered, once each, then any offered key that was not posted, in its offered place; a pressed
    /// move (<c>key:up</c>, <c>key:down</c>, <c>key:top</c>, <c>key:bottom</c>) is applied to it. <see cref="Result.Moved"/> says a move was pressed (the page shows the list again instead of saving).
    /// </summary>
    public static Result Read(FormData form, string orderName, string shownName, string moveName, IReadOnlyList<string> offered)
    {
        var order = new List<string>(offered.Count);
        foreach (var key in form.GetAll(orderName)) if (offered.Contains(key) && !order.Contains(key)) order.Add(key);
        foreach (var key in offered) if (!order.Contains(key)) order.Add(key);
        var moved = false;
        var move = form.Get(moveName);
        var colon = move.LastIndexOf(':');
        if (colon > 0 && Move(order, move[..colon], move[(colon + 1)..])) moved = true;
        var shown = order.Where(k => form.GetAll(shownName).Contains(k)).ToList();
        return new Result(order, shown, moved);
    }

    /// <summary>Moves <paramref name="key"/> one place (<c>up</c>, <c>down</c>) or to an end (<c>top</c>, <c>bottom</c>); false when the key or the move is unknown or the row cannot go that way.</summary>
    public static bool Move(List<string> order, string key, string move)
    {
        var at = order.IndexOf(key);
        if (at < 0) return false;
        var to = move switch { "up" => at - 1, "down" => at + 1, "top" => 0, "bottom" => order.Count - 1, _ => -1 };
        if (to < 0 || to >= order.Count || to == at) return false;
        order.RemoveAt(at);
        order.Insert(to, key);
        return true;
    }

    public void Write(ref Html h)
    {
        h.Use("c/SortableList.js");
        var set = PartForms.Of(Form, h.Forms.Sortable) == PartForm.B;
        h.Open(Tag.BSortable); if (set) h.Class("f-b"u8); h.AttrT(DataMoved, "sort.moved"); if (set) h.AttrT(DataDrop, "sort.drop");
        // the first submit button of a form is what Enter sends: this one posts nothing, so it is the page's save and never a move
        h.Open(Tag.Button); h.Class("sr-only"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.Tabindex, "-1"); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Button);
        h.Open(Tag.Ol); h.Class("list"u8); h.Class("sortable"u8); h.AttrT(Attr.AriaLabel, labelKey);
        for (var i = 0; i < items.Length; i++)
        {
            ref readonly var it = ref items[i];
            h.Open(Tag.Li); h.Class("sort-row"u8); h.Set(DataKey, it.Key);
            h.Open(Tag.Div); h.Class("row"u8); h.Class("wrap"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, orderName); h.Set(Attr.Value, it.Key); h.Close(Tag.Input);
            if (set) { h.Open(Tag.Span); h.Class("sort-n"u8); h.Set(Attr.AriaHidden, "true"); h.Number(i + 1); h.Close(Tag.Span); }
            else WriteGrip(ref h, it);
            h.Open(Tag.Div); h.Class("g"u8);
            h.Open(Tag.Span); h.Class("rn"u8); PartWords.Put(ref h, it.TextKey, it.Text); h.Close(Tag.Span);
            if (PartWords.Has(it.SubKey, it.SubText)) { h.Open(Tag.Span); h.Class("rm"u8); PartWords.Put(ref h, it.SubKey, it.SubText); h.Close(Tag.Span); }
            h.Close(Tag.Div);
            h.Open(Tag.Label); h.Class("switch"u8); h.Class("reverse"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Role, "switch"); h.Set(Attr.NameOf, shownName); h.Set(Attr.Value, it.Key); if (it.Shown) h.Flag(Attr.Checked); h.Close(Tag.Input);
            h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("sr-only"u8); h.T("sort.shown"); h.Text(" "); PartWords.Put(ref h, it.TextKey, it.Text); h.Close(Tag.Span);
            h.Close(Tag.Label);
            if (set) WriteGrip(ref h, it);
            h.Open(Tag.Span); h.Class("row-end"u8);
            WriteMove(ref h, it, "up", i == 0);
            WriteMove(ref h, it, "down", i == items.Length - 1);
            h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Set(Attr.Role, "status"); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.Span);
        h.Close(Tag.BSortable);
    }

    // the grip is for script (without it the style leaves it out and the two buttons stand); its name says which row it moves
    private static void WriteGrip(ref Html h, in SortItem it)
    {
        h.Open(Tag.Button); h.Class("sort-grip"u8); h.Set(Attr.Type, "button"); h.Flag(DataSwipes);
        Icon.Write(ref h, Ic.Grip);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T("sort.grip"); h.Text(" "); PartWords.Put(ref h, it.TextKey, it.Text); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }

    private void WriteMove(ref Html h, in SortItem it, string move, bool atEnd)
    {
        var up = move == "up";
        var label = "sort.down";
        if (up) label = "sort.up";
        new Button(label, ButtonKind.Quiet) { IconName = Ic.Down, IconOnly = true, Name = moveName, Value = it.Key + ":" + move, NoValidate = true, Disabled = atEnd }.WriteSlot(ref h, true, up ? "sort-up sm" : "sort-down sm");
    }
}
