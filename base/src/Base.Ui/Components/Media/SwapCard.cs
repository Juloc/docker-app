namespace Base.Ui;

/// <summary>A <see cref="MediaCard"/> whose own forms (the heart, a request) post in the background and swap this card alone (<see cref="Swap"/>), so a long view keeps its place. The card's <see cref="MediaCard.Id"/> is the name of the part: at most 40 characters, the same on every load; a card without one is written as it is.
/// A card the page no longer shows after the post (a title taken off the list) leaves with it.</summary>
public sealed class SwapCard(MediaCard card) : IComponent
{
    public void Write(ref Html h) => WriteIn(ref h, MediaLoad.Lazy, MediaPicture.CardRoom(null, grid: false));

    /// <summary>The card in a row, as <see cref="MediaCard.WriteIn"/>.</summary>
    internal void WriteIn(ref Html h, MediaLoad load, string room)
    {
        if (card.Id is not { } id) { card.WriteIn(ref h, load, room); return; }
        h.Open(Tag.Div); h.Class("swap-part"u8); h.Set(Swap.PartAttr, id); h.Flag(Swap.GoneAttr);
        Swap.Open(ref h, [id]);
        card.WriteIn(ref h, load, room);
        h.Close(Tag.BSwap);
        h.Close(Tag.Div);
    }
}
