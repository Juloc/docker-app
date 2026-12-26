namespace Base.Ui;

/// <summary>
/// The page of one document: what is known about it and the document itself. From 900 px of window the facts stand at the left (320 px or more, 480 px from 1600 px) and the document at the right, staying in view while the facts
/// scroll, as high as the window lets it above the action pill. On a phone the document stands first (at most 62 % of the window's height), then the facts. It holds any two parts; a <see cref="DocView"/> scrolls its pages
/// inside that height. Every card of the facts carries its title inside its box, so the first one starts level with the document and the cards stand as close as elsewhere. <c>new DocBeside(facts, document)</c>. Works without script.
/// </summary>
public sealed class DocBeside(IComponent facts, IComponent document) : IComponent
{
    /// <summary>The waiting documents at the left of the facts, shown only from 1600 px (300 px wide, then the facts 520 px); null (the default): no list.</summary>
    public DocRail? Rail { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/DocBeside.css");
        h.Open(Tag.Div); h.Class("doc-beside"u8);
        // the list stands before both: where it is shown it is the left column, elsewhere it is not there at all (display: none)
        if (Rail is { } rail) { h.Class("has-rail"u8); rail.Write(ref h); }
        // the document is first in the markup: a phone, a reader and the keys meet it first; the wide layout puts it in the right column
        h.Open(Tag.Div); h.Class("doc-beside-doc"u8); document.Write(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("doc-beside-facts"u8); facts.Write(ref h); h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
