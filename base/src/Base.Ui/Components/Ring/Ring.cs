namespace Base.Ui;

/// <summary>
/// A ring with a number inside (<c>ring()</c> of 0.x), for days left or a share: <c>new Ring(21, 30) { State = "warn" }</c>. <see cref="State"/> is empty (the accent), <c>ok</c>, <c>warn</c> or <c>danger</c>.
/// <see cref="Text"/> is what stands inside (default the value); the words for a screen reader are <see cref="Label"/>, default "21 of 30". Both have a text-key form for a page that cannot hold its words:
/// <see cref="TextKey"/> and <see cref="LabelKey"/> name a text of the person's language, in which <c>{value}</c> and <c>{max}</c> stand for the two numbers ("{value} days left"); a key wins over the plain text. The share is a class (<c>ring-p-70</c>, whole percent), because
/// a page may not write a style (SEC-02); the file of those classes is loaded with the part.
/// </summary>
public sealed class Ring(int value, int max) : IComponent
{
    private static readonly string[] Share = PartWords.Steps("dial-p");

    public string State { get; init; } = "";

    /// <summary>The form (decision 953): <c>App</c> (default) reads <see cref="Look.Forms"/>. A a set-in groove with a raised disc in the middle, B a slim open ring whose arc runs from light to full.</summary>
    public PartForm Form { get; init; } = PartForm.App;
    public string? Text { get; init; }
    public string? Label { get; init; }

    /// <summary>What stands inside, as a text key (<c>{value}</c> and <c>{max}</c> are filled in); wins over <see cref="Text"/>.</summary>
    public string? TextKey { get; init; }

    /// <summary>The words for a screen reader, as a text key (<c>{value}</c> and <c>{max}</c> are filled in); wins over <see cref="Label"/>.</summary>
    public string? LabelKey { get; init; }

    public void Write(ref Html h)
    {
        if (State is not ("" or "ok" or "warn" or "danger")) throw new ArgumentException("A ring has no state '" + State + "' (empty, ok, warn or danger).", nameof(State));
        h.Use("c/RingForm.css");
        var share = PartWords.Percent(value, max);
        var formB = PartForms.Of(Form, h.Forms.Ring) == PartForm.B;
        h.Open(Tag.Span); h.Class("dial"u8); if (State.Length > 0) h.Class(State); h.Class(Share[share]); if (formB) h.Class("f-b"u8);
        h.Set(Attr.Role, "img");
        if (LabelKey is not null) h.AttrT(Attr.AriaLabel, LabelKey, ("value", value), ("max", max));
        else if (Label is not null) h.Set(Attr.AriaLabel, Label); else h.AttrT(Attr.AriaLabel, "ring.of", ("value", value), ("max", max));
        h.Open(Tag.Svg); h.Set(Attr.Viewbox, "0 0 100 100");         // no aria-hidden: the span is one image (role img), what is in it is not read
        if (formB) Circle(ref h, "rg-trk", "44.5", 0);
        if (share > 0)
        {
            Circle(ref h, "rg-arc", formB ? "44.5" : "43", share);
            if (formB) Circle(ref h, "rg-light", "44.5", share);
        }
        h.Close(Tag.Svg);
        h.Open(Tag.Span); h.Class("dial-text"u8); h.Set(Attr.AriaHidden, "true");
        if (TextKey is not null) h.T(TextKey, ("value", value), ("max", max));
        else if (Text is not null) h.Text(Text); else h.Number(value);
        h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    private static readonly Attr CenterX = Attr.Of("cx"), CenterY = Attr.Of("cy"), Radius_ = Attr.Of("r"), PathLength = Attr.Of("pathlength"), DashArray = Attr.Of("stroke-dasharray");

    private static void Circle(ref Html h, string cls, string r, int share)
    {
        h.Open(Tag.Circle); h.Class(cls); h.Set(CenterX, "50"); h.Set(CenterY, "50"); h.Set(Radius_, r);
        if (share > 0) { h.Set(PathLength, "100"); h.Set(DashArray, PartWords.Number(share) + " " + PartWords.Number(100 - share)); }
        h.Close(Tag.Circle);
    }
}
