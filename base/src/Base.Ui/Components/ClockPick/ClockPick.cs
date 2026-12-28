using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A time of day chosen on a clock face, as Android's time chooser in the family's look: the hour and the minute as two plates, the active one in the accent; below a round face with 24 hours in two rings, then 60 minutes. A tap or a
/// drag sets the hand, after the hour the face goes on to the minutes, a tap on the active plate lets the digits be typed; arrow keys and a screen reader use the two spinbuttons. It stands over a real <c>input type=time</c>
/// that keeps its name and value (<c>HH:mm</c>) and works alone without script. Element <c>b-clockpick</c>.
/// <para><see cref="Open"/> (in a card with its own keys, "Fertig" and "Ohne Uhrzeit"): the face stands in the page and writes the input at once, the form sends it. Else it is a field: a key that says the time and opens the face as a sheet
/// on a phone and a window on a computer, with "Ohne Uhrzeit" and "Fertig" of its own.</para>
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
        h.Close(Tag.BClockPick);
    }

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
