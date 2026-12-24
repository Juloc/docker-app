using System.Globalization;

namespace Base.Ui;

/// <summary>
/// An OPTIONAL day and an OPTIONAL time for one point in time ("remind me"): the quick choices Today, Tomorrow and Weekend (the next Saturday), then one line with the day (the base's calendar) and the time (the browser's own
/// <c>input type=time</c>), each with a small x to clear it. A time without a day means today. Without script it is the two native fields. Element <c>b-whenpick</c>, for an app's script:
/// <c>el.suggest({day: "2026-12-24", time: "18:00"})</c> shows what was read from a sentence without marking it as chosen by hand (what it shows is not posted: the posting input is <c>disabled</c>); a choice by hand posts the field,
/// wins over later suggestions and fires a bubbling <c>whenpick</c> event with <c>{day, time}</c> (null for none; clearing by hand is a choice too). <c>el.reset()</c> goes back to what the server wrote.
/// Values the server wrote into the fields count as chosen by hand. Read the post with <see cref="TryRead"/>.
/// </summary>
/// <param name="day">The day to start with, or null.</param>
/// <param name="time">The time to start with, or null.</param>
public sealed class WhenPick(DateOnly? day = null, TimeOnly? time = null) : IComponent
{
    public const string DefaultDayName = "day", DefaultTimeName = "time";

    private static readonly Attr DataQuick = Attr.Data("quick"), DataClear = Attr.Data("wp-clear");

    /// <summary>The name of the day in the post. Default <c>day</c>.</summary>
    public string DayName { get; init; } = DefaultDayName;

    /// <summary>The name of the time in the post. Default <c>time</c>.</summary>
    public string TimeName { get; init; } = DefaultTimeName;

    /// <summary>The start of the two fields' ids; give each its own where a page holds more than one.</summary>
    public string Id { get; init; } = "when";

    public void Write(ref Html h)
    {
        h.Use("c/WhenPick.css");
        h.Use("c/WhenField.css");     // the look of its two controls
        h.Open(Tag.BWhenPick); h.Class("wp"u8);
        h.Open(Tag.Div); h.Class("chips"u8); h.Class("wraps"u8); h.Class("wp-quick"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "whenpick.quick");
        Quick(ref h, "today", "whenpick.today"); Quick(ref h, "tomorrow", "whenpick.tomorrow"); Quick(ref h, "weekend", "whenpick.weekend");
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("wp-line"u8);

        // written as the script leaves it, so nothing changes once the page is there (decision 878); without script the stylesheet leaves out what only the script can do
        var from = day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        var at = time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
        h.Open(Tag.Span); h.Class("wp-f"u8); h.Class("wp-day"u8); if (from.Length > 0) h.Class("has"u8);
        Label(ref h, Id + "-day", "whenpick.day_label");
        DateRange.OpenPicker(ref h, "whenpick.date", false);
        DateRange.WriteButton(ref h, from, "", false, "whenpick.date", null, null, null, null);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, Id + "-day"); h.Set(Attr.NameOf, DayName); h.Set(Attr.Type, "date"); h.Set(Attr.Value, from); h.Close(Tag.Input);
        h.Close(Tag.BDate);
        Clear(ref h, "day", "whenpick.clear_day", from.Length > 0);
        h.Close(Tag.Span);

        h.Open(Tag.Span); h.Class("wp-f"u8); h.Class("wp-time"u8); if (at.Length > 0) h.Class("has"u8);
        Label(ref h, Id + "-time", "whenpick.time_label");
        Icon.WriteSmall(ref h, Ic.Clock);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, Id + "-time"); h.Set(Attr.NameOf, TimeName); h.Set(Attr.Type, "time"); h.Set(Attr.Value, at); h.Close(Tag.Input);
        h.Open(Tag.Span); h.Class("wp-none"u8); h.Set(Attr.AriaHidden, "true"); if (at.Length > 0) h.Flag(Attr.Hidden); h.T("whenpick.time"); h.Close(Tag.Span);
        Clear(ref h, "time", "whenpick.clear_time", at.Length > 0);
        h.Close(Tag.Span);

        h.Close(Tag.Div);
        h.Close(Tag.BWhenPick);
        h.Use("c/WhenPick.js");          // after the date picker's module
    }

    private static void Quick(ref Html h, string what, string key)
    {
        h.Open(Tag.Button); h.Class("chip"u8); h.Set(Attr.Type, "button"); h.Set(DataQuick, what); h.Set(Attr.AriaPressed, "false"); h.T(key); h.Close(Tag.Button);
    }

    private static void Label(ref Html h, string id, string key)
    {
        h.Open(Tag.Label); h.Class("sr-only"u8); h.Set(Attr.For, id); h.T(key); h.Close(Tag.Label);
    }

    private static void Clear(ref Html h, string field, string key, bool shown)
    {
        h.Open(Tag.Button); h.Class("wp-x"u8); h.Set(Attr.Type, "button"); h.Set(DataClear, field); h.AttrT(Attr.AriaLabel, key); if (!shown) h.Flag(Attr.Hidden); Icon.WriteSmall(ref h, Ic.X); h.Close(Tag.Button);
    }

    /// <summary>
    /// Reads the two fields of a post. A field that was not sent or is empty is null. A time without a day means today in the person's zone, which only the app knows: <paramref name="day"/> is then null. false when a field holds
    /// something that is no day or no time; <paramref name="wrong"/> is then its name, and both values are null.
    /// </summary>
    public static bool TryRead(FormData form, out DateOnly? day, out TimeOnly? time, out string? wrong, string dayName = DefaultDayName, string timeName = DefaultTimeName)
    {
        day = null; time = null; wrong = null;
        var d = form.Get(dayName).Trim();
        var t = form.Get(timeName).Trim();
        DateOnly? readDay = null;
        if (d.Length > 0)
        {
            if (!DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)) { wrong = dayName; return false; }
            readDay = value;
        }
        if (t.Length > 0)
        {
            if (!TimeOnly.TryParseExact(t, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)) { wrong = timeName; return false; }
            time = value;
        }
        day = readDay;
        return true;
    }
}
