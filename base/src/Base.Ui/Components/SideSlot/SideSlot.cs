namespace Base.Ui;

/// <summary>
/// The page's own part of the side menu (decision 910, <see cref="PageBody.SideSlot"/>): below the places and their groups, above the foot. The places and the part are ONE scroll area that fades at its lower edge; the foot stays in view.
/// </summary>
internal static class SideSlot
{
    /// <summary>Before the places' <c>nav</c>: opens the scroll area.</summary>
    public static void Open(ref Html h)
    {
        h.Use("c/SideSlot.css");
        h.Open(Tag.Div); h.Class("side-scroll"u8);
    }

    /// <summary>After the places' <c>nav</c>: the page's part, then the area ends.</summary>
    public static void Close(ref Html h, IComponent part)
    {
        h.Open(Tag.Div); h.Class("side-slot"u8); part.Write(ref h); h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
