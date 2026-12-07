using Base.Ui;

namespace DockerApp;

/// <summary>
/// A file shown read only with its line numbers (<c>.dk-code-ro</c> with <c>.dk-lines</c>): one <c>li</c> per line, the number drawn by a counter of the stylesheet, so copying the text takes no numbers along. The text is written as text (SEC-05),
/// a long line scrolls sideways instead of wrapping. A STOPGAP (CODE-07): the base's code editor and difference view (V1-BUILD) will take over; the base chief has been told.
/// </summary>
public sealed class CodeBox(string text, string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("dk-code-ro"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, labelKey); h.Set(Attr.Tabindex, "0");
        h.Open(Tag.Ol); h.Class("dk-lines"u8); h.Class("mono"u8);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
        foreach (var line in lines) { h.Open(Tag.Li); h.Text(line); h.Close(Tag.Li); }
        h.Close(Tag.Ol);
        h.Close(Tag.Div);
    }
}
