using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The base's calendar standing open in a card (the date picker's own element, <c>b-date</c> with <c>data-open</c>, <c>DatePicker.js</c>, so there is no second calendar): today marked with a ring and its name, the chosen day filled,
/// weeks from Monday, months by the arrows and by a swipe sideways. One press on a day writes the real <c>input type=date</c> (ISO) and sends its form. Without script the native field and a "Save" key.
/// </summary>
/// <param name="name">The name of the day in the post.</param>
/// <param name="value">The chosen day, or null.</param>
/// <param name="labelKey">What the day is, for a screen reader and the native field.</param>
public sealed class CalendarPick(string name, DateOnly? value, string labelKey) : IComponent
{
    private static readonly Attr DataOpen = Attr.Data("open"), DataAtOnce = Attr.Data("at-once");

    public string Id { get; init; } = "day";

    public void Write(ref Html h)
    {
        DateRange.OpenPicker(ref h, "whenpick.date", false);
        h.Flag(DataOpen); h.Flag(DataAtOnce);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, Id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "date"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Set(Attr.Value, value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""); h.Close(Tag.Input);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Class("ck-save"u8); h.Set(Attr.Type, "submit"); h.T("common.save"); h.Close(Tag.Button);
        h.Close(Tag.BDate);
    }
}
