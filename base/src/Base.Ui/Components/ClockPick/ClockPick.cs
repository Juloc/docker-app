using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A time of day chosen on a clock face, as Android's time chooser in the family's look: the hour and the minute as two plates, the active one in the accent; below a round face with 24 hours in two rings, then 60 minutes. A tap or a
/// drag sets the hand, after the hour the face goes on to the minutes, a tap on the active plate lets the digits be typed; arrow keys and a screen reader use the two spinbuttons. It stands over a real <c>input type=time</c>
/// that keeps its name and value (<c>HH:mm</c>) and works alone without script. Element <c>b-clockpick</c>.
/// <para><see cref="Open"/> (in a card with its own keys, "Fertig" and "Ohne Uhrzeit"): the face stands in the page and writes the input at once, the form sends it. Else it is a field: a key that says the time and opens the face as a sheet
/// on a phone and a window on a computer, with "Ohne Uhrzeit" and "Fertig" of its own.</para>
/// <para>The open face is written finished by the server (decision 878), at the next full hour in the person's time zone when there is no time; the script only wires it.</para>
/// </summary>
/// <param name="name">The name of the time in the post.</param>
/// <param name="value">The time to start with, or null (the open face then starts at the next full hour).</param>
public sealed class ClockPick(string name, TimeOnly? value = null) : IComponent
{
    private static readonly Attr DataOpen = Attr.Data("open"), DataWords = Attr.Data("words");
    private static readonly string[] WordKeys = ["clock.hour", "clock.minute", "clock.face", "clock.none", "clock.done"];

    public string Id { get; init; } = "clock";

    public bool Open { get; init; }

