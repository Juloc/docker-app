namespace Base.Ui;

/// <summary>How an amount reads: <see cref="Plain"/> and <see cref="Out"/> in the text colour, <see cref="In"/> in the income colour and a little stronger, <see cref="Zero"/> quiet.</summary>
public enum MoneyTone { Plain, In, Out, Zero }

/// <summary>
/// An amount as it is shown: tabular figures that never wrap, in the tone the app picks. The app formats the text (its number format, its currency sign); the base only shows it, so the base never
/// does arithmetic on money. <see cref="Sub"/> is an optional second line under the amount, aligned to its end (the split of a loan payment into interest and repayment).
/// </summary>
public sealed class Money(string shown, MoneyTone tone = MoneyTone.Plain) : IComponent
{
    /// <summary>A line under the amount, at its end; null for none.</summary>
    public IComponent? Sub { get; init; }

    public void Write(ref Html h)
    {
        Write(ref h, shown, tone);
        if (Sub is null) return;
        h.Open(Tag.Span); h.Class("money-sub"u8); Sub.Write(ref h); h.Close(Tag.Span);
    }

    /// <summary>Straight into the writer, for a cell of a row.</summary>
    public static void Write(ref Html h, string shown, MoneyTone tone = MoneyTone.Plain)
    {
        h.Open(Tag.Span); h.Class("money"u8);
        switch (tone)
        {
            case MoneyTone.In: h.Class("in"u8); break;
            case MoneyTone.Out: h.Class("out"u8); break;
            case MoneyTone.Zero: h.Class("zero"u8); break;
        }
        h.Text(shown);
        h.Close(Tag.Span);
    }
}
