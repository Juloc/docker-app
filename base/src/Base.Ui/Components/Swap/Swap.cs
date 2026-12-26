namespace Base.Ui;

/// <summary>
/// Post in the background and swap named parts of the page (decision 731). A form that opts in (<see cref="Form.SwapParts"/>, <see cref="TickButton.SwapParts"/>) is wrapped in a <c>&lt;b-swap data-parts="a b"&gt;</c>; with script a submit posts the SAME body
/// (the session's token stays in it, SEC-04) in the background, follows the redirect, and puts each part the answer and the page both carry (<see cref="SwapPart"/>, <c>data-swap="name"</c>) in place of the old one, keeps the scroll place and the focus where it can, shows the
/// toast the answer carries as a full load would, takes over the counts of the menu and says the toast in a polite live region. On any fault, or an answer that is no page of this one, it falls back to the plain way: before the post is sent the form is submitted as it is,
/// after it the page the post led to is opened (never a second post). Without script the form posts normally and the page leads back (PAGE-01). This class holds the names and the markup; the script is <c>Swap.js</c>.
/// </summary>
public static class Swap
{
    /// <summary>The attribute that names a part of a page (<c>data-swap="today"</c>): written by the server, stable between two loads of the page.</summary>
    public static readonly Attr PartAttr = Attr.Data("swap");

    /// <summary>An optional key an app puts on a control (<c>data-swap-focus="item-7"</c>) so that <c>Swap.js</c> finds the same control again when a post moves its row elsewhere in the swapped part and keeps the focus on it.</summary>
    public static readonly Attr FocusAttr = Attr.Data("swap-focus");

    /// <summary>On a part that may go: when the answer is this page and no longer has the part (a title taken off the list the page shows), the part leaves the page too; without it such an answer loads the page again. The undo of the toast then loads the page.</summary>
    public static readonly Attr GoneAttr = Attr.Data("swap-gone");

    private static readonly Attr Parts = Attr.Data("parts");

    internal static readonly Attr DialogAttr = Attr.Data("swap-dialog");

    /// <summary>The most parts one form names.</summary>
    public const int MaxParts = 20;

    /// <summary>Whether a name may name a part: 1 to 40 characters of a-z, 0-9, dot, dash, underscore (the names of a <see cref="LiveRegion"/>).</summary>
    public static bool IsName(string value) => LiveRegion.IsName(value);

    /// <summary>Opens the element that makes the form beneath it post in the background; null or empty does nothing and returns false (the caller then writes no closing tag). Names must be valid and are written in the order given.</summary>
    internal static bool Open(ref Html h, IReadOnlyList<string>? names)
    {
        if (names is not { Count: > 0 }) return false;
        if (names.Count > MaxParts || names.Any(n => !IsName(n))) throw new ArgumentException("A part name is 1 to 40 characters of a-z, 0-9, dot, dash, underscore, and a form names at most " + MaxParts + ".", nameof(names));
        h.Use("c/Swap.js");
        h.Open(Tag.BSwap); h.Set(Parts, string.Join(' ', names.Distinct(StringComparer.Ordinal)));
        return true;
    }
}

/// <summary>
/// A named part of a page that a form of <see cref="Swap"/> may swap: a box without a look of its own (<c>display: contents</c>) with the name in <c>data-swap</c>. To name an element a page writes itself, put <see cref="Swap.PartAttr"/> on it. The name is the same on
/// every load of the page; a part the answer does not carry stays as it is.
/// </summary>
public sealed class SwapPart(string name, params IComponent[] children) : IComponent
{
    /// <summary>After a window over this page saved something (<c>DialogHost.js</c>), this part is put in place anew and the page is not loaded again (decision 1053). Mark every part a window may change; when the window leads to
    /// another page, or the page cannot be read, it loads as without this.</summary>
    public bool AfterDialog { get; init; }

    public void Write(ref Html h)
    {
        if (!Swap.IsName(name)) throw new ArgumentException("A part name is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(name));
        h.Open(Tag.Div); h.Class("swap-part"u8); h.Set(Swap.PartAttr, name); if (AfterDialog) { h.Use("c/Swap.js"); h.Flag(Swap.DialogAttr); }
        foreach (var c in children) c.Write(ref h);
        h.Close(Tag.Div);
    }
}
