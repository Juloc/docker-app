namespace Base.Ui;

/// <summary>
/// A page of choices and one <see cref="LiveLog"/> that fills the window down to its end and scrolls in itself: the first part (a <see cref="Capsule"/>) is the row of kinds, then the log, then maybe a quiet line. From 1200 px the
/// kinds and the log's own keys share one row. Time and level of a line stand in fixed columns; on a phone they are a line of their own.
/// </summary>
public sealed class FillLog(params IComponent[] parts) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/FillLog.css");
        h.Open(Tag.Div); h.Class("fill-log"u8);
        foreach (var p in parts) p.Write(ref h);
        h.Close(Tag.Div);
    }
}
