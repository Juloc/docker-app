namespace Base.Ui;

/// <summary>
/// The two round keys of a row that is wider than its place (tabs, seasons, columns side by side): one at each end, shown only while more follows there, which the stylesheet says from the first paint (RowEnds.css, decision 1110). It stands right after the row
/// (<c>.swipe</c> with its <c>b-swipe</c>), and both stand in a box with a place of its own (<c>.swipe-box</c>). <c>Swipe.js</c> moves the row: a key goes on to the first item that was cut, the wheel of the mouse moves the row sideways where nothing under the
/// pointer scrolls down for itself. A phone has the keys too, smaller.
/// </summary>
public sealed class RowEnds(string backKey = "row.back", string onKey = "row.on") : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/Swipe.js"); h.Use("c/RowEnds.css");
        Key(ref h, backKey, Ic.Left, "-1");
        Key(ref h, onKey, Ic.Right, "1");
    }

    private static void Key(ref Html h, string words, string icon, string step)
    {
        h.Open(Tag.Button); h.Class("swipe-end"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, words); h.AttrT(Attr.Title, words); h.Set(Attr.Data("step"), step);
        Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Button);
    }
}
