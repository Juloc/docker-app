using Base.Core;

namespace Base.Ui;

/// <summary>One button of <see cref="RateButtons"/>: the rating it posts and the span until the card is due again if it is pressed (written as words by <see cref="IntervalText"/>).</summary>
public readonly record struct RateChoice(Rating Rating, TimeSpan In);

/// <summary>
/// The rating form of a learning card (lifted from Kata's learn page): a POST form with the session's token whose buttons each post <c>rating=again|hard|good|easy</c> and show their words and the time until the
/// card comes back ("Good, in 5 days"). Kata offers Hard, Good and Easy; School Notes also Again. Good is the main button (<c>go</c>, autofocus), so Enter rates it, with or without script (PAGE-01). The buttons stand in a grid of as
/// many columns as there are buttons (2 to 4: a class, never a style, SEC-02); on a phone (600 px and below) four buttons stand two by two. <see cref="Fields"/> travel with the post as hidden fields (which card, which session).
/// The labels are the texts <c>learncard.again</c>, <c>learncard.hard</c>, <c>learncard.good</c> and <c>learncard.easy</c>.
/// </summary>
public sealed class RateButtons(string action, params RateChoice[] choices) : IComponent
{
    /// <summary>Hidden fields that travel with the post (which card, where to go next).</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>The id of the form, so a page of several forms knows which was sent.</summary>
    public string? Id { get; init; }

    internal static string Value(Rating rating) => rating switch
    {
        Rating.Again => "again", Rating.Hard => "hard", Rating.Good => "good", Rating.Easy => "easy",
        _ => throw new ArgumentOutOfRangeException(nameof(rating)),
    };

    public void Write(ref Html h)
    {
        if (choices.Length is < 1 or > 4) throw new ArgumentException("A rating form has one to four buttons.", nameof(choices));
        for (var i = 0; i < choices.Length; i++)
            for (var j = 0; j < i; j++)
                if (choices[i].Rating == choices[j].Rating) throw new ArgumentException("A rating appears once.", nameof(choices));
        Form.Begin(ref h, action, "", Id);
        foreach (var (name, value) in Fields) new HiddenField(name, value).Write(ref h);
        h.Open(Tag.Div); h.Class("learn-rate"u8); h.Class(choices.Length switch { 1 => "c1", 2 => "c2", 3 => "c3", _ => "c4" });
        foreach (var choice in choices) WriteButton(ref h, choice);
        h.Close(Tag.Div);
        h.Close(Tag.Form);
    }

    private static void WriteButton(ref Html h, RateChoice choice)
    {
        var (key, n) = IntervalText.Of(choice.In);
        var value = Value(choice.Rating);
        var main = choice.Rating == Rating.Good;
        h.Open(Tag.Button); ButtonLook.Classes(ref h, main ? ButtonKind.Primary : choice.Rating == Rating.Again ? ButtonKind.Danger : ButtonKind.Tonal, false, false);
        h.Class("lg"u8);                        // the tall size of the kit, so the word and its interval fit as two lines (the look stays in Button/)
        h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, "rating"); h.Set(Attr.Value, value);
        if (main) h.Flag(Attr.Autofocus);       // Good has the focus, so Enter rates it, with or without script
        h.Open(Tag.B); h.T("learncard." + value); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("learn-in"u8); h.T(key, "n", n.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }
}
