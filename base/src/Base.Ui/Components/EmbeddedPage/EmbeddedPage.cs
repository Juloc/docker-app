namespace Base.Ui;

/// <summary>
/// The frame of a page that another app shows inside a dialog (a pick or save window): no shell and no padding of the door around it, the body scrolls with the page, the foot stays at the bottom of the frame with its buttons at the
/// right, and the whole fills the height of the frame. A page adds it with <c>page.Door().Add(new EmbeddedPage(...))</c>; who may frame the page is the page's own affair (SEC-01).
/// </summary>
public sealed class EmbeddedPage(IReadOnlyList<IComponent> body, params IComponent[] foot) : IComponent
{
    /// <summary>The address the body and the foot post to as one form, with the session's token (SEC-04), so a button of the foot sends what the body holds; null: no form.</summary>
    public string? Post { get; init; }

    /// <summary>Attributes <c>data-*</c> for the page's script, by their name without <c>data-</c> (lower-case letters, digits, dashes); the values are encoded.</summary>
    public IReadOnlyDictionary<string, string>? Data { get; init; }

    /// <summary>The page's own script for this frame (<c>p/Name.js</c>); null for none.</summary>
    public string? Script { get; init; }

    public void Write(ref Html h)
    {
        if (Script is not null) h.Use(Script);
        h.Open(Tag.Div); h.Class("embed-page"u8);
        if (Data is not null) foreach (var (name, value) in Data) h.Set(Attr.Data(name), value);
        if (Post is not null) Form.Begin(ref h, Post, "embed-col");
        else { h.Open(Tag.Div); h.Class("embed-col"u8); }
        h.Open(Tag.Div); h.Class("embed-body"u8);
        // a failed post says why at the top of the body (FORM-02), as a Form does
        if (Post is not null && h.Posted?.ClaimNotice(null) is { } problem) Notice.Danger(new ProblemText(problem)).Write(ref h);
        foreach (var part in body) part.Write(ref h);
        h.Close(Tag.Div);
        if (foot.Length > 0)
        {
            h.Open(Tag.Div); h.Class("embed-foot"u8);
            foreach (var part in foot) part.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Post is null ? Tag.Div : Tag.Form);
        h.Close(Tag.Div);
    }
}
