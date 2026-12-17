using Npgsql;

namespace Base.Data;

/// <summary>
/// A select list written once and read by name (decision 811). A reader that counts positions (<c>r.GetString(13)</c>) reads the wrong
/// column without an error as soon as a column is added before it; a reader that asks the list (<c>r.GetString(C["note"])</c>) still reads
/// the right one. Columns a query adds after the list start at <see cref="Count"/>.
/// <code>
/// static readonly SqlColumns C = new("id, name, b.note, exists (select 1 from lines l where l.item_id = b.id) as has_lines");
/// static readonly int Note = C["note"], HasLines = C["has_lines"];
/// ... $"select {C}, count(*) over () from items b where ..." ... r.GetString(Note), r.GetBoolean(HasLines), r.GetInt64(C.Count)
/// </code>
/// The name of an entry is its alias (<c>... as name</c>), else the last part of a plain column (<c>b.note</c> is <c>note</c>); an expression
/// without an alias is refused, so every entry can be asked for. The list is checked when the type that holds it is loaded: a name twice,
/// an entry without a name, or (with <c>count</c>) a length other than the readers expect fails every test that touches the store.
/// </summary>
public sealed class SqlColumns
{
    private readonly Dictionary<string, int> _at;

    /// <param name="list">The select list, as it goes into the SQL.</param>
    /// <param name="count">Optional: the number of entries the readers were written for. A reader that still counts positions pins it here,
    /// so a column added to the list without its readers fails at once instead of shifting them.</param>
    public SqlColumns(string list, int? count = null)
    {
        Sql = list.Trim();
        var names = new List<string>();
        foreach (var entry in Split(Sql)) names.Add(NameOf(entry));
        if (count is { } n && n != names.Count)
            throw new InvalidOperationException($"The column list has {names.Count} entries, its readers were written for {n}: change the readers with the list ({Sql}).");
        _at = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < names.Count; i++)
            if (!_at.TryAdd(names[i], i)) throw new InvalidOperationException($"The column list names \"{names[i]}\" twice: give one an alias ({Sql}).");
        Names = names;
    }

    /// <summary>The list as written, for the SQL; also what the object gives in an interpolated string.</summary>
    public string Sql { get; }

    /// <summary>The names of the entries, in their order.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The number of entries: the position of the first column a query adds after the list.</summary>
    public int Count => Names.Count;

    /// <summary>The position of the entry with this name; an unknown name throws with the names there are.</summary>
    public int this[string name] => _at.TryGetValue(name, out var i) ? i
        : throw new KeyNotFoundException($"The column list has no \"{name}\" (it has {string.Join(", ", Names)}).");

    public override string ToString() => Sql;

    /// <summary>
    /// Checks a row of a query made with this list against it: the first <see cref="Count"/> columns must carry the list's names in its order.
    /// For a test that runs the store's query once; it finds a list whose alias and SQL disagree.
    /// </summary>
    public void Check(NpgsqlDataReader r)
    {
        if (r.FieldCount < Count) throw new InvalidOperationException($"The row has {r.FieldCount} columns, the list {Count}.");
        for (var i = 0; i < Count; i++)
            if (!string.Equals(r.GetName(i), Names[i], StringComparison.Ordinal))
                throw new InvalidOperationException($"Column {i} of the row is \"{r.GetName(i)}\", the list says \"{Names[i]}\".");
    }

    /// <summary>The entries of a select list: split at the commas outside brackets and quotes.</summary>
    internal static List<string> Split(string list)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        var quote = '\0';
        for (var i = 0; i < list.Length; i++)
        {
            var c = list[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            switch (c)
            {
                case '\'' or '"': quote = c; break;
                case '(' or '[': depth++; break;
                case ')' or ']': depth--; break;
                case ',' when depth == 0: parts.Add(list[start..i].Trim()); start = i + 1; break;
            }
        }
        parts.Add(list[start..].Trim());
        if (parts.Any(p => p.Length == 0)) throw new InvalidOperationException($"The column list has an empty entry ({list}).");
        return parts;
    }

    /// <summary>The name PostgreSQL gives an entry: its alias, or the last part of a plain column. Anything else must have an alias.</summary>
    internal static string NameOf(string entry)
    {
        var words = entry.Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        // the entry was split outside brackets and ends in a plain word, so a trailing "as name" is never the "as" of a cast(x as int)
        if (words.Length >= 3 && words[^2].Equals("as", StringComparison.OrdinalIgnoreCase) && IsName(words[^1])) return words[^1].ToLowerInvariant();
        if (words.Length == 1 && words[0].Split('.') is var dotted && dotted.All(IsName)) return dotted[^1].ToLowerInvariant();
        throw new InvalidOperationException($"The column list entry \"{entry}\" has no name: write it as \"... as name\".");
    }

    private static bool IsName(string w) => w.Length > 0 && (char.IsAsciiLetter(w[0]) || w[0] == '_') && w.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
