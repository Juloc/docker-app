using Base.Core;

namespace Base.Ui;

/// <summary>
/// The head of an item: the line that says what it is. A round mark, the name, a line under it and, at the right, anything the item shows large (an amount, a field that is edited in place). What stands right under the head
/// (<see cref="Under"/>) is the app's own component: a note, a field that edits one value.
/// </summary>
public sealed class ItemHead : IComponent
{
    /// <summary>The round mark at the start (a <see cref="Lead"/>, an <see cref="Avatar"/>); null for none.</summary>
    public IComponent? Lead { get; init; }

    /// <summary>The name, the first line: any component (a <see cref="Text"/> of the data, a translated key, a key with words). Needed; <see cref="NameText"/> is the short way for a text of the data.</summary>
    public IComponent? Name { get; init; }

    /// <summary>The name as a text of the data (encoded): the same as <c>Name = new Text(...)</c>.</summary>
    public string NameText { init => Name = new Text(value); }

    /// <summary>The line under the name: any component (translated pieces and data together); <see cref="SubText"/> is the short way for a text of the data.</summary>
    public IComponent? Sub { get; init; }

    /// <summary>The line under the name as a text of the data (encoded).</summary>
    public string SubText { init => Sub = new Text(value); }

    /// <summary>What stands at the right of the head, any component (an amount, a badge, an input).</summary>
    public IComponent? End { get; init; }

    /// <summary>What is written right after the head, before the facts: any component.</summary>
    public IComponent? Under { get; init; }

    /// <summary>One large figure (an amount, without a label) or up to three with labels, beside the name; on a narrow card they stand under it. With figures or <see cref="Tiles"/> the head is a card of its own with a 56 px tile.</summary>
    public IReadOnlyList<ItemFigure> Figures { get; init; } = [];

    /// <summary>Facts with an icon tile each, in a grid under the name.</summary>
    public IReadOnlyList<ItemTile> Tiles { get; init; } = [];

    public void Write(ref Html h)
    {
        if (Name is null) throw new InvalidOperationException("An item head needs its name (Name or NameText).");
        h.Open(Tag.Div); h.Class("item-head"u8);
        if (Figures.Count == 0 && Tiles.Count == 0) new Card(null, new RowList(new ListRow(Lead, Name, Sub, End is null ? [] : [End]))) { Flush = true }.Write(ref h);
        else { h.Use("c/ItemFigures.css"); h.Class("ih-rich"u8); new Card(null, new Rich(this)).Write(ref h); }
        h.Close(Tag.Div);
        Under?.Write(ref h);
    }

    private sealed class Rich(ItemHead head) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Div); h.Class("ih-top"u8);
            head.Lead?.Write(ref h);
            h.Open(Tag.Div); h.Class("ih-g"u8);
            h.Open(Tag.Div); h.Class("ih-name"u8); head.Name!.Write(ref h); h.Close(Tag.Div);
            if (head.Sub is not null) { h.Open(Tag.Div); h.Class("ih-sub"u8); head.Sub.Write(ref h); h.Close(Tag.Div); }
            h.Close(Tag.Div);
            head.End?.Write(ref h);
            ItemFigure.Write(ref h, head.Figures);
            h.Close(Tag.Div);
            ItemTile.Write(ref h, head.Tiles);
        }
    }
}

/// <summary>A large figure: its label (a text key; null for the one amount that needs none), its value, and what stands under it (a line, a badge).</summary>
public sealed record ItemFigure(string? LabelKey, IComponent Value)
{
    public IComponent? Sub { get; init; }

    internal static void Write(ref Html h, IReadOnlyList<ItemFigure> figures)
    {
        if (figures.Count == 0) return;
        if (figures.Count > 3) throw new ArgumentException("At most three large figures.", nameof(figures));
        h.Open(Tag.Ul); h.Class("ih-figs"u8); if (figures.Count == 1 && figures[0].LabelKey is null) h.Class("one"u8);
        foreach (var f in figures)
        {
            h.Open(Tag.Li);
            if (f.LabelKey is not null) { h.Open(Tag.Span); h.Class("ih-l"u8); h.T(f.LabelKey); h.Close(Tag.Span); }
            h.Open(Tag.B); f.Value.Write(ref h); h.Close(Tag.B);
            if (f.Sub is not null) { h.Open(Tag.Span); h.Class("ih-l"u8); f.Sub.Write(ref h); h.Close(Tag.Span); }
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }
}

/// <summary>One fact with an icon tile: the icon, the colour of a category (0 to 9; null for none), the label (a text key), the value; with <see cref="Href"/> the tile is a link.</summary>
public sealed record ItemTile(string Icon, string LabelKey, IComponent Value)
{
    public int? Cat { get; init; }
    public string? Href { get; init; }

