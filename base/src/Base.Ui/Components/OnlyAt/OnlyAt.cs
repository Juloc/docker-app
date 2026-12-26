namespace Base.Ui;

/// <summary>
/// Shows its content only on a wide screen (from 900 px, where the shell has its side menu); on a phone it is not displayed and not in the accessibility tree (decision 948). No script. It is written into the page either way, so it is for
/// small things (a strip of numbers, a button), not for whole tables. The other way round: <see cref="OnlyPhone"/>.
/// </summary>
public sealed class OnlyWide(IComponent content) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/OnlyAt.css");
        h.Open(Tag.Div); h.Class("only-wide"u8); content.Write(ref h); h.Close(Tag.Div);
    }
}

/// <summary>Shows its content only on a phone (below 900 px, the shell's phone form); on a wide screen it is not displayed and not in the accessibility tree (decision 948). As <see cref="OnlyWide"/>: written into the page either way, so for small things.</summary>
public sealed class OnlyPhone(IComponent content) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/OnlyAt.css");
        h.Open(Tag.Div); h.Class("only-phone"u8); content.Write(ref h); h.Close(Tag.Div);
    }
}
