using System.Text.RegularExpressions;

namespace Base.Ui;

/// <summary>
/// A button that speaks a text with the voice of the device (<c>speechSynthesis</c>) in a given language: a word to learn, an address, a code. It needs script and says so honestly: the button is written
/// as it stays, so no row moves when the script comes, and without script the style leaves it out, so a row has no button that does nothing (PAGE-01); <c>&lt;b-speak&gt;</c> (Speak.js) takes it away in the rare browser that cannot speak. On a press the script takes the voice of the exact language
/// (<c>id-ID</c>), else one of the same language (<c>id</c>; Indonesian also as <c>in</c>, which some systems use), and when the device has none it shows the quiet line "no voice for this language" next to the button and
/// speaks nothing: never with a wrong voice. Two forms (decision 984, <see cref="PartForms.Speak"/>): A (the default) a round white key with the speaker, filled while it speaks; B the text itself is the key (for a word to learn), with small bars while it speaks. The text and the language travel as <c>data-speak</c> and <c>data-lang</c> of the button, encoded; no inline script.
/// </summary>
/// <param name="text">What is spoken.</param>
/// <param name="lang">The language of the text as a language tag (<c>id-ID</c>, <c>de</c>); subtags of 1 to 8 letters and digits (the first of 2 to 8 letters; one-letter extensions such as <c>en-u-ca-gregory</c> are valid), else it throws.</param>
public sealed partial class SpeakButton(string text, string lang) : IComponent
{
    private static readonly Attr DataSpeak = Attr.Data("speak"), DataLang = Attr.Data("lang"), DataRate = Attr.Data("rate");

    /// <summary>The form of this button: <see cref="PartForm.App"/> (the default) is what <see cref="Look.Forms"/> says.</summary>
    public PartForm Form { get; init; }

    /// <summary>How fast it is spoken: 1 is the voice's own speed, 0.5 half and 1.5 one and a half times; a value outside is cut to the nearest end, here on the server and nowhere else. Written as <c>data-rate</c>; the script only reads it.</summary>
    public double Rate { get; init; } = 1;

    [GeneratedRegex(@"\A[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*\z")]
    private static partial Regex LanguageTag();

    public void Write(ref Html h)
    {
        if (!LanguageTag().IsMatch(lang)) throw new ArgumentException("The language of a speak button is a language tag such as 'id-ID' or 'de'.", nameof(lang));
        h.Use("c/Speak.js");
        var word = PartForms.Of(Form, h.Forms.Speak) == PartForm.B;
        if (word) h.Use("c/Speak.css");
        h.Open(Tag.BSpeak); if (word) h.Class("f-b"u8);
        h.Open(Tag.Button);
        if (word) h.Class("say"u8); else ButtonLook.Classes(ref h, ButtonKind.Tonal, true, false);
        h.Class("speak"u8);
        h.Set(Attr.Type, "button"); h.Set(DataSpeak, text); h.Set(DataLang, lang);
        h.Set(DataRate, Math.Clamp(double.IsNaN(Rate) ? 1 : Rate, 0.5, 1.5).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        h.AttrT(Attr.Title, "speak.label");
        if (word)
        {
            // the visible word names the key; the title says what a press does
            h.Open(Tag.Span); h.Class("say-ic"u8); Icon.Write(ref h, Ic.Volume); h.Close(Tag.Span);
            h.Open(Tag.B); h.Text(text); h.Close(Tag.B);
            h.Open(Tag.Span); h.Class("eq"u8); h.Set(Attr.AriaHidden, "true"); for (var i = 0; i < 4; i++) { h.Open(Tag.I); h.Close(Tag.I); } h.Close(Tag.Span);
        }
        else
        {
            h.AttrT(Attr.AriaLabel, "speak.label");
            Icon.Write(ref h, Ic.Volume);
        }
        h.Close(Tag.Button);
        h.Open(Tag.Span); h.Class("speak-hint"u8); h.Class("muted"u8); h.Flag(Attr.Hidden); h.Set(Attr.Role, "status"); h.T("speak.no_voice"); h.Close(Tag.Span);
        h.Close(Tag.BSpeak);
    }
}
