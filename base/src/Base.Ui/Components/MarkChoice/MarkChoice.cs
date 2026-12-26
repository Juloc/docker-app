using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The round mark of a thing (a category, a collection; decision 680): the ten category colours as round dots and the symbols of the app's list as round buttons, each a radio of the form (no script).
/// "None" is the first of each. <paramref name="color"/> ("0" to "9", empty for none) and <paramref name="icon"/> (a symbol of the list, empty for none) are what the thing has now; after a failed post
/// what was entered is shown instead (FORM-02). The page reads the answer with <see cref="Read"/>. Every symbol must be in the icon sprite: a wrong name stops the page's write, not the person's choice.
/// </summary>
public sealed class MarkChoice(FormState state, IReadOnlyList<string> symbols, string color = "", string icon = "") : IComponent
{
    public const string ColorName = "color", IconName = "icon";

    /// <summary>The colours offered: 0 to 9, the ten category colours of the kit.</summary>
    public const int Colours = 10;

    /// <summary>
    /// What the form says: the colour (null for none, else 0 to 9), the symbol (null for none, else one of <paramref name="symbols"/>), and whether both were allowed. Anything else is not valid
    /// and the page shows its error (FORM-02).
    /// </summary>
    public static (int? Colour, string? Icon, bool Valid) Read(FormData form, IReadOnlyList<string> symbols)
    {
        var c = form.Get(ColorName);
        var i = form.Get(IconName);
        int? colour = null;
        if (c.Length > 0)
        {
            if (c.Length != 1 || c[0] < '0' || c[0] > '9') return (null, null, false);
            colour = c[0] - '0';
        }
        if (i.Length > 0 && !symbols.Contains(i, StringComparer.Ordinal)) return (colour, null, false);
        return (colour, i.Length == 0 ? null : i, true);
    }

    private bool _symbolsOnly;
    private string _name = IconName, _labelKey = "markchoice.symbol", _noneSymbol = "";

    /// <summary>
    /// The symbols alone, without the colour row (a thing that has no colour): the radios post under <paramref name="name"/> and the row is named by the text <paramref name="labelKey"/>. Read the answer with <see cref="ReadSymbol"/>.
    /// The <c>color</c> value given to the constructor is ignored.
    /// </summary>
    public MarkChoice SymbolsOnly(string name = IconName, string labelKey = "markchoice.symbol") { _symbolsOnly = true; _name = name; _labelKey = labelKey; return this; }

    /// <summary>The button of "none" shows this symbol (a thing whose none is "the icon of its kind"); it still posts the empty value. The symbol must be in the icon sprite.</summary>
    public MarkChoice NoneShows(string symbol) { _noneSymbol = symbol; return this; }

    /// <summary>The answer of a symbols-only choice: the symbol (null for none) and whether it was allowed; a name that is not in <paramref name="symbols"/> is not valid (FORM-02).</summary>
    public static (string? Icon, bool Valid) ReadSymbol(FormData form, IReadOnlyList<string> symbols, string name = IconName)
    {
        var i = form.Get(name);
        if (i.Length == 0) return (null, true);
        return symbols.Contains(i, StringComparer.Ordinal) ? (i, true) : (null, false);
    }

    /// <summary>The form of the symbol row (decision 985): <c>A</c> (white keys, the chosen one the accent) or <c>B</c> (a set-in row, the chosen one a white key); <c>App</c> (the default) takes <see cref="Look.Forms"/>. The colours have one form.</summary>
    public PartForm Form { get; init; }

    private string SymbolRow(in Html h) => PartForms.Of(Form, h.Forms.Symbol) == PartForm.B ? "f-b" : "keys";

    public void Write(ref Html h)
    {
        h.Use("c/Swatch.css");
        foreach (var s in symbols) IconSprite.Require(s);
        if (_noneSymbol.Length > 0) IconSprite.Require(_noneSymbol);
        if (_symbolsOnly)
        {
            var only = state.ValueIn(h.FormId, _name, icon);
            h.Open(Tag.Div); h.Class("field"u8);
            h.Open(Tag.Span); h.Class("field-label"u8); h.T(_labelKey); h.Close(Tag.Span);
            h.Open(Tag.Div); h.Class("swatches"u8); h.Class(SymbolRow(h)); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, _labelKey);
            Symbol(ref h, "", only.Length == 0);
            foreach (var s in symbols) Symbol(ref h, s, only == s);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
            return;
        }
        var shownColor = state.ValueIn(h.FormId, ColorName, color);
        var shownIcon = state.ValueIn(h.FormId, IconName, icon);
        h.Open(Tag.Div); h.Class("field"u8);
        h.Open(Tag.Span); h.Class("field-label"u8); h.T("markchoice.color"); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("swatches"u8); h.Class("keys"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, "markchoice.color");
        Swatch(ref h, -1, shownColor.Length == 0);
        for (var i = 0; i < Colours; i++) Swatch(ref h, i, shownColor == Number(i));
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("field"u8);
        h.Open(Tag.Span); h.Class("field-label"u8); h.T("markchoice.symbol"); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("swatches"u8); h.Class(SymbolRow(h)); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, "markchoice.symbol");
        Symbol(ref h, "", shownIcon.Length == 0);
        foreach (var s in symbols) Symbol(ref h, s, shownIcon == s);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static void Swatch(ref Html h, int cat, bool on)
    {
        h.Open(Tag.Label); h.Class("swatch-pick"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, ColorName); h.Set(Attr.Value, cat < 0 ? "" : Number(cat));
        if (cat < 0) h.AttrT(Attr.AriaLabel, "markchoice.none"); else h.Set(Attr.AriaLabel, "#" + Number(cat + 1));
        if (on) h.Flag(Attr.Checked);
        h.Open(Tag.Span); h.Class("swatch-dot"u8);
        if (cat < 0) h.Class("none"u8); else { h.Class("cat-" + Number(cat)); h.Class("swatch-cat"u8); }
        Icon.WriteSmall(ref h, Ic.Check, "pick-tick");
        h.Close(Tag.Span);
        h.Close(Tag.Label);
    }

    private void Symbol(ref Html h, string value, bool on)
    {
        h.Open(Tag.Label); h.Class("swatch-pick"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, _name); h.Set(Attr.Value, value);
        if (value.Length == 0) h.AttrT(Attr.AriaLabel, "markchoice.none"); else h.Set(Attr.AriaLabel, value);
        if (on) h.Flag(Attr.Checked);
        var shows = value.Length > 0 ? value : _noneSymbol;
        h.Open(Tag.Span); h.Class("swatch-dot"u8); h.Class("swatch-symbol"u8); if (value.Length == 0 && shows.Length == 0) h.Class("none"u8);
        if (shows.Length > 0) Icon.WriteSmall(ref h, shows);
        h.Close(Tag.Span);
        h.Close(Tag.Label);
    }
}
