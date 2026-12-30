namespace Base.Ui;

/// <summary>
/// A sign and the name of what it stands for inside a line of text (decision 1150): the account of a booking, the list of a task. The sign (an <see cref="Avatar"/>, drawn <see cref="AvatarSize.Inline"/>)
/// never stands alone at the end of a line. <see cref="Title"/> says to a mouse and a screen reader what the short name leaves out ("Example Bank …1234").
/// </summary>
public sealed class SignName(IComponent sign, string name) : IComponent
{
    public string? Title { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Avatar.css");
        h.Open(Tag.Span); h.Class("sign-name"u8); if (Title is { Length: > 0 }) h.Set(Attr.Title, Title);
        sign.Write(ref h);
        h.Open(Tag.Span); h.Text(name);
        if (Title is { Length: > 0 }) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(", " + Title); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        h.Close(Tag.Span);
    }
}
