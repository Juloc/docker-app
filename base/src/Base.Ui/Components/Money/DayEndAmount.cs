namespace Base.Ui;

/// <summary>
/// The balance at the end of a day: the amount in its tone; <paramref name="expected"/> makes it quiet (the app says in <paramref name="shown"/> that it is expected, e.g. as a prefix); with
/// <paramref name="alertText"/> a warning icon follows it, with that text as its title and its label (a state is never a colour alone, KIT-05).
/// </summary>
public sealed class DayEndAmount(string shown, MoneyTone tone, bool expected = false, string? alertText = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("day-end-amount"u8); if (expected) h.Class("expected"u8);
        Money.Write(ref h, shown, tone);
        if (!string.IsNullOrEmpty(alertText))
        {
            h.Open(Tag.Span); h.Class("day-end-amount-alert"u8); h.Set(Attr.Role, "img"); h.Set(Attr.Title, alertText); h.Set(Attr.AriaLabel, alertText);
            Icon.Write(ref h, Ic.Alert);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
    }
}
