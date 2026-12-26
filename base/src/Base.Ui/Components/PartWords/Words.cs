namespace Base.Ui;

/// <summary>
/// One piece of a line a part writes when the line is several texts joined (a title that is two changes, a line "actor · kind · result"): a text key (with the words of the data in it), a plural key with a count, or a plain
/// text that comes from data (encoded when written). A struct, so a line of pieces is one array the page owns and the writer allocates nothing for it (design 5.1). The page's <c>Define</c> has no text set, so a piece
/// names its text by key instead of the page building a string.
/// </summary>
public readonly record struct Words
{
    private readonly string? _key;
    private readonly (string Name, string Value)[]? _values;
    private readonly int _count;
    private readonly bool _plural;
    private readonly string? _text;
    private readonly Words[]? _parts;
    private readonly string? _separator;

    private Words(string? key, (string Name, string Value)[]? values, int count, bool plural, string? text, Words[]? parts = null, string? separator = null)
    { _key = key; _values = values; _count = count; _plural = plural; _text = text; _parts = parts; _separator = separator; }

    /// <summary>A text key of the person's language; with <paramref name="values"/> the <c>{name}</c> places of the text are filled in, each value encoded.</summary>
    public static Words Key(string key, params (string Name, string Value)[] values) => new(key, values.Length == 0 ? null : values, 0, false, null);

    /// <summary>A text that depends on a number: <c>key.one</c> for 1, else <c>key.other</c> (<c>{n}</c> is the number), as <c>Html.Plural</c>.</summary>
    public static Words Count(string pluralKey, int n) => new(pluralKey, null, n, true, null);

    /// <summary>Words of the data (a name, an actor): a plain text, encoded when written.</summary>
    public static Words Data(string text) => new(null, null, 0, false, text);

    /// <summary>Several pieces as one, with <paramref name="separator"/> (plain text, encoded when written) between them: a reason joined with "; ", a line joined with " · ". Where a part takes one <see cref="Words"/>, this is how it gets several.</summary>
    public static Words Join(string separator, params Words[] parts) => new(null, null, 0, false, null, parts, separator);

    /// <summary>Whether both say the same: the values and pieces are compared one by one (the record's own equality compares the arrays by their reference).</summary>
    internal bool Same(in Words other)
    {
        if (_key != other._key || _plural != other._plural || _count != other._count || _text != other._text || _separator != other._separator) return false;
        if (!(_values ?? []).AsSpan().SequenceEqual(other._values ?? [])) return false;
        var mine = _parts ?? [];
        var theirs = other._parts ?? [];
        if (mine.Length != theirs.Length) return false;
        for (var i = 0; i < mine.Length; i++)
            if (!mine[i].Same(theirs[i])) return false;
        return true;
    }

    internal void Write(ref Html h)
    {
        if (_parts is not null) { WriteAll(ref h, _parts, _separator ?? Separator); return; }
        if (_key is null) { if (_text is not null) h.Text(_text); }
        else if (_plural) h.Plural(_key, _count);
        else if (_values is { Length: > 0 }) h.T(_key, _values);
        else h.T(_key);
    }

    /// <summary>The separator of a list of pieces unless another is given.</summary>
    public const string Separator = " · ";

    /// <summary>Writes the pieces one after the other with <paramref name="separator"/> (" · " unless given) between them; nothing is allocated.</summary>
    internal static void WriteAll(ref Html h, Words[] parts, string separator = Separator)
    {
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) h.Text(separator);
            parts[i].Write(ref h);
        }
    }
}
