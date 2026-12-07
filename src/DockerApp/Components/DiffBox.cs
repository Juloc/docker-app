using Base.Ui;
using DockerApp.Stacks;

namespace DockerApp;

/// <summary>
/// A difference of two texts as lines (<c>.dk-diff</c> with <c>.dk-dl</c>, new lines <c>add</c>, gone lines <c>del</c>): the numbers of the old and the new line, the mark, the text as text (SEC-05). A gap of unchanged lines is one line that says how many. A STOPGAP
/// (CODE-07): the base's difference view will take over; the base chief has been told.
/// </summary>
public sealed class DiffBox(IReadOnlyList<DiffLine> lines, string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("dk-diff"u8); h.Class("mono"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, labelKey); h.Set(Attr.Tabindex, "0");
        foreach (var l in lines)
        {
            h.Open(Tag.Div); h.Class("dk-dl"u8); h.Class(l.Op == '+' ? "add"u8 : l.Op == '-' ? "del"u8 : l.Op == '~' ? "gap"u8 : "same"u8);
            if (l.Op == '~')
            {
                h.Open(Tag.Span); h.Class("dk-dt"u8); h.Plural("diff.same_lines", l.Skipped); h.Close(Tag.Span);
            }
            else
            {
                h.Open(Tag.Span); h.Class("dk-dn"u8); if (l.NewNo > 0) h.Number(l.NewNo); else h.Number(l.OldNo); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("dk-dm"u8); h.Text(l.Op == '+' ? "+" : l.Op == '-' ? "-" : " "); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("dk-dt"u8); h.Text(l.Text); h.Close(Tag.Span);
            }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
