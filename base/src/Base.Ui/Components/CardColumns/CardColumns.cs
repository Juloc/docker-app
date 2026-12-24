namespace Base.Ui;

/// <summary>One column of <see cref="CardColumns"/>: its cards, stacked at their own heights. <see cref="PhoneOrder"/> (1 to 3) is its place when the columns stand under each other; 0 (the default) keeps the order given.</summary>
public sealed class CardColumn(params IComponent[] cards) : IComponent
{
    public int PhoneOrder { get; init; }

    public void Write(ref Html h)
    {
        if (PhoneOrder is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(PhoneOrder), "A phone order is 1 to 3.");
        h.Open(Tag.Div); h.Class("cc-col"u8);
        if (PhoneOrder > 0) h.Class(PhoneOrder switch { 1 => "cc-o1"u8, 2 => "cc-o2"u8, _ => "cc-o3"u8 });
        foreach (var c in cards) c.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// Two or three columns that each stack cards of different height (<see cref="PanelRow"/> stretches its panels to one height; <see cref="MainSide"/> is a list with a narrow side): three side by side from 1000 px of the content's
/// own width, two from 680 px (the third then stands under the second), one below. Under each other they stand in their <see cref="CardColumn.PhoneOrder"/>; a screen reader reads them in the order given.
/// </summary>
public sealed class CardColumns(params CardColumn[] columns) : IComponent
{
    public void Write(ref Html h)
    {
        if (columns.Length is < 2 or > 3) throw new ArgumentException("CardColumns holds two or three columns.", nameof(columns));
        h.Use("c/CardColumns.css");
        h.Open(Tag.Div); h.Class("card-columns"u8);
        h.Open(Tag.Div); h.Class("cc-grid"u8); h.Class(columns.Length == 2 ? "cc-n2"u8 : "cc-n3"u8);
        foreach (var column in columns) column.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>Items as cards that wrap by the width: as many in a row as fit at 300 px or more, each as high as the highest of its row; one per row on a phone. <c>new CardGrid(cards)</c>.</summary>
public sealed class CardGrid(params IComponent[] cards) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/CardColumns.css");
        h.Open(Tag.Div); h.Class("card-grid"u8);
        foreach (var c in cards) c.Write(ref h);
        h.Close(Tag.Div);
    }
}
