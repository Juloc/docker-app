namespace Base.Ui;

/// <summary>A short day label at the start of a row ("Today", "Thu 3 Dec") with a fixed least width, so the texts after it stand in one column. It is the words of <see cref="DayLabel"/>, quiet and small.</summary>
public sealed class DayLead(DateOnly day, DateOnly today) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("day-word"u8);
        DayLabel.Write(ref h, day, today);
        h.Close(Tag.Span);
    }
}
