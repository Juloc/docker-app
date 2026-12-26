namespace Base.Ui;

/// <summary>
/// The body of a large dialog in two columns (<c>.dialog-cols</c> of 0.x): the components of the first column, then those of the second. Wide they stand side by side; below 760 px the second column stands under the first, so a phone reads
/// one thing after another and a form keeps its order. Put it in the body of a <see cref="DialogCard"/> of size <c>'l'</c> (940 px): <c>new DialogCard(title, back, [new DialogCols([...], [...])], [], [save], 'l')</c>.
/// </summary>
public sealed class DialogCols(IComponent[] first, IComponent[] second) : IComponent
{
    /// <summary>One column up to 899 px and two from 900 px (decision 946, an entry sheet of <see cref="FoldRows"/>); without it the columns stand side by side from 760 px.</summary>
    public bool LateColumns { get; init; }

    public void Write(ref Html h)
    {
        if (LateColumns) h.Use("c/DialogCols.css");
        h.Open(Tag.Div); h.Class("sheet-cols"u8); if (LateColumns) h.Class("late"u8);
        Column(ref h, first);
        Column(ref h, second);
        h.Close(Tag.Div);
    }

    private static void Column(ref Html h, IComponent[] column)
    {
        h.Open(Tag.Div); h.Class("sheet-col"u8);
        foreach (var c in column) c.Write(ref h);
        h.Close(Tag.Div);
    }
}
