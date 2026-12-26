namespace Base.Ui;

/// <summary>
/// The filled accent tile with a big number and its unit under it ("17" / "Tage"): the lead of a <see cref="ListRow"/>, or of the row that heads a card. The unit is a text key; <see cref="OfText"/> takes ready text
/// (a unit whose form depends on the number, "Tag" or "Tage"). Its text is <c>--on-accent</c>, black or white by the accent, so it reads with every accent, light and dark.
/// </summary>
public sealed class CountTile : IComponent
{
    private readonly int _number;
    private readonly string? _key, _text;

    public CountTile(int number, string unitKey) { _number = number; _key = unitKey ?? throw new ArgumentNullException(nameof(unitKey)); }

    private CountTile(int number, string? unitKey, string unit) { _number = number; _key = unitKey; _text = unit; }

    /// <summary>A tile whose unit is a ready text of the app's own, written encoded.</summary>
    public static CountTile OfText(int number, string unit) => new(number, null, unit ?? throw new ArgumentNullException(nameof(unit)));

    public void Write(ref Html h)
    {
        h.Use("c/CountTile.css");
        h.Open(Tag.Span); h.Class("count-tile"u8);
        h.Open(Tag.B); h.Number(_number); h.Close(Tag.B);
        h.Open(Tag.Span); if (_key is not null) h.T(_key); else h.Text(_text!); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }
}