    internal static void Write(ref Html h, IReadOnlyList<ItemTile> tiles)
    {
        if (tiles.Count == 0) return;
        h.Open(Tag.Ul); h.Class("ih-tiles"u8);
        foreach (var t in tiles)
        {
            h.Open(Tag.Li);
            var tag = t.Href is null ? Tag.Div : Tag.A;
            h.Open(tag); h.Class("ih-tile"u8); if (t.Href is not null) h.Set(Attr.Href, t.Href);
            h.Open(Tag.Span); h.Class("dot"u8); if (t.Cat is { } cat) { h.Class(PartWords.Category(cat)); h.Class("cat-soft"u8); } Base.Ui.Icon.Write(ref h, t.Icon); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ih-g"u8);
            h.Open(Tag.Span); h.Class("ih-l"u8); h.T(t.LabelKey); h.Close(Tag.Span);
            h.Open(Tag.B); t.Value.Write(ref h); h.Close(Tag.B);
            h.Close(Tag.Span);
            h.Close(tag);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }
}

/// <summary>One fact: its label (a text key) and its value, any component (a text, a <see cref="Badge"/>, a link). <see cref="Of"/> is the common case, a text of the data.</summary>
public sealed record ItemFact(string LabelKey, IComponent Value)
{
    public static ItemFact Of(string labelKey, string value) => new(labelKey, new Text(value));
}

/// <summary>
/// A card with a title that holds any component: a note, a list of lines, a table, the files of the item. The title is a text key (<paramref name="TitleKey"/>), or any component (<see cref="Title"/>: a key with words of the data, see
/// <see cref="Titled"/>); none for neither. With <see cref="Bare"/> the body is written as it is, with no card around it (a body that is a stack of cards of its own), and the title stands above it as in a card (<see cref="Plain"/>).
/// </summary>
public sealed record ItemSection(string? TitleKey, IComponent Body)
{
    /// <summary>The title as any component, in place of <see cref="TitleKey"/>.</summary>
    public IComponent? Title { get; init; }

    /// <summary>The body is written as it is, without the card.</summary>
    public bool Bare { get; init; }

    /// <summary>A card whose title is any component (<c>new Say("overview.of", ("name", name))</c>).</summary>
    public static ItemSection Titled(IComponent title, IComponent body) => new(null, body) { Title = title };

    /// <summary>A section with no card: the title (null for none) is written by the pattern like a card's, and the body as it is.</summary>
    public static ItemSection Plain(IComponent? title, IComponent body) => new(null, body) { Title = title, Bare = true };
}

/// <summary>
/// One action of the item's row. A link to a page or a dialog (<see cref="Link"/>, <see cref="Edit"/>) or a small form that posts (<see cref="Post"/>). The main step is the one of <see cref="ButtonKind.Primary"/>; the others are
/// outlined. Delete is not one of these: it is the spec's <see cref="ItemSpec.Delete"/>, always last.
/// </summary>
public sealed class ItemAction
{
    private readonly IComponent _part;

    private ItemAction(IComponent part) => _part = part;

    internal IComponent Part => _part;

    /// <summary>A link to a page of its own, or with <paramref name="dialog"/> to a dialog page that opens over this one with script.</summary>
    public static ItemAction Link(string href, string labelKey, string? icon = null, ButtonKind kind = ButtonKind.Outline, bool dialog = false) =>
        new(new LinkButton(href, labelKey, kind) { IconName = icon, Dialog = dialog });

    /// <summary>"Edit" of one field or of the whole item, in a dialog over the page: the app's dialog address (its <see cref="DialogCard"/> page).</summary>
    public static ItemAction Edit(string dialogHref, string labelKey = "common.edit") => Link(dialogHref, labelKey, Ic.Edit, ButtonKind.Outline, dialog: true);

    /// <summary>A button that posts a small form (mark done, take back); <paramref name="fields"/> travel with it (where to come back to).</summary>
    public static ItemAction Post(string action, string labelKey, string? icon = null, ButtonKind kind = ButtonKind.Outline, params (string Name, string Value)[] fields) =>
        new(new PostButton(action, labelKey) { Kind = kind, Mini = false, IconName = icon, Fields = fields });
}

/// <summary>Delete goes to a page that asks first (a <see cref="Confirm"/> page, CONFIRM-01); nothing is deleted from the item's page itself.</summary>
public sealed record ItemDelete(string ConfirmHref, string LabelKey = "common.delete");

/// <summary>
/// What an item page is, as the app gives it (decision 812, UI-22): the title and the way back, a head with its slots, the facts on top, sections (cards), and the actions in one row with delete at the right. Editing is a dialog by
/// default, so an action opens the app's dialog address.
/// </summary>
public sealed class ItemSpec
{
    /// <summary>The page's title as a text key, or <see cref="TitleText"/>. Exactly one of them.</summary>
    public string? TitleKey { get; init; }

    /// <summary>The page's title as a text of the data (the name of the item; encoded).</summary>
    public string? TitleText { get; init; }

    /// <summary>The way back, a path of this server (the list).</summary>
    public required string BackHref { get; init; }

    /// <summary>The place the person came from (<see cref="PageBody.Place"/>), after the page has checked it.</summary>
    public string? Place { get; init; }

    public ItemHead? Head { get; init; }

    public IReadOnlyList<ItemFact> Facts { get; init; } = [];

    /// <summary>The heading above the box of the facts (a text key, "Details"); null for none.</summary>
    public string? FactsTitleKey { get; init; }

