namespace Base.Ui;

/// <summary>
/// A page of a main column with a side column (the Today page of To-Do, a list with its numbers): the side column is 320 px beside the main one when the content is at least 1000 px wide (a container query on the content's own width,
/// not the window's), under it otherwise, so a narrow window or a phone reads the main column first. <c>new MainSide([table], [card, card])</c>. Works without script. (<see cref="PanelRow"/> is panels with weights; the item page's columns
/// are by the window's width and are for facts and sections: this is the page layout of a list.)
/// </summary>
public sealed class MainSide(IComponent[] main, IComponent[] side) : IComponent
{
    /// <summary>The side column is an extra of a very wide window (decision 1053): from 2000 px it stands beside the main one, 380 to 640 px wide, and below that it is not displayed, so what is in it must be reached another way
    /// (a window). False (default): 320 px beside the main column from 1000 px of the page, under it otherwise.</summary>
    public bool WideOnly { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("main-side"u8);
        h.Open(Tag.Div); h.Class("main-side-grid"u8); if (WideOnly) h.Class("wide"u8);
        Column(ref h, "main-side-main"u8, main);
        Column(ref h, "main-side-side"u8, side);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Column(ref Html h, ReadOnlySpan<byte> cls, IComponent[] column)
    {
        h.Open(Tag.Div); h.Class(cls);
        foreach (var c in column) c.Write(ref h);
        h.Close(Tag.Div);
    }
}
