namespace Base.Ui;

/// <summary>One language of a title or a page: <paramref name="Language"/> is an ISO 639-1 code ("de", "en", "ja"); with <paramref name="Audio"/> the language is spoken (the flag alone), without it only subtitles exist (the flag with a small "CC" mark).</summary>
public readonly record struct LanguageFlag(string Language, bool Audio = true);

/// <summary>
/// The languages of something as small flags in a row (the sound of a film in German, subtitles in English): a <see cref="LanguageFlag"/> is a <see cref="Flag"/> of the language's country, 16 px wide by default. A flag alone says the sound is in that language;
/// a flag with a small "CC" mark (<see cref="Ic.Subtitles"/>) says there are subtitles only. The country of a language is chosen here, so an app passes only the language: de gives Germany, en the United Kingdom (the United States, Canada, Australia, New Zealand, Ireland
/// or India when <see cref="Region"/> says so), pt Portugal (Brazil with the region "br"), es Spain (Mexico with "mx"), zh China (Taiwan with "tw", Hong Kong with "hk"), ja Japan, ko Korea and so on; a language with no country in the list (or a code that is none) stands as its quiet
/// upper-case code. A screen reader hears the name of the language and how it is there ("Deutsch (Ton)", "English (Untertitel)": the texts <c>langname.xx</c>, <c>langflags.audio</c>, <c>langflags.subtitles</c>); the flags themselves are decoration.
/// Words of the language are texts of the base; a language without a name text is read as its code. An empty list writes nothing.
/// </summary>
public sealed class LanguageFlags(params LanguageFlag[] items) : IComponent
{
    private static readonly Dictionary<string, string> Country = new(StringComparer.Ordinal)
    {
        ["de"] = "de", ["en"] = "gb", ["ja"] = "jp", ["ko"] = "kr", ["zh"] = "cn", ["fr"] = "fr", ["es"] = "es", ["it"] = "it", ["pt"] = "pt", ["ru"] = "ru", ["nl"] = "nl", ["pl"] = "pl", ["tr"] = "tr",
        ["sv"] = "se", ["da"] = "dk", ["no"] = "no", ["nb"] = "no", ["nn"] = "no", ["fi"] = "fi", ["cs"] = "cz", ["sk"] = "sk", ["hu"] = "hu", ["ro"] = "ro", ["bg"] = "bg", ["el"] = "gr", ["uk"] = "ua", ["he"] = "il",
        ["ar"] = "sa", ["hi"] = "in", ["th"] = "th", ["vi"] = "vn", ["id"] = "id", ["ms"] = "my", ["hr"] = "hr", ["sr"] = "rs", ["sl"] = "si", ["et"] = "ee", ["lv"] = "lv", ["lt"] = "lt", ["is"] = "is",
        ["ta"] = "in", ["te"] = "in", ["bn"] = "bd", ["ur"] = "pk", ["fa"] = "ir", ["fil"] = "ph", ["tl"] = "ph", ["sq"] = "al", ["mk"] = "mk", ["bs"] = "ba", ["ka"] = "ge", ["hy"] = "am",
        ["kn"] = "in", ["ml"] = "in", ["mr"] = "in", ["pa"] = "in", ["gu"] = "in",
    };

    private static readonly HashSet<string> English = new(StringComparer.Ordinal) { "us", "ca", "au", "nz", "ie", "in" };

    /// <summary>The person's region as an ISO 3166-1 alpha-2 code ("us", "br", "mx", "tw"); it decides the country of English, Portuguese, Spanish and Chinese. Null: the language's own country.</summary>
    public string? Region { get; init; }

    /// <summary>The name of each language stands beside its flag, and the row wraps between two languages: for a page with room, where the languages are read and not only recognised.</summary>
    public bool Names { get; init; }

    /// <summary>The width of a flag in pixels (default 16).</summary>
    public int Width { get; init; } = 16;

    /// <summary>The country of a language code, or null when the list has none (a code of two letters that is no language of the list, or no code at all). The region only matters for en, pt, es and zh.</summary>
    public static string? CountryOf(string? language, string? region = null)
    {
        var code = Primary(language);
        var area = (region ?? "").Trim().ToLowerInvariant();
        return code switch
        {
            "en" when English.Contains(area) => area,
            "pt" when area == "br" => area,
            "es" when area == "mx" => area,
            "zh" when area is "tw" or "hk" => area,
            _ => Country.GetValueOrDefault(code),
        };
    }

    /// <summary>The language of a tag in lower case, the part before a region or script ("pt-BR" and "pt_br" give "pt"); the flag and the name are looked up by it.</summary>
    internal static string Primary(string? language)
    {
        var code = (language ?? "").Trim().ToLowerInvariant();
        var at = code.IndexOfAny(['-', '_']);
        return at > 0 ? code[..at] : code;
    }

    public void Write(ref Html h)
    {
        if (items.Length == 0) return;
        h.Open(Tag.Span); h.Class("lang-flags"u8); if (Names) h.Class("named"u8);
        foreach (var item in items)
        {
            var code = Primary(item.Language);
            if (code.Length == 0) continue;
            var key = "langname." + code;
            var name = h.Texts.Has(key) ? h.Plain(key) : code.ToUpperInvariant();
            if (Names) { h.Open(Tag.Span); h.Class("lang-named"u8); }
            h.Open(Tag.Span); h.Class("lang-flag"u8); if (!item.Audio) h.Class("subtitles"u8);
            var how = "langflags.audio";
            if (!item.Audio) how = "langflags.subtitles";
            // beside its name a flag of the sound says nothing more, so only the name is read; the mark of the subtitles is still said
            if (Names && item.Audio) h.Set(Attr.AriaHidden, "true");
            else { h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, how, ("language", name)); }
            if (CountryOf(code, Region) is { } country) new Flag(country) { Width = Width, Label = "" }.Write(ref h);
            else { h.Open(Tag.Span); h.Class("flag-code"u8); h.Text(code.ToUpperInvariant()); h.Close(Tag.Span); }
            if (!item.Audio) Icon.WriteSmall(ref h, Ic.Subtitles, "lang-cc");
            h.Close(Tag.Span);
            if (!Names) continue;
            h.Open(Tag.Span); if (!item.Audio) h.Set(Attr.AriaHidden, "true"); h.Text(name); h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
    }
}