    public IReadOnlyList<ItemSection> Sections { get; init; } = [];

    /// <summary>The actions in one row, in the order given: the secondary and the primary at the left.</summary>
    public IReadOnlyList<ItemAction> Actions { get; init; } = [];

    /// <summary>The way to delete, set apart at the right of the row; null for a person who may not.</summary>
    public ItemDelete? Delete { get; init; }

    /// <summary>Sets the title, the way back and the layout of the page and adds the item.</summary>
    public void Apply(PageBody page)
    {
        if ((TitleKey is null) == (TitleText is null)) throw new InvalidOperationException("An item page is given its title as a text key or as a text, exactly one of them.");
        if (TitleKey is not null) page.Title(TitleKey); else page.TitleOf(TitleText!);
        page.Back(BackHref).Layout("narrow stack");
        if (Head is { Name: null }) throw new InvalidOperationException("An item head needs its name (Name or NameText).");
        if (Head is null) page.KeepTitle();         // the title is the item's name: a phone keeps it in the page
        if (Place is not null) page.Place(Place);
        page.Add(new ItemBody(this));
    }
}

/// <summary>
/// The body of an item page (decision 812): the head, what stands under it, the facts in a card, the sections, the actions in one row with delete last. Written by <see cref="ItemPage{T}"/>; a part of its own so the catalogue and the tests
/// can write it.
/// </summary>
public sealed class ItemBody(ItemSpec spec) : IComponent
{
    /// <summary>The title of a section, the same <c>ct</c> heading whether the section has a card or not.</summary>
    private sealed class Heading(IComponent title) : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.H2); h.Class("ct"u8); title.Write(ref h); h.Close(Tag.H2); }
    }

    private sealed class Facts(IReadOnlyList<ItemFact> facts) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Dl); h.Class("facts"u8);
            foreach (var f in facts)
            {
                h.Open(Tag.Dt); h.T(f.LabelKey); h.Close(Tag.Dt);
                h.Open(Tag.Dd); f.Value.Write(ref h); h.Close(Tag.Dd);
            }
            h.Close(Tag.Dl);
        }
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("stack"u8); h.Class("item-body"u8);          // the page's own layout is a stack too; this keeps the body one block with the same spaces wherever it is written (the catalogue)
        spec.Head?.Write(ref h);
        // the boxes: the facts and the sections, a heading above each box, indented to the text inside it; a wide screen puts the facts and the sections side by side (ItemPage.css)
        if (spec.Facts.Count > 0 || spec.Sections.Count > 0)
        {
            h.Open(Tag.Div); h.Class("item-cols"u8);
            if (spec.Facts.Count > 0)
            {
                h.Open(Tag.Div); h.Class("item-box"u8);
                if (spec.FactsTitleKey is { } factsTitle) new Heading(new T(factsTitle)).Write(ref h);
                new Card(null, new Facts(spec.Facts)).Write(ref h);
                h.Close(Tag.Div);
            }
            if (spec.Sections.Count > 0)
            {
                h.Open(Tag.Div); h.Class("item-col"u8);
                foreach (var s in spec.Sections)
                {
                    var title = s.Title ?? (s.TitleKey is null ? null : new T(s.TitleKey));
                    h.Open(Tag.Div); h.Class("item-box"u8);
                    if (title is not null) new Heading(title).Write(ref h);
                    if (s.Bare) s.Body.Write(ref h); else new Card(null, s.Body).Write(ref h);
                    h.Close(Tag.Div);
                }
                h.Close(Tag.Div);
            }
            h.Close(Tag.Div);
        }
        if (spec.Actions.Count > 0 || spec.Delete is not null)
        {
            h.Open(Tag.Div); h.Class("cluster"u8); if (spec.Delete is not null) h.Class("actions-row"u8);
            foreach (var a in spec.Actions) a.Part.Write(ref h);
            if (spec.Delete is { } d) new LinkButton(d.ConfirmHref, d.LabelKey, ButtonKind.QuietDanger) { IconName = Ic.Trash, Dialog = true }.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The page pattern of one item (decision 812, UI-22): a base class that a page of an app derives from. The page reads the item in <see cref="Read"/> (the route, the services; <see cref="Page.Load"/> is that and nothing more unless the page
/// loads more, then it overrides <see cref="Load"/> and calls the base first) and gives <see cref="Spec"/>; the base writes the head, the facts, the sections and the row of actions. A base class for the same reason as <see cref="ListPage{T}"/>:
/// the title and the way back are the page's own.
/// </summary>
public abstract class ItemPage<T> : Page
{
    private T? _item;
    private bool _read;

    /// <summary>Reads the item of this request; an error (not found, not allowed) ends the request with it.</summary>
    protected abstract ValueTask<Result<T>> Read(PageContext c);

    /// <summary>What this item page is, for the item that was read.</summary>
    protected abstract ItemSpec Spec(T item);

    public override async ValueTask Load(PageContext c)
    {
        var result = await Read(c);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _item = result.Value;
        _read = true;
    }

    public sealed override void Define(PageBody page)
    {
        if (_read) Spec(_item!).Apply(page);
    }
}
