namespace Base.Ui;

/// <summary>
/// The add bar of a phone (Todo's <c>.add-bar</c> taken into the base, decision 732): one wide link with a round "+" (or another icon) and a label, fixed above the floating pill, that opens a <see cref="BottomSheet"/> by its address. On a wide window it
/// is a plain bar in the flow of the page, below its content. It writes only the link; write the <see cref="BottomSheet"/> of the same id beside it. Works without script: it is a link to <c>#id</c>.
/// </summary>
/// <param name="sheetId">The id of the <see cref="BottomSheet"/> it opens.</param>
/// <param name="labelKey">The text key of the label ("Add task").</param>
public sealed class AddBar(string sheetId, string labelKey) : IComponent
{
    /// <summary>The icon in the round mark; default <see cref="Ic.Plus"/>.</summary>
    public string IconName { get; init; } = Ic.Plus;

    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("add-bar"u8); h.Set(Attr.Href, BottomSheet.Opener(sheetId));
        h.Open(Tag.Span); h.Class("plus"u8); Icon.WriteSmall(ref h, IconName); h.Close(Tag.Span);
        h.T(labelKey);
        h.Close(Tag.A);
    }
}
