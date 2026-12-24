namespace Base.Ui;

/// <summary>One person of a work: the name, what they did ("Director", a role in quotes, words of the page) and an optional picture (else the initials).</summary>
public sealed record MediaCredit(string Name, string Role, string? Image = null, string? Href = null);

/// <summary>The people of a work (cast, author, director) as quiet cells that fill the width: a round picture or the initials, the name, under it what they did. One cell is a link when it has an address. No plate of its own: it stands in a card.</summary>
public sealed class MediaCredits(params MediaCredit[] people) : IComponent
{
    public void Write(ref Html h)
    {
        if (people.Length == 0) return;
        h.Use("c/MediaDetails.css");
        h.Open(Tag.Ul); h.Class("media-credits"u8);
        foreach (var p in people)
        {
            h.Open(Tag.Li);
            var link = p.Href is not null;
            h.Open(link ? Tag.A : Tag.Div); h.Class("media-credit"u8); if (link) h.Set(Attr.Href, p.Href!);
            new Avatar(p.Name) { Image = p.Image, Label = "" }.Write(ref h);
            h.Open(Tag.Span); h.Open(Tag.Strong); h.Text(p.Name); h.Close(Tag.Strong); h.Open(Tag.Span); h.Text(p.Role); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Close(link ? Tag.A : Tag.Div);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }
}
