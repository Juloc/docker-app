namespace Base.Ui;

/// <summary>
/// A learning card (lifted from Kata's learn page, shaped by the approved screen of School Notes): the front in a card; below it, when there is a <see cref="Back"/>, a dashed cut and the back once it is
/// <see cref="Revealed"/>; then the <see cref="Rate"/> form. It works without script (PAGE-01): the page decides what is shown, and until the back is revealed the card offers a link (<see cref="RevealHref"/>, a GET
/// to the same page with a flag the page reads) with the text <c>learncard.reveal</c>. A card without a back (a question to type an answer to, whose page shows the answer itself) shows the rating form at once when there is one.
/// </summary>
/// <param name="front">The front: the question, a word, a picture.</param>
public sealed class LearnCard(IComponent front) : IComponent
{
    /// <summary>The back, shown after the reveal. Null: the card has no back to hide.</summary>
    public IComponent? Back { get; init; }

    /// <summary>The page says the back is shown. False with a back: the front and the reveal link only.</summary>
    public bool Revealed { get; init; }

    /// <summary>Where the reveal link leads (a page of this server, with the flag the page reads, such as <c>/learn?show=1</c>). Needed for a card whose back is not yet revealed.</summary>
    public string? RevealHref { get; init; }

    /// <summary>The rating form, written under the card once the back is revealed (at once for a card without a back). Null for none.</summary>
    public RateButtons? Rate { get; init; }

    public void Write(ref Html h)
    {
        if (Back is not null && !Revealed && RevealHref is null) throw new InvalidOperationException("A card with a hidden back needs RevealHref (the page's link that shows it).");
        h.Open(Tag.Div); h.Class("learn"u8); h.Class("stack"u8);
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("stack"u8); h.Class("learn-card"u8);
        h.Open(Tag.Div); h.Class("learn-front"u8); front.Write(ref h); h.Close(Tag.Div);
        if (Back is not null)
        {
            h.Open(Tag.Div); h.Class("learn-cut"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div);
            if (Revealed) { h.Open(Tag.Div); h.Class("learn-back"u8); Back.Write(ref h); h.Close(Tag.Div); }
            else new LinkButton(RevealHref!, "learncard.reveal", ButtonKind.Tonal).Write(ref h);
        }
        h.Close(Tag.Section);
        if (Rate is not null && (Back is null || Revealed)) Rate.Write(ref h);
        h.Close(Tag.Div);
    }
}
