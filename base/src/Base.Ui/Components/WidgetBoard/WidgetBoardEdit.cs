using Base.Service;
using System.Globalization;

namespace Base.Ui;

/// <summary>A card that can be added to a board (<see cref="WidgetBoardEdit.Pool"/>): its id and its name.</summary>
public sealed record BoardOffer(string Id, string Name);

/// <summary>The two devices a board is arranged for. Posted and read as <c>pc</c> and <c>phone</c>.</summary>
public enum BoardDevice { Wide, Phone }

/// <summary>What a press on the board asks for (the field <c>do</c>).</summary>
public enum BoardDo { Order, Width, Remove, Add, Reset, Device }

/// <summary>
/// What a post of a <see cref="WidgetBoardEdit"/> asks: <see cref="Device"/> is the device arranged (for <see cref="BoardDo.Device"/> the one chosen), <see cref="Id"/> the card (width, remove), <see cref="Ids"/> the new order (order),
/// <see cref="Width"/> the new width (width), <see cref="Card"/> the offer to add (add). The page applies it to what it keeps and leads back; a card it does not have it ignores.
/// </summary>
public sealed record BoardChange(BoardDo Do, BoardDevice Device, string? Id, IReadOnlyList<string> Ids, int Width, string? Card)
{
    /// <summary>Reads the post of a board; null when it is none or a field is wrong (a forged form changes nothing).</summary>
    public static BoardChange? Read(FormData form)
    {
        BoardDo? what = form.Get("do") switch { "order" => BoardDo.Order, "width" => BoardDo.Width, "remove" => BoardDo.Remove, "add" => BoardDo.Add, "reset" => BoardDo.Reset, "device" => BoardDo.Device, _ => null };
        BoardDevice? device = form.Get("device") switch { "pc" => BoardDevice.Wide, "phone" => BoardDevice.Phone, _ => null };
        if (what is not { } todo || device is not { } d) return null;
        var id = form.Get("id");
        var card = form.Get("card");
        var ids = form.Get("ids").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(WidgetBoard.IsId).Distinct(StringComparer.Ordinal).Take(WidgetBoard.MaxCards).ToArray();
        var width = int.TryParse(form.Get("width"), NumberStyles.None, CultureInfo.InvariantCulture, out var w) ? w : 0;
        var good = todo switch
        {
            BoardDo.Order => ids.Length > 0,
            BoardDo.Width => WidgetBoard.IsId(id) && width >= 1 && width <= (d == BoardDevice.Phone ? 2 : 4),
            BoardDo.Remove => WidgetBoard.IsId(id),
            BoardDo.Add => WidgetBoard.IsId(card),
            _ => true,
        };
        return good ? new BoardChange(todo, d, WidgetBoard.IsId(id) ? id : null, ids, width, WidgetBoard.IsId(card) ? card : null) : null;
    }
}

/// <summary>
/// Arranging the cards of a start page on the page itself (decision 1066): a bar that stays (computer / phone, a hint, reset, done), every card of the chosen device in a dashed frame with its content out of reach, round keys to change, to
/// widen and to remove, and below what can be added. Every key is a form that posts to <paramref name="action"/> (read with <see cref="BoardChange.Read"/>), so it works without script; then a card has keys "back" and "forward" instead of dragging.
/// With script (<c>WidgetBoard.js</c>) a card is dragged with the mouse at once, with a finger after a short hold; the focused card moves with the arrows, + and - set its width, Delete removes it; a press posts in the background and swaps the
/// board alone. One board per page: its swapped part is <see cref="PartName"/>.
/// </summary>
public sealed class WidgetBoardEdit(string action, string doneHref, params BoardCard[] cards) : IComponent
{
    /// <summary>The name of the part of the page a press swaps.</summary>
    public const string PartName = "widget-board";

    private static readonly Attr DataDevice = Attr.Data("device"), DataId = Attr.Data("id"), DataForm = Attr.Data("form"), DataName = Attr.Data("name"), DataWidth = Attr.Data("width"),
        DataAuto = Attr.Data("auto"), DataMoved = Attr.Data("moved"), DataSized = Attr.Data("sized"), DataRemoved = Attr.Data("removed"), DataAdded = Attr.Data("added"), Inert = Attr.Of("inert");

    /// <summary>The device arranged; null: the person has not chosen, the computer is shown and with script a narrow screen switches to the phone.</summary>
    public BoardDevice? Device { get; init; }

