namespace Base.Ui;

/// <summary>Where a card of a <see cref="WidgetBoard"/> stands on one device: its place in the order (lower first) and how many columns wide it is.</summary>
public readonly record struct BoardPlace(int Place, int Width);

/// <summary>
/// One card of a board (decision 1066): a fixed <paramref name="Id"/> (letters, digits, dot, dash, underscore), its <paramref name="Name"/> (read aloud, and shown while arranging when the body is empty) and what it shows.
/// A device whose place is null does not show the card. Widths are 1 to 4 columns on a computer (<see cref="Wide"/>) and 1 to 2 on a phone (<see cref="Phone"/>).
/// </summary>
public sealed record BoardCard(string Id, string Name, IComponent? Body)
{
    public BoardPlace? Wide { get; init; }
    public BoardPlace? Phone { get; init; }

    /// <summary>The address where the person changes the card; null: the card has no "Change" key.</summary>
    public string? EditHref { get; init; }
}

/// <summary>
/// The cards of a start page on the page itself (decision 1066): one markup for computer and phone, the place and the width by classes. A window of 900 px or more shows the computer's cards, a smaller one the phone's; the columns follow the board's own room (decision 1073):
/// the computer's cards in 4 columns from 1000 px (a card 1 to 4 wide, filled densely, the cards of a row equally high), below in 2 (1 and 2 wide take one, 3 and 4 wide both), the phone's in 2 (1 or 2 wide), under 330 px in 1.
/// A card whose body writes nothing takes no room. No script. Arranged by the person: <see cref="WidgetBoardEdit"/>.
/// </summary>
public sealed class WidgetBoard(params BoardCard[] cards) : IComponent
{
    /// <summary>The most cards a board holds (the phone's order is a class of its own for every place).</summary>
    public const int MaxCards = 48;

    private static readonly string[] A = [.. Enumerable.Range(1, MaxCards).Select(i => "wb-b" + i)];

    internal static bool IsId(string id) => id is { Length: > 0 and <= 64 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    internal static void Check(IReadOnlyList<BoardCard> cards)
    {
        if (cards.Count > MaxCards) throw new ArgumentException("A board holds at most " + MaxCards + " cards.", nameof(cards));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in cards)
        {
            if (!IsId(c.Id)) throw new ArgumentException("A card id is 1 to 64 letters, digits, dots, dashes or underscores.", nameof(cards));
            if (!ids.Add(c.Id)) throw new ArgumentException("Two cards have the id " + c.Id + ".", nameof(cards));
            if (c.Wide is { Width: < 1 or > 4 }) throw new ArgumentOutOfRangeException(nameof(cards), "A card is 1 to 4 wide on a computer.");
            if (c.Phone is { Width: < 1 or > 2 }) throw new ArgumentOutOfRangeException(nameof(cards), "A card is 1 or 2 wide on a phone.");
        }
    }

    public void Write(ref Html h)
    {
        Check(cards);
        h.Use("c/WidgetBoard.css");
        var shown = cards.Where(c => c.Body is not null && (c.Wide is not null || c.Phone is not null)).ToList();
        var phone = shown.Where(c => c.Phone is not null).OrderBy(c => c.Phone!.Value.Place).ToList();
        // the markup stands in the order of the computer; the phone's own order is a class
        var order = shown.Where(c => c.Wide is not null).OrderBy(c => c.Wide!.Value.Place).Concat(phone.Where(c => c.Wide is null));
        h.Open(Tag.Div); h.Class("wb-room"u8);
        h.Open(Tag.Div); h.Class("wb-board"u8);
        foreach (var c in order)
        {
            h.Open(Tag.Div); h.Class("wb-card"u8);
            if (c.Wide is { } w) WidthClass(ref h, 'w', w.Width); else h.Class("wb-nowide"u8);
            if (c.Phone is { } p) { WidthClass(ref h, 'n', p.Width); h.Class(A[phone.IndexOf(c)]); } else h.Class("wb-nophone"u8);
            c.Body!.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    internal static void WidthClass(ref Html h, char device, int width)
    {
        if (device == 'w') h.Class(width switch { 1 => "wb-w1"u8, 2 => "wb-w2"u8, 3 => "wb-w3"u8, _ => "wb-w4"u8 });
        else h.Class(width == 1 ? "wb-n1"u8 : "wb-n2"u8);
    }
}
