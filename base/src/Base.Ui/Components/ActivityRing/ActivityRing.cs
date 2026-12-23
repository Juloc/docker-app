using System.Globalization;
using System.Text;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// The ring of a running app at the person button and the lines of the person menu (decision 775). Written only while the person sees an activity: with none nothing is written, so the shell is byte for byte what it was.
/// <c>b-notify</c> draws the same markup when the live channel says the list changed (Notify.js, keep both in step). Labels are written as text (SEC-05); the ring itself is made of numbers only.
/// </summary>
internal static class ActivityRing
{
    private static readonly IReadOnlyList<ActivityView> None = [];

    /// <summary>What the person sees now (an empty list when the app has no list or nothing runs).</summary>
    public static IReadOnlyList<ActivityView> Of(ShellInfo info, Caller caller) => info.Activity is { } list ? list.For(caller.UserId) : None;

    /// <summary>The ring: a track and an arc of the mean progress; without a known progress a quarter turns.</summary>
    public static void Write(ref Html h, IReadOnlyList<ActivityView> running)
    {
        h.Use("c/ActivityRing.css");
        var fraction = ActivityList.Combined(running);
        var arc = fraction is { } f ? Math.Round(f * 100) : 25;
        var text = new StringBuilder("<svg class=\"act-ring").Append(fraction is null ? " act-spin" : "").Append("\" viewBox=\"0 0 39 39\" aria-hidden=\"true\" focusable=\"false\">")
            .Append("<circle class=\"act-track\" cx=\"19.5\" cy=\"19.5\" r=\"18.25\"/>")
            .Append("<circle class=\"act-arc\" cx=\"19.5\" cy=\"19.5\" r=\"18.25\" pathLength=\"100\" stroke-dasharray=\"").Append(arc.ToString(CultureInfo.InvariantCulture)).Append(" 100\"/></svg>");
        h.Raw(Encoding.ASCII.GetBytes(text.ToString()));
    }

    /// <summary>The name of a button with something running: "Account: Update Calendar, 40 %".</summary>
    public static string Name(ref Html h, string textKey, IReadOnlyList<ActivityView> running) => Plain(ref h, textKey) + ": " + ActivityList.Summary(running);

    /// <summary>A text of the page as plain text (the set holds it encoded; an attribute encodes it again when it is set).</summary>
    public static string Plain(ref Html h, string textKey) => System.Net.WebUtility.HtmlDecode(Encoding.UTF8.GetString(h.Texts.Get(textKey)));

    /// <summary>The lines at the top of a person menu, with the line that closes them.</summary>
    public static void Lines(ref Html h, IReadOnlyList<ActivityView> running)
    {
        if (running.Count == 0) return;
        h.Open(Tag.Div); h.Class("act-list"u8); h.Set(Attr.Role, "group");
        foreach (var a in running)
        {
            h.Open(Tag.Div); h.Class("act-row"u8);
            h.Open(Tag.Span); h.Class("act-name"u8); h.Text(a.Label); h.Close(Tag.Span);
            if (a.Percent is { } p) { h.Open(Tag.Span); h.Class("act-pct"u8); h.Number(p); h.Text(" %"); h.Close(Tag.Span); }
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("menu-sep"u8); h.Set(Attr.Role, "separator"); h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