    /// <summary>What can be added; an offer whose card is already on the device is left out.</summary>
    public IReadOnlyList<BoardOffer> Pool { get; init; } = [];

    /// <summary>Where the person makes a card of their own; null: no such key.</summary>
    public string? OwnHref { get; init; }

    public void Write(ref Html h)
    {
        WidgetBoard.Check(cards);
        if (!RequestChecks.IsLocalPath(action)) throw new ArgumentException("The address a board posts to is a path of this server.", nameof(action));
        h.Use("c/WidgetBoard.css");
        h.Use("c/WidgetBoard.js");
        var device = Device ?? BoardDevice.Wide;
        var phone = device == BoardDevice.Phone;
        var on = cards.Where(c => (phone ? c.Phone : c.Wide) is not null).OrderBy(c => (phone ? c.Phone : c.Wide)!.Value.Place).ToList();
        var wire = phone ? "phone" : "pc";

        Swap.Open(ref h, [PartName]);
        h.Open(Tag.BWidgetBoard);
        h.AttrT(DataMoved, "board.moved"); h.AttrT(DataSized, "board.sized"); h.AttrT(DataRemoved, "board.removed"); h.AttrT(DataAdded, "board.added");
        h.Open(Tag.Div); h.Class("swap-part"u8); h.Set(Swap.PartAttr, PartName);
        h.Open(Tag.Div); h.Class("wb-root"u8); h.Set(DataDevice, wire); if (Device is null) h.Flag(DataAuto);

        Bar(ref h, wire);

        h.Open(Tag.Div); h.Class("wb-board"u8); h.Class("wb-edit"u8); if (phone) h.Class("wb-as-phone"u8);
        for (var i = 0; i < on.Count; i++) CardBox(ref h, on, i, device, wire);
        h.Close(Tag.Div);

        PoolBox(ref h, on, wire);
        // the forms the script fills and sends: the order after a drag or an arrow key
        Hidden(ref h, "order", wire, ("do", "order"), ("ids", string.Join(' ', on.Select(c => c.Id))));
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.BWidgetBoard);
        h.Close(Tag.BSwap);
    }

    private void Bar(ref Html h, string wire)
    {
        h.Open(Tag.Div); h.Class("wb-bar"u8);
        Open(ref h, "device", "capsule wb-devices");
        Input(ref h, "do", "device");
        DeviceKey(ref h, "pc", "board.wide", wire);
        DeviceKey(ref h, "phone", "board.phone", wire);
        h.Close(Tag.Form);
        h.Open(Tag.Span); h.Class("wb-hint"u8); h.T("board.hint"); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("wb-acts"u8);
        Open(ref h, "reset", null);
        Input(ref h, "do", "reset"); Input(ref h, "device", wire);
        new Button("board.reset", ButtonKind.Neutral) { IconName = Ic.Refresh }.Write(ref h);
        h.Close(Tag.Form);
        new LinkButton(doneHref, "board.done", ButtonKind.Primary) { IconName = Ic.Check }.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void DeviceKey(ref Html h, string value, string key, string current)
    {
        h.Open(Tag.Button); h.Class("capsule-item"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, "device"); h.Set(Attr.Value, value);
        if (value == current) h.Set(Attr.AriaCurrent, "page");
        h.T(key); h.Close(Tag.Button);
    }

    private void CardBox(ref Html h, List<BoardCard> on, int i, BoardDevice device, string wire)
    {
        var c = on[i];
        var phone = device == BoardDevice.Phone;
        var width = (phone ? c.Phone : c.Wide)!.Value.Width;
        var max = phone ? 2 : 4;
        h.Open(Tag.Div); h.Class("wb-card"u8); WidgetBoard.WidthClass(ref h, 'w', width); WidgetBoard.WidthClass(ref h, 'n', Math.Min(width, 2));
        h.Set(DataId, c.Id); h.Set(DataName, c.Name); h.Set(DataWidth, width.ToString(CultureInfo.InvariantCulture));
        h.Set(Swap.FocusAttr, "card-" + c.Id); h.Set(Attr.Tabindex, "0"); h.Set(Attr.Role, "group"); h.Set(Attr.AriaLabel, c.Name);
        h.Open(Tag.Div); h.Class("wb-body"u8); h.Flag(Inert); c.Body?.Write(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("wb-name"u8); h.Text(c.Name); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("wb-tools"u8);
        Move(ref h, on, i, -1, wire);
        Move(ref h, on, i, 1, wire);
        if (c.EditHref is { } edit)
        {
            h.Open(Tag.A); h.Class("wb-key"u8); h.Set(Attr.Href, edit); Named(ref h, "board.edit", c.Name); Icon.Write(ref h, Ic.Edit); h.Close(Tag.A);
        }
        Open(ref h, "width", null, c.Id);
        Input(ref h, "do", "width"); Input(ref h, "device", wire); Input(ref h, "id", c.Id); Input(ref h, "width", (width % max + 1).ToString(CultureInfo.InvariantCulture));
        Key(ref h, "board.width", c, Ic.Arrows, "width-" + c.Id);
        h.Close(Tag.Form);
        Open(ref h, "remove", null, c.Id);
        Input(ref h, "do", "remove"); Input(ref h, "device", wire); Input(ref h, "id", c.Id);
        Key(ref h, "board.remove", c, Ic.X, "remove-" + c.Id);
        h.Close(Tag.Form);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    // without script: one place back or forward is a post of the whole new order
    private void Move(ref Html h, List<BoardCard> on, int i, int by, string wire)
    {
        var to = i + by;
        var ids = on.Select(c => c.Id).ToList();
        var off = to < 0 || to >= on.Count;
        if (!off) (ids[i], ids[to]) = (ids[to], ids[i]);
        Open(ref h, "move", "wb-move", on[i].Id);
        Input(ref h, "do", "order"); Input(ref h, "device", wire); Input(ref h, "ids", string.Join(' ', ids));
        if (by < 0) Key(ref h, "board.back", on[i], Ic.Left, "back-" + on[i].Id, off);
        else Key(ref h, "board.forward", on[i], Ic.Right, "forward-" + on[i].Id, off);
        h.Close(Tag.Form);
    }

    private static void Named(ref Html h, string key, string name)
    {
        h.AttrT(Attr.AriaLabel, key, ("name", name));
        h.AttrT(Attr.Title, key, ("name", name));
    }

    private static void Key(ref Html h, string key, BoardCard c, string icon, string focus, bool off = false)
    {
        h.Open(Tag.Button); h.Class("wb-key"u8); h.Set(Attr.Type, "submit"); h.Set(Swap.FocusAttr, focus); Named(ref h, key, c.Name); if (off) h.Flag(Attr.Disabled);
        Icon.Write(ref h, icon);
        h.Close(Tag.Button);
    }

    private void PoolBox(ref Html h, List<BoardCard> on, string wire)
    {
        var offers = Pool.Where(o => on.All(c => c.Id != o.Id)).ToList();
        if (offers.Count == 0 && OwnHref is null) return;
        h.Open(Tag.Div); h.Class("wb-pool"u8);
        h.Open(Tag.H2); h.Class("wb-pool-title"u8); h.T("board.add_title"); h.Close(Tag.H2);
        h.Open(Tag.Div); h.Class("wb-pool-in"u8);
        if (OwnHref is { } own) new LinkButton(own, "board.own", ButtonKind.Primary) { IconName = Ic.Plus }.Write(ref h);
        foreach (var o in offers)
        {
            if (!WidgetBoard.IsId(o.Id)) throw new ArgumentException("A card id is 1 to 64 letters, digits, dots, dashes or underscores.", nameof(Pool));
            Open(ref h, "add", null, o.Id, o.Name);
            Input(ref h, "do", "add"); Input(ref h, "device", wire); Input(ref h, "card", o.Id);
            new Button("board.offer", ButtonKind.Neutral) { IconName = Ic.Plus, Words = [("name", o.Name)] }.Write(ref h);
            h.Close(Tag.Form);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private void Hidden(ref Html h, string kind, string wire, params (string Name, string Value)[] fields)
    {
        Open(ref h, kind, "wb-hidden");
        foreach (var (name, value) in fields) Input(ref h, name, value);
        Input(ref h, "device", wire);
        h.Close(Tag.Form);
    }

    private void Open(ref Html h, string kind, string? css, string? id = null, string? name = null)
    {
        // not Form.Begin: that one writes the token inside the opened form, after which no attribute of the form itself can follow
        h.Open(Tag.Form); if (css is not null) h.Class(css);
        h.Set(Attr.Method, "post"); h.Set(Attr.Action, action);
        h.Set(DataForm, kind);
        if (id is not null) h.Set(DataId, id);
        if (name is not null) h.Set(DataName, name);
        if (h.FormToken is { } token) Input(ref h, RequestChecks.TokenField, token);
    }

    private static void Input(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); h.Close(Tag.Input);
    }
}