    public void Write(ref Html h)
    {
        var at = value?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
        Begin(ref h, at, "clock.empty", Open);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, Id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "time"); h.Set(Attr.Value, at); h.Close(Tag.Input);
        if (Open) Face(ref h);
        h.Close(Tag.BClockPick);
    }

    // the face as ClockPick.js draws it, the hours first; the geometry is the one of ClockPlan.js
    private const double Size = 256, Middle = Size / 2, Outer = 104, Inner = 68, Plate = 19;

    private static readonly Attr ReadOnly = Attr.Of("readonly"), EnterKey = Attr.Of("enterkeyhint"), ValueMin = Attr.Of("aria-valuemin"), ValueMax = Attr.Of("aria-valuemax"), ValueNow = Attr.Of("aria-valuenow"),
        ValueText = Attr.Of("aria-valuetext"), X1 = Attr.Of("x1"), Y1 = Attr.Of("y1"), X2 = Attr.Of("x2"), Y2 = Attr.Of("y2"), Anchor = Attr.Of("text-anchor"), Baseline = Attr.Of("dominant-baseline"),
        DataOf = Attr.Data("of"), DataN = Attr.Data("n");

    private void Face(ref Html h)
    {
        var now = TimeZoneInfo.ConvertTime(h.Context.Now, h.Context.Zone);
        var time = value ?? new TimeOnly((now.Hour + 1) % 24, 0);
        var (x, y) = HourPlace(time.Hour);
        h.Open(Tag.Div); h.Class("ck-clock"u8);
        h.Open(Tag.Div); h.Class("ck-head"u8);
        Digits(ref h, "clock.hour", time.Hour, "23", true);
        h.Open(Tag.Span); h.Class("ck-colon"u8); h.Set(Attr.AriaHidden, "true"); h.Text(":"); h.Close(Tag.Span);
        Digits(ref h, "clock.minute", time.Minute, "59", false);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("ck-dial"u8);
        h.Open(Tag.Svg); h.Class("ck-face"u8); h.Set(Attr.Viewbox, "0 0 " + N(Size) + " " + N(Size)); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, "clock.face"); h.Set(Attr.Focusable, "false");
        h.Open(Tag.Circle); h.Class("ck-pin"u8); h.Set(Attr.Cx, N(Middle)); h.Set(Attr.Cy, N(Middle)); h.Set(Attr.R, "4"); h.Close(Tag.Circle);
        h.Open(Tag.Line); h.Class("ck-hand"u8); h.Set(X1, N(Middle)); h.Set(Y1, N(Middle)); h.Set(X2, N(x)); h.Set(Y2, N(y)); h.Close(Tag.Line);
        h.Open(Tag.Circle); h.Class("ck-knob"u8); h.Set(Attr.R, N(Plate)); h.Set(Attr.Cx, N(x)); h.Set(Attr.Cy, N(y)); h.Close(Tag.Circle);
        h.Open(Tag.Group); h.Set(DataOf, "hour");
        for (var hour = 0; hour < 24; hour++)
        {
            var (nx, ny) = HourPlace(hour);
            h.Open(Tag.SvgText); h.Class("ck-num"u8);
            if (hour == 0 || hour > 12) h.Class("inner"u8);
            if (Math.Sqrt(((nx - x) * (nx - x)) + ((ny - y) * (ny - y))) < Plate + 11) h.Class("under"u8);
            h.Set(Attr.X, N(nx)); h.Set(Attr.Y, N(ny)); h.Set(Anchor, "middle"); h.Set(Baseline, "central"); h.Set(DataN, hour.ToString(CultureInfo.InvariantCulture));
            h.Text(Short(hour));
            h.Close(Tag.SvgText);
        }
        h.Close(Tag.Group);
        h.Open(Tag.SvgText); h.Class("ck-chosen"u8); h.Set(Anchor, "middle"); h.Set(Baseline, "central"); h.Set(Attr.X, N(x)); h.Set(Attr.Y, N(y)); h.Text(Short(time.Hour)); h.Close(Tag.SvgText);
        h.Close(Tag.Svg);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Digits(ref Html h, string labelKey, int number, string max, bool on)
    {
        var text = number.ToString("00", CultureInfo.InvariantCulture);
        h.Open(Tag.Input); h.Class("ck-plate"u8); if (on) h.Class("on"u8);
        h.Set(Attr.Type, "text"); h.Set(Attr.Inputmode, "numeric"); h.Flag(ReadOnly); h.Set(Attr.Role, "spinbutton"); h.Set(Attr.Autocomplete, "off"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Set(ValueMin, "0"); h.Set(ValueMax, max); h.Set(ValueNow, number.ToString(CultureInfo.InvariantCulture)); h.Set(ValueText, text); h.Set(EnterKey, "done"); h.Set(Attr.Value, text);
        h.Close(Tag.Input);
    }

    // "00" for midnight, else the plain hour
    private static string Short(int hour) => hour == 0 ? "00" : hour.ToString(CultureInfo.InvariantCulture);

    private static (double X, double Y) HourPlace(int hour)
    {
        var angle = hour % 12 * 30 * Math.PI / 180;
        var radius = hour == 0 || hour > 12 ? Inner : Outer;
        return (Math.Round(Middle + (radius * Math.Sin(angle)), 2), Math.Round(Middle - (radius * Math.Cos(angle)), 2));
    }

    private static string N(double number) => number.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Opens the element with its words (and the key of a field); the caller writes the <c>input type=time</c> and closes <c>b-clockpick</c>.</summary>
    internal static void Begin(ref Html h, string value, string emptyKey, bool open)
    {
        h.Use("c/ClockPick.css");
        h.Use("c/ClockPick.js");
        h.Open(Tag.BClockPick); h.Class("ck"u8);
        var words = new System.Text.StringBuilder();
        foreach (var key in WordKeys) words.Append(h.Plain(key)).Append('|');
        words.Append(h.Plain(emptyKey));
        h.Set(DataWords, words.ToString());
        if (open) { h.Flag(DataOpen); return; }
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("field-h"u8); h.Class("ck-button"u8); h.Set(Attr.Type, "button");
        Icon.WriteSmall(ref h, Ic.Clock);
        h.Open(Tag.Span); h.Class("bd-value"u8); if (value.Length == 0) h.Class("none"u8); if (value.Length > 0) h.Text(value); else h.T(emptyKey); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }
}
