using HtmlTag = Base.Ui.Tag;

namespace Base.Ui;

/// <summary>Documents as cards with a whole page beside their facts (a list of documents that wait for an answer): one column on a phone, about 430 px a card on a laptop, about 620 px from 1600 px of window; the cards of one row are equally high. <c>new DocCards(cards)</c>. Works without script.</summary>
public sealed class DocCards(params DocCard[] cards) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use(DocCard.Css);
        h.Open(HtmlTag.Div); h.Class("doc-cards"u8);
        foreach (var card in cards) card.Write(ref h);
        h.Close(HtmlTag.Div);
    }
}

/// <summary>
/// One document in <see cref="DocCards"/>: its first page whole at the top of the card (a 210:297 box, about 82 px wide on a phone, 148 px on a laptop, 250 px from 1600 px; without a <see cref="Picture"/> or when it cannot be loaded the quiet card
/// with the file icon), beside it the title, one <see cref="Tag"/>, at most six <see cref="Facts"/> and a muted <see cref="Note"/>, and at the bottom at most three <see cref="Actions"/> in one row (on a phone across the whole card).
/// The picture and the title are links to <paramref name="href"/>; the card is not one big link, because it holds buttons. Title, fact values and note are data and written encoded.
/// </summary>
public sealed class DocCard(string href, string title) : IComponent
{
    internal const string Css = "c/DocCard.css";
    private readonly string _href = Base.Service.RequestChecks.IsLocalPath(href) ? href : throw new ArgumentException("A card leads to a path of this server.", nameof(href));
    private string? _picture;
    private (string NameKey, string Value)[] _facts = [];
    private IComponent[] _actions = [];

    /// <summary>The picture of the first page (a path of this server); null: the quiet card with the file icon.</summary>
    public string? Picture { get => _picture; init => _picture = DocTile.OwnPicture(value); }

    /// <summary>One badge by the title; null for none.</summary>
    public Badge? Tag { get; init; }

    /// <summary>At most six facts: the text key of the name and the value as plain text.</summary>
    public (string NameKey, string Value)[] Facts { get => _facts; init => _facts = value.Length <= 6 ? value : throw new ArgumentException("A document card has at most six facts.", nameof(Facts)); }

    /// <summary>One muted line, plain text (why the document could not be read); null for none.</summary>
    public string? Note { get; init; }

    /// <summary>At most three parts at the bottom of the card (a <see cref="PostButton"/>, a <see cref="LinkButton"/>).</summary>
    public IComponent[] Actions { get => _actions; init => _actions = value.Length <= 3 ? value : throw new ArgumentException("A document card has at most three actions.", nameof(Actions)); }

    public void Write(ref Html h)
    {
        h.Use(DocTile.Css);
        h.Use(Css);
        h.Open(HtmlTag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("doc-card"u8);
        // the picture is a second way to the same place: left out for the keys and a reader, which have the title
        h.Open(HtmlTag.A); h.Class("dc-pic"u8); h.Set(Attr.Href, _href); h.Set(Attr.Tabindex, "-1"); h.Set(Attr.AriaHidden, "true");
        h.Open(HtmlTag.BPage); h.Class("doc-pic"u8); DocTile.Page(ref h, _picture); h.Close(HtmlTag.BPage);
        h.Close(HtmlTag.A);
        h.Open(HtmlTag.Div); h.Class("dc-body"u8);
        h.Open(HtmlTag.Div); h.Class("dc-head"u8);
        h.Open(HtmlTag.A); h.Class("dc-t"u8); h.Set(Attr.Href, _href); h.Text(title); h.Close(HtmlTag.A);
        Tag?.Write(ref h);
        h.Close(HtmlTag.Div);
        if (_facts.Length > 0)
        {
            h.Open(HtmlTag.Dl); h.Class("facts"u8);
            foreach (var (name, value) in _facts)
            {
                h.Open(HtmlTag.Dt); h.T(name); h.Close(HtmlTag.Dt);
                h.Open(HtmlTag.Dd); h.Text(value); h.Close(HtmlTag.Dd);
            }
            h.Close(HtmlTag.Dl);
        }
        if (Note is { } note) { h.Open(HtmlTag.P); h.Class("dc-note"u8); h.Text(note); h.Close(HtmlTag.P); }
        h.Close(HtmlTag.Div);
        if (_actions.Length > 0)
        {
            h.Open(HtmlTag.Div); h.Class("dc-acts"u8);
            foreach (var action in _actions) action.Write(ref h);
            h.Close(HtmlTag.Div);
        }
        h.Close(HtmlTag.Section);
    }
}
