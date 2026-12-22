using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A range with two ends, from and to ("meter look", owner, 20 Dec): without script it is a label above two labelled number fields ("From", "To") that post under their own names; with script
/// (<c>FormRange.js</c>) the same fields gain a track above them with two white knobs and the chosen span filled in the accent colour, kept in sync both ways: a knob moves the number, a number moves the
/// knob. The track is written by the server (an empty set-in groove in a slot of 44 px) and the script only fills it, so nothing jumps when the script starts. Each knob is a focusable
/// <c>role="slider"</c> (arrow keys, Page keys, Home and End) named by the label and its field ("Year From"). From never goes above to: a knob stops at the other, a typed number that crosses the other swaps
/// the two (as <see cref="DateRange"/> does), and <see cref="Read"/> does the same for the posted values on the server, which also keeps them inside the range.
/// </summary>
/// <param name="nameFrom">The name of the lower end in the post.</param>
/// <param name="nameTo">The name of the upper end in the post.</param>
/// <param name="labelKey">The label above the range (a text key).</param>
/// <param name="state">The state of the form (<c>Page.Form</c>): what was entered, else the starting values; the first error of either field is written under the range.</param>
/// <param name="min">The least value either end may have.</param>
/// <param name="max">The greatest value either end may have.</param>
/// <param name="startFrom">The lower end when nothing was entered.</param>
/// <param name="startTo">The upper end when nothing was entered.</param>
/// <param name="step">The distance between two values (whole numbers).</param>
public sealed class FormRange(string nameFrom, string nameTo, string labelKey, FormState state, int min, int max, int startFrom, int startTo, int step = 1) : IComponent
{
    private static readonly Attr DataMin = Attr.Data("min"), DataMax = Attr.Data("max"), DataStep = Attr.Data("step"), DataEnd = Attr.Data("end");

    /// <summary>The text key of a hint line under the range, or null for none.</summary>
    public string? HintKey { get; init; }

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    public void Write(ref Html h)
    {
        var idFrom = "f-" + nameFrom;
        var idTo = "f-" + nameTo;
        var error = state.Error(nameFrom) ?? state.Error(nameTo);
        var from = state.ValueIn(h.FormId, nameFrom, N(startFrom));
        var to = state.ValueIn(h.FormId, nameTo, N(startTo));
        h.Use("c/FormRange.js");
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Span); h.Class("field-label"u8); h.Set(Attr.Id, idFrom + "-label"); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.BRange); h.Class("rr"u8); h.Set(Attr.Role, "group"); h.Set(Attr.AriaLabelledBy, idFrom + "-label");
        h.Set(DataMin, N(min)); h.Set(DataMax, N(max)); h.Set(DataStep, N(step));
        h.Open(Tag.Span); h.Class("rr-track"u8); h.Set(Attr.AriaHidden, "true"); h.Open(Tag.Span); h.Class("rr-rail"u8); h.Close(Tag.Span); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("rr-pair"u8);
        End(ref h, "from", idFrom, nameFrom, "filterbar.range_from", from, error, idFrom);
        End(ref h, "to", idTo, nameTo, "filterbar.range_to", to, error, idFrom);
        h.Close(Tag.Div);
        h.Close(Tag.BRange);
        FieldFrame.End(ref h, idFrom, HintKey, error);
    }

    private void End(ref Html h, string end, string id, string name, string wordKey, string value, string? error, string errorId)
    {
        h.Open(Tag.Label); h.Class("rr-n"u8); h.Set(Attr.For, id);
        h.Open(Tag.Span); h.Set(Attr.Id, id + "-word"); h.T(wordKey); h.Close(Tag.Span);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "number"); h.Set(Attr.Value, value);
        h.Set(Attr.Min, N(min)); h.Set(Attr.Max, N(max)); h.Set(Attr.Step, N(step)); h.Set(DataEnd, end);
        if (error is not null) { h.Set(Attr.AriaInvalid, "true"); h.Set(Attr.AriaDescribedBy, errorId + "-error"); }
        else if (HintKey is not null) h.Set(Attr.AriaDescribedBy, errorId + "-hint");
        h.Close(Tag.Input);
        h.Close(Tag.Label);
    }

    /// <summary>
    /// Reads the two posted ends the way the range shows them: a value that is missing or not a whole number is its starting value, each is kept inside <paramref name="min"/> and <paramref name="max"/>, and an
    /// end that is above the other swaps with it (as a date range does), so a page never sees from above to.
    /// </summary>
    public static (int From, int To) Read(FormData form, string nameFrom, string nameTo, int min, int max, int startFrom, int startTo)
    {
        int Get(string name, int start) => int.TryParse(form.Get(name).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, min, max) : Math.Clamp(start, min, max);
        var from = Get(nameFrom, startFrom);
        var to = Get(nameTo, startTo);
        return from <= to ? (from, to) : (to, from);
    }
}
