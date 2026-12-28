namespace DockerApp.Stacks;

/// <summary>The three lists of a service that one thing at a time can be changed in.</summary>
public enum ListField { Ports, Environment, Volumes }

/// <summary>
/// One thing at a time (the settings page): exactly one line of a list is rewritten, added or taken away. Every other line stays byte for byte, comments in front of the line and behind its value too, and the order stays; a quoted value stays quoted.
/// </summary>
public sealed partial class ComposeModel
{
    private Block BlockOf(Service s, ListField field) => field switch { ListField.Ports => s.Ports, ListField.Environment => s.Env, _ => s.Volumes };

    private static string KeyOf(ListField field) => field switch { ListField.Ports => "ports", ListField.Environment => "environment", _ => "volumes" };

    /// <summary>
    /// The file with one item of a list changed. <paramref name="index"/> null: a new one at the end (for the environment the entry is found by <paramref name="name"/>, and the index is not asked). <paramref name="value"/> null: the item goes,
    /// and with the last one its key. Null when the file cannot be changed there (a shape the form does not hold).
    /// </summary>
    public string? WithItem(string service, ListField field, int? index, string? value, string? name = null)
    {
        if (_services.FirstOrDefault(x => x.Name == service) is not { } s) return null;
        var b = BlockOf(s, field);
        if (!b.Editable) return null;
        var environment = field == ListField.Environment;
        var item = environment ? b.Items.FirstOrDefault(i => i.Name == name) : index is { } at && at >= 0 && at < b.Items.Count ? b.Items[at] : null;
        if (value is null && item is null || !environment && index is not null && item is null) return null;
        if (value is { } v && (v.Any(char.IsControl) || v.Length > 4000)) return null;
        var lines = _lines.ToList();
        if (value is null)
        {
            lines.RemoveAt(item!.Line);
            if (b.Items.Count == 1) lines.RemoveAt(b.Key);
        }
        else if (item is not null) lines[item.Line] = Rewritten(b, item, value, environment);
        else
        {
            var indent = b.Present && b.Items.Count > 0 ? b.Indent : new string(' ', s.FieldIndent + s.Unit);
            var map = b.Present && b.Items.Count > 0 ? b.Map : environment;
            var quoted = b.Items.Count > 0 ? ScalarOf(b, b.Items[^1]).Quoted : field == ListField.Ports;
            var line = environment ? EnvLine(b, indent, name!, value, map) : indent + "- " + (quoted ? Quote(value) : Plain(value, false));
            var after = b.Present ? b.Last + 1 : s.End + 1;
            lines.Insert(after, line);
            if (!b.Present) lines.Insert(after, new string(' ', s.FieldIndent) + KeyOf(field) + ":");
        }
        return string.Join(_eol, lines);
    }

    private Scalar ScalarOf(Block b, Item item)
    {
        var line = _lines[item.Line];
        var indent = IndentOf(line);
        var start = (b.Map ? line.IndexOf(':', indent) : indent) + 1;
        while (start < line.Length && line[start] == ' ') start++;
        return Decode(line[start..], start, line, item.Line)!;
    }

    private string Rewritten(Block b, Item item, string value, bool environment)
    {
        var now = ScalarOf(b, item);
        if (b.Map) return (now.Empty ? _lines[item.Line][..(_lines[item.Line].IndexOf(':', IndentOf(_lines[item.Line])) + 1)] + " " : now.Prefix) + Plain(value, now.Quoted) + now.Suffix;
        var whole = environment ? item.Name + "=" + value : value;
        var made = now.Quoted || !(environment ? EnvPlainSafe().IsMatch(whole) : PlainSafe().IsMatch(whole) && !IsAmbiguous(whole)) ? Quote(whole) : whole;
        return now.Prefix + made + now.Suffix;
    }

    // ---- the storage places of the file itself (the top-level `volumes:`)

    private int TopVolumesLine() => _lines.FindIndex(l => l.StartsWith("volumes:", StringComparison.Ordinal));

    private List<int> ChildrenOfTop(int key) =>
        [.. Enumerable.Range(key + 1, _lines.Count - key - 1).TakeWhile(i => !Content(_lines[i]) || IndentOf(_lines[i]) > 0).Where(i => Content(_lines[i]))];

    /// <summary>The names the file declares under its top-level <c>volumes:</c>: the storage places of its own.</summary>
    public IReadOnlyList<string> OwnPlaces()
    {
        var key = TopVolumesLine();
        if (key < 0) return [];
        var children = ChildrenOfTop(key);
        if (children.Count == 0) return [];
        var indent = IndentOf(_lines[children[0]]);
        return [.. children.Where(i => IndentOf(_lines[i]) == indent).Select(i => KeyLine().Match(_lines[i].Trim())).Where(m => m.Success).Select(m => m.Groups[1].Value)];
    }

    /// <summary>The file with the storage place declared at the top; the same text when it is declared already; null when the file writes its places in a form the reader does not add to.</summary>
    public string? Declare(string place)
    {
        if (OwnPlaces().Contains(place)) return string.Join(_eol, _lines);
        var lines = _lines.ToList();
        var key = TopVolumesLine();
        if (key >= 0)
        {
            var value = CutComment(" " + _lines[key]["volumes:".Length..]).Trim();
            if (value.Length > 0 && value != "{}") return null;
            if (value == "{}") lines[key] = "volumes:";
            var children = ChildrenOfTop(key);
            lines.Insert((children.Count > 0 ? children[^1] : key) + 1, new string(' ', children.Count > 0 ? IndentOf(_lines[children[0]]) : 2) + place + ":");
        }
        else
        {
            var end = lines.FindLastIndex(l => !Blank(l)) + 1;
            var indent = _services.Count > 0 ? Math.Max(2, _services[0].Unit) : 2;
            lines.InsertRange(end, ["", "volumes:", new string(' ', indent) + place + ":"]);
        }
        return string.Join(_eol, lines);
    }
}

public sealed partial class ComposeModel
{
    /// <summary>The line (1-based) a service starts on, or 0.</summary>
    public int LineOf(string service) => _services.FirstOrDefault(s => s.Name == service) is { } s ? s.Start + 1 : 0;
}
