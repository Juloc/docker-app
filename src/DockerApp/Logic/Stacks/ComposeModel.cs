using System.Text;
using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>A name with its value in the environment of a service. <c>Value</c> null: no value in the file (<c>KEY</c> alone) or, in an edit, "keep the value the file has".</summary>
public sealed record EnvEntry(string Name, string? Value);

/// <summary>A field of a service as the form shows it: its value (empty when the file has none) and whether the form may change it. A field the parser cannot read to the last character is not editable: it stays in the text view.</summary>
public sealed record Field<T>(T Value, bool Editable);

/// <summary>One service as the form sees it. Everything else in the service (healthcheck, command, networks, labels, ...) is not in the model and stays as it is in the text.</summary>
public sealed record ServiceModel(string Name, Field<string> Image, Field<string> Restart, Field<IReadOnlyList<string>> Ports, Field<IReadOnlyList<EnvEntry>> Environment, Field<IReadOnlyList<string>> Volumes);

/// <summary>What the form wants for one service: a field left null is not touched.</summary>
public sealed record ServiceEdit(string Name, string? Image = null, string? Restart = null, IReadOnlyList<string>? Ports = null, IReadOnlyList<EnvEntry>? Environment = null, IReadOnlyList<string>? Volumes = null);

/// <summary>A named volume mounted in a service: the volume's name in the file, the folder in the container and, in the long form, the folder of the volume that is shown there (null for the whole volume).</summary>
public sealed record VolumeMount(string Source, string Target, string? Subpath);

/// <summary>The outcome of reading a file: the model, or why the form cannot be offered (a code; the text view always can).</summary>
public sealed record ModelResult(ComposeModel? Model, string? Why);

/// <summary>The outcome of an edit: the new text, or the field (as the form names it, <c>image</c>, <c>ports</c>, ...) and a code of what is wrong with it.</summary>
public sealed record EditResult(string? Text, string? Service = null, string? Field = null, string? Code = null);

/// <summary>
/// The Compose file as a form (decision 58, 72). PURE and deliberately small: it reads the subset of YAML that Compose files are written in (block mappings and block lists, plain and quoted scalars, comments) and understands, per service, the image, the restart rule, the ports,
/// the environment and the volumes. The text is the truth and is never rebuilt from the model: an edit changes the lines of the fields that were touched and nothing else, so every other key, every comment and every blank line stays as the person wrote it, and a form
/// that changed nothing writes the same text byte for byte. A file the parser cannot read to the last character is refused with a reason (<see cref="ModelResult.Why"/>: anchors and aliases, tags, several documents, tabs, a scalar over several lines, flow
/// collections that span lines, an indentation it cannot follow); a field of a service in a shape the form does not hold (a port in the long form, a list written in brackets) is read-only, and only the text view changes it. Never a guess.
/// </summary>
public sealed partial class ComposeModel
{
    public const int MaxLines = 5000;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]*$")] private static partial Regex ServiceName();
    [GeneratedRegex(@"^([A-Za-z0-9_.-]+):(?:\s+(.*))?$")] private static partial Regex KeyLine();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]*$")] private static partial Regex EnvName();
    [GeneratedRegex(@"(?:^|\s)[&*][A-Za-z0-9_]|<<:|(?:^|\s)!")] private static partial Regex Forbidden();
    [GeneratedRegex(@"(?::|-)\s+[|>][+\-0-9]{0,2}\s*(?:#.*)?$")] private static partial Regex BlockStart();
    [GeneratedRegex(@"^(no|always|unless-stopped|on-failure(:[0-9]{1,4})?)$")] private static partial Regex RestartRule();
    [GeneratedRegex(@"^[A-Za-z0-9_./@+-][A-Za-z0-9_./:@+=-]*$")] private static partial Regex PlainSafe();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]*=[A-Za-z0-9_./:@+=,-]*$")] private static partial Regex EnvPlainSafe();
    [GeneratedRegex(@"(?i)(PASSWORD|PASSWD|SECRET|TOKEN|KEY|CREDENTIAL|PRIVATE)")] private static partial Regex SecretWord();

    private static readonly string[] Ambiguous = ["y", "n", "yes", "no", "true", "false", "on", "off", "null", "~"];

    // ---- what the parser keeps of the lines

    private sealed class Scalar
    {
        public int Line;
        public string Prefix = "";      // the line up to the value
        public string Suffix = "";      // what follows the value (spaces and a comment)
        public string Decoded = "";
        public bool Quoted;
        public bool Empty;              // `key:` with no value
    }

    private sealed class Item
    {
        public int Lead, Line;          // the first line that belongs to it (comments in front) and its own line
        public string Indent = "";
        public string Value = "";       // the decoded scalar (a list), or the value (an environment map: Name is the key)
        public string Name = "";
        public string? EnvValue;
    }

    private sealed class Block
    {
        public bool Editable = true, Present;
        public int Key, Last;           // the key line and the last line of the block
        public string Indent = "";      // the indent of the items
        public bool Map;                // an environment written as a map
        public List<Item> Items = [];
    }

    private sealed class Service
    {
        public string Name = "";
        public int Start, End;          // the key line and the last content line
        public int FieldIndent, Unit = 2;
        public Scalar? Image, Restart;
        public bool ImageEditable = true, RestartEditable = true;
        public Block Ports = new(), Env = new(), Volumes = new();
    }

    private readonly List<string> _lines;
    private readonly string _eol;
    private readonly List<Service> _services = [];

    private ComposeModel(List<string> lines, string eol) { _lines = lines; _eol = eol; }

    public IReadOnlyList<ServiceModel> Services => [.. _services.Select(Model)];

    /// <summary>The text of one service as the file has it, without comments and empty lines and without trailing blanks: what two versions are compared by (<see cref="ComposeDiff"/>). Null when the file has no such service.</summary>
    public string? ServiceBlock(string name) =>
        _services.FirstOrDefault(s => s.Name == name) is { } s
            ? string.Join('\n', Enumerable.Range(s.Start, s.End - s.Start + 1).Where(i => Content(_lines[i])).Select(i => _lines[i].TrimEnd()))
            : null;

    public static bool IsSecretName(string name) => SecretWord().IsMatch(name);

    [GeneratedRegex(@"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+(:[0-9]+)?$")] private static partial Regex HostOrVersion();

    /// <summary>
    /// Whether an environment entry holds a secret: by its name, or by the look of its value (decision 259): a password under a name that does not say so (<c>APP_OWNER</c>) is one all the same. Long and mixed, no path, no address, no
    /// host name, no reference. A wrong yes costs nothing: the value is dots and stands in .env.
    /// </summary>
    public static bool IsSecret(string name, string? value)
    {
        if (IsSecretName(name)) return true;
        if (value is not { Length: >= 16 } v || v[0] == '/' || v.Contains("://", StringComparison.Ordinal) || v.StartsWith("${", StringComparison.Ordinal) || HostOrVersion().IsMatch(v)) return false;
        var kinds = (v.Any(char.IsAsciiLetterLower) ? 1 : 0) + (v.Any(char.IsAsciiLetterUpper) ? 1 : 0) + (v.Any(char.IsAsciiDigit) ? 1 : 0) + (v.Any(c => !char.IsAsciiLetterOrDigit(c)) ? 1 : 0);
        return kinds >= (v.Length >= 24 ? 2 : 3);
    }

    /// <summary>The values of the environment that are secrets by <see cref="IsSecret"/>, as they arrive and as the file may write them (<c>$$</c>, quoted): what a mask has to find in the text.</summary>
    public static IEnumerable<string> SecretValues(string compose)
    {
        if (Parse(compose).Model is not { } model) yield break;
        foreach (var item in model._services.SelectMany(s => s.Env.Items))
        {
            if (item.EnvValue is not { Length: > 0 } v || v.StartsWith("${", StringComparison.Ordinal) || !IsSecret(item.Name, v)) continue;
            yield return v;
            yield return Shown(v);
            var quoted = Quote(v);
            yield return quoted[1..^1];
        }
    }

    /// <summary>
    /// The named volumes a service mounts, read only (never edited): the short form <c>source:/target[:mode]</c> and the long form with <c>type: volume</c>, <c>source</c>, <c>target</c> and an optional <c>volume.subpath</c>. A mount the reader cannot follow is left out,
    /// so a caller that needs one finds none instead of a guess.
    /// </summary>
    public IReadOnlyList<VolumeMount> Mounts(string service)
    {
        var s = _services.FirstOrDefault(x => x.Name == service);
        if (s is null || !s.Volumes.Present) return [];
        var content = Enumerable.Range(s.Volumes.Key + 1, s.Volumes.Last - s.Volumes.Key).Where(i => Content(_lines[i])).ToList();
        if (content.Count == 0) return [];
        var indent = IndentOf(_lines[content[0]]);
        var result = new List<VolumeMount>();
        var at = 0;
        while (at < content.Count)
        {
            var first = content[at];
            var line = _lines[first];
            var t = line.TrimStart();
            var from = at;
            var next = at + 1;
            while (next < content.Count && IndentOf(_lines[content[next]]) > indent) next++;
            at = next;
            if (IndentOf(line) != indent || !t.StartsWith("- ", StringComparison.Ordinal)) continue;
            var rest = t[2..].TrimStart();
            var start = line.Length - rest.Length;
            var body = Decode(rest, start, line, first);
            if (body is not null)
            {
                var parts = body.Decoded.Split(':');
                if (parts.Length is 2 or 3 && parts[0].Length > 0 && !parts[0].StartsWith('/') && !parts[0].StartsWith('.') && parts[1].StartsWith('/')) result.Add(new VolumeMount(parts[0], parts[1], null));
                continue;
            }
            // the long form: the first key is on the dash's line, the others stand at the same column
            var column = start;
            string? type = null, source = null, target = null, subpath = null;
            var inVolume = false;
            var rows = new List<(int Indent, string Text, int Line)> { (column, rest, first) };
            rows.AddRange(content.Skip(from + 1).Take(next - from - 1).Select(i => (IndentOf(_lines[i]), _lines[i].Trim(), i)));
            foreach (var (ind, text, row) in rows)
            {
                var m = KeyLine().Match(text);
                if (!m.Success) continue;
                var key = m.Groups[1].Value;
                if (ind == column)
                {
                    inVolume = key == "volume";
                    if (key is "type" or "source" or "target" && Decode(m.Groups[2].Value, 0, _lines[row], row) is { Empty: false } v)
                        switch (key) { case "type": type = v.Decoded; break; case "source": source = v.Decoded; break; default: target = v.Decoded; break; }
                }
                else if (inVolume && key == "subpath" && Decode(m.Groups[2].Value, 0, _lines[row], row) is { Empty: false } p) subpath = p.Decoded;
            }
            if (type == "volume" && source is not null && target is not null) result.Add(new VolumeMount(source, target, subpath));
        }
        return result;
    }

    private static ServiceModel Model(Service s) => new(s.Name,
        new(s.Image?.Decoded ?? "", s.ImageEditable), new(s.Restart?.Decoded ?? "", s.RestartEditable),
        new([.. s.Ports.Items.Select(i => i.Value)], s.Ports.Editable), new([.. s.Env.Items.Select(i => new EnvEntry(i.Name, i.EnvValue))], s.Env.Editable), new([.. s.Volumes.Items.Select(i => i.Value)], s.Volumes.Editable));

    // ---- reading

    private static bool Blank(string line) => line.AsSpan().Trim().IsEmpty;
    private static bool Comment(string line) => line.AsSpan().TrimStart().StartsWith("#");
    private static bool Content(string line) => !Blank(line) && !Comment(line);
    private static int IndentOf(string line) { var n = 0; while (n < line.Length && line[n] == ' ') n++; return n; }

    /// <summary>Reads a file. Never throws for what is in the text: a file it cannot hold gives a reason.</summary>
    public static ModelResult Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new(null, "empty");
        var crlf = text.Contains("\r\n", StringComparison.Ordinal);
        if (crlf && text.Replace("\r\n", "", StringComparison.Ordinal).Contains('\r')) return new(null, "mixed_eol");
        if (!crlf && text.Contains('\r')) return new(null, "mixed_eol");
        var eol = crlf ? "\r\n" : "\n";
        var lines = text.Split(eol).ToList();
        if (lines.Count > MaxLines) return new(null, "too_long");
        var model = new ComposeModel(lines, eol);
        var why = model.Scan() ?? model.Structure();
        return why is null ? new(model, null) : new(null, why);
    }

    /// <summary>The checks of the whole text: what the parser does not read must not be able to change what it does read. Block scalars (a command written with a bar) are skipped as the body they are.</summary>
    private string? Scan()
    {
        var block = -1;
        var seenContent = false;
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            if (Blank(line)) continue;
            var indent = IndentOf(line);
            if (line.Length > indent && line[indent] == '\t' || line.AsSpan(0, indent).Contains('\t')) return "tabs";
            if (block >= 0) { if (indent > block) continue; block = -1; }
            if (Comment(line)) continue;
            var t = line.Trim();
            if (t == "---") { if (seenContent) return "multi_document"; continue; }
            if (t == "..." || t.StartsWith("--- ", StringComparison.Ordinal)) return "multi_document";
            seenContent = true;
            if (Forbidden().IsMatch(CutComment(t))) return "anchors_or_tags";
            if (Open(t)) return "multi_line";
            if (BlockStart().IsMatch(t)) block = indent;
        }
        return null;
    }

    /// <summary>The line without a trailing comment, naively (a quote that holds ` #` only makes the check stricter).</summary>
    private static string CutComment(string t)
    {
        var at = t.IndexOf(" #", StringComparison.Ordinal);
        return at >= 0 ? t[..at] : t;
    }

    /// <summary>True when a quoted scalar or a flow collection is left open at the end of the line: it spans lines, and this parser does not follow it.</summary>
    private static bool Open(string t)
    {
        var depth = 0;
        for (var i = 0; i < t.Length; i++)
        {
            var ch = t[i];
            var atTokenStart = i == 0 || t[i - 1] is ' ' or '[' or '{' or ',';
            if (ch == '#' && (i == 0 || t[i - 1] == ' ')) return depth != 0;
            if ((ch == '"' || ch == '\'') && atTokenStart)
            {
                var j = i + 1;
                var closed = false;
                for (; j < t.Length; j++)
                {
                    if (ch == '"' && t[j] == '\\') { j++; continue; }
                    if (t[j] == ch) { if (ch == '\'' && j + 1 < t.Length && t[j + 1] == '\'') { j++; continue; } closed = true; break; }
                }
                if (!closed) return true;
                i = j;
                continue;
            }
            if (ch is '[' or '{' && atTokenStart) depth++;
            else if (ch is ']' or '}' && depth > 0) depth--;
        }
        return depth != 0;
    }

    private string? Structure()
    {
        var top = Enumerable.Range(0, _lines.Count).Where(i => Content(_lines[i]) && IndentOf(_lines[i]) == 0 && _lines[i].Trim() != "---").ToList();
        var starts = top.Where(i => _lines[i].StartsWith("services:", StringComparison.Ordinal)).ToList();
        if (starts.Count == 0) return "no_services";
        if (starts.Count > 1) return "duplicate_key";
        var from = starts[0];
        if (!string.IsNullOrWhiteSpace(CutComment(_lines[from][9..]))) return "services_shape";
        var after = top.FirstOrDefault(i => i > from, _lines.Count);
        var body = Enumerable.Range(from + 1, after - from - 1).Where(i => Content(_lines[i])).ToList();
        if (body.Count == 0) return "services_shape";
        var n1 = IndentOf(_lines[body[0]]);
        Service? current = null;
        foreach (var i in body)
        {
            var indent = IndentOf(_lines[i]);
            if (indent < n1) return "odd_indent";
            if (indent == n1)
            {
                var m = Regex.Match(_lines[i].Trim(), @"^([^:\s]+):\s*(?:#.*)?$");
                if (!m.Success || !ServiceName().IsMatch(m.Groups[1].Value)) return "services_shape";
                if (_services.Any(s => s.Name == m.Groups[1].Value)) return "duplicate_key";
                _services.Add(current = new Service { Name = m.Groups[1].Value, Start = i, End = i });
                continue;
            }
            if (current is null) return "services_shape";
            current.End = i;
        }
        foreach (var s in _services)
            if (ReadService(s, n1) is { } why) return why;
        return null;
    }

    private string? ReadService(Service s, int n1)
    {
        var inside = Enumerable.Range(s.Start + 1, s.End - s.Start).Where(i => Content(_lines[i])).ToList();
        if (inside.Count == 0) return null;
        var n2 = IndentOf(_lines[inside[0]]);
        s.FieldIndent = n2;
        s.Unit = Math.Max(2, n2 - n1);
        // the keys at the indent of the first line; a list at the same indent belongs to the key before it
        var keys = new List<(string Key, int Line, int Last)>();
        foreach (var i in inside)
        {
            var indent = IndentOf(_lines[i]);
            if (indent < n2) return "odd_indent";
            if (indent > n2) { keys[^1] = keys[^1] with { Last = i }; continue; }
            var t = _lines[i].Trim();
            if (t == "-" || t.StartsWith("- ", StringComparison.Ordinal))
            {
                if (keys.Count == 0) return "services_shape";
                keys[^1] = keys[^1] with { Last = i };
                continue;
            }
            var m = KeyLine().Match(t);
            if (!m.Success) return "services_shape";
            if (keys.Any(k => k.Key == m.Groups[1].Value)) return "duplicate_key";
            keys.Add((m.Groups[1].Value, i, i));
        }
        foreach (var (key, line, last) in keys)
        {
            switch (key)
            {
                case "image": (s.Image, s.ImageEditable) = ReadScalar(line, last); break;
                case "restart": (s.Restart, s.RestartEditable) = ReadScalar(line, last); break;
                case "ports": s.Ports = ReadList(line, last, false); break;
                case "volumes": s.Volumes = ReadList(line, last, false); break;
                case "environment": s.Env = ReadList(line, last, true); break;
            }
        }
        return null;
    }

    /// <summary>The text of the value that follows <c>key:</c> and where it starts in the line.</summary>
    private (string Text, int Start) ValueOf(int line)
    {
        var text = _lines[line];
        var colon = text.IndexOf(':', IndentOf(text));
        var start = colon + 1;
        while (start < text.Length && text[start] == ' ') start++;
        return (text[start..], start);
    }

    private (Scalar? Value, bool Editable) ReadScalar(int line, int last)
    {
        var (rest, start) = ValueOf(line);
        var scalar = Decode(rest, start, _lines[line], line);
        if (scalar is null || last != line) return (scalar, false);
        return (scalar, true);
    }

    /// <summary>One scalar after a key or a dash: plain, "double" or 'single' quoted. Null for anything else (a flow collection, a block scalar, an anchor, a mapping written in one line, an escape other than \" and \\).</summary>
    private static Scalar? Decode(string rest, int start, string line, int index)
    {
        var s = new Scalar { Line = index, Prefix = line[..start] };
        if (rest.Length == 0 || rest[0] == '#') { s.Empty = true; s.Suffix = rest; return s; }
        var first = rest[0];
        if (first == '"')
        {
            var sb = new StringBuilder();
            var i = 1;
            for (; i < rest.Length; i++)
            {
                if (rest[i] == '\\')
                {
                    if (i + 1 < rest.Length && rest[i + 1] is '"' or '\\' or '/') { sb.Append(rest[i + 1]); i++; continue; }
                    return null;
                }
                if (rest[i] == '"') break;
                sb.Append(rest[i]);
            }
            if (i >= rest.Length) return null;
            var tail = rest[(i + 1)..];
            if (tail.Trim().Length > 0 && !(tail.TrimStart().StartsWith('#') && tail.StartsWith(' '))) return null;
            s.Decoded = sb.ToString(); s.Quoted = true; s.Suffix = tail;
            return s;
        }
        if (first == '\'')
        {
            var sb = new StringBuilder();
            var i = 1;
            for (; i < rest.Length; i++)
            {
                if (rest[i] == '\'') { if (i + 1 < rest.Length && rest[i + 1] == '\'') { sb.Append('\''); i++; continue; } break; }
                sb.Append(rest[i]);
            }
            if (i >= rest.Length) return null;
            var tail = rest[(i + 1)..];
            if (tail.Trim().Length > 0 && !(tail.TrimStart().StartsWith('#') && tail.StartsWith(' '))) return null;
            s.Decoded = sb.ToString(); s.Quoted = true; s.Suffix = tail;
            return s;
        }
        if ("[{|>&*!%@`?".Contains(first) || rest.StartsWith("- ", StringComparison.Ordinal)) return null;
        var at = rest.IndexOf(" #", StringComparison.Ordinal);
        var token = (at >= 0 ? rest[..at] : rest).TrimEnd();
        if (token.Contains(": ", StringComparison.Ordinal) || token.EndsWith(':')) return null;
        s.Decoded = token;
        s.Suffix = rest[token.Length..];
        return s;
    }

    private Block ReadList(int keyLine, int last, bool environment)
    {
        var b = new Block { Present = true, Key = keyLine, Last = last };
        var (rest, _) = ValueOf(keyLine);
        if (CutComment(" " + rest).Trim().Length > 0) { b.Editable = false; return b; }
        var content = Enumerable.Range(keyLine + 1, last - keyLine).Where(i => Content(_lines[i])).ToList();
        if (content.Count == 0) { b.Last = keyLine; return b; }
        b.Map = environment && !_lines[content[0]].TrimStart().StartsWith('-');
        var indent = IndentOf(_lines[content[0]]);
        b.Indent = new string(' ', indent);
        var lead = keyLine + 1;
        foreach (var i in content)
        {
            var line = _lines[i];
            if (IndentOf(line) != indent) { b.Editable = false; return b; }
            var item = new Item { Lead = lead, Line = i, Indent = b.Indent };
            lead = i + 1;
            if (b.Map)
            {
                var m = Regex.Match(line.TrimStart(), @"^([A-Za-z_][A-Za-z0-9_.-]*):(?:\s+(.*))?$");
                if (!m.Success) { b.Editable = false; return b; }
                var colon = line.IndexOf(':', indent);
                var start = colon + 1;
                while (start < line.Length && line[start] == ' ') start++;
                var scalar = Decode(line[start..], start, line, i);
                if (scalar is null) { b.Editable = false; return b; }
                item.Name = m.Groups[1].Value;
                item.EnvValue = scalar.Empty ? null : scalar.Decoded;
                item.Value = scalar.Decoded;
            }
            else
            {
                var t = line.TrimStart();
                if (t != "-" && !t.StartsWith("- ", StringComparison.Ordinal)) { b.Editable = false; return b; }
                var start = indent + 1;
                while (start < line.Length && line[start] == ' ') start++;
                var scalar = Decode(line[start..], start, line, i);
                if (scalar is null || scalar.Empty) { b.Editable = false; return b; }
                item.Value = scalar.Decoded;
                if (environment)
                {
                    var eq = scalar.Decoded.IndexOf('=');
                    item.Name = eq < 0 ? scalar.Decoded : scalar.Decoded[..eq];
                    item.EnvValue = eq < 0 ? null : scalar.Decoded[(eq + 1)..];
                    if (!EnvName().IsMatch(item.Name)) { b.Editable = false; return b; }
                }
            }
            b.Items.Add(item);
        }
        if (environment && b.Items.Select(i => i.Name).Distinct().Count() != b.Items.Count) b.Editable = false;
        b.Last = b.Items[^1].Line;
        return b;
    }

    // ---- writing

    private static bool IsAmbiguous(string v) => Ambiguous.Contains(v.ToLowerInvariant()) || Regex.IsMatch(v, @"^[0-9._+:-]+$|^0[xob]");

    private static string Quote(string v) => "\"" + v.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>A scalar after a key: plain when it is plain beyond doubt, else in double quotes.</summary>
    private static string Plain(string v, bool keepQuoted) => !keepQuoted && PlainSafe().IsMatch(v) && !IsAmbiguous(v) ? v : Quote(v);

    private static bool Clean(string v) => v.Length > 0 && v.Length <= 2000 && !v.Any(char.IsControl) && v == v.Trim();

    /// <summary>
    /// Applies what the form wants. Only the lines of a touched field change; a field whose list is equal to what the file has is left alone, and the items of a list that stay keep their own lines (their comments too).
    /// A wrong value answers with its service and field and a code, and nothing is changed.
    /// </summary>
    public EditResult Apply(IReadOnlyList<ServiceEdit> edits)
    {
        var splices = new List<(int At, int Remove, List<string> Lines)>();
        foreach (var edit in edits)
        {
            var s = _services.FirstOrDefault(x => x.Name == edit.Name);
            if (s is null) return new(null, edit.Name, null, "unknown_service");
            var inserts = new List<string>();
            if (edit.Image is not null && EditScalar(s, edit, "image", s.Image, s.ImageEditable, edit.Image, splices, inserts) is { } e1) return e1;
            if (edit.Restart is not null && EditScalar(s, edit, "restart", s.Restart, s.RestartEditable, edit.Restart, splices, inserts) is { } e2) return e2;
            if (edit.Ports is not null && Items(s, edit.Name, "ports", s.Ports, edit.Ports.Select(p => new EnvEntry(p, null)).ToList(), false, splices, inserts) is { } e3) return e3;
            if (edit.Environment is not null && Items(s, edit.Name, "environment", s.Env, edit.Environment.ToList(), true, splices, inserts) is { } e4) return e4;
            if (edit.Volumes is not null && Items(s, edit.Name, "volumes", s.Volumes, edit.Volumes.Select(p => new EnvEntry(p, null)).ToList(), false, splices, inserts) is { } e5) return e5;
            if (inserts.Count > 0) splices.Add((s.End + 1, 0, inserts));
        }
        if (splices.Count == 0) return new(string.Join(_eol, _lines));
        var result = _lines.ToList();
        foreach (var (at, remove, lines) in splices.OrderByDescending(x => x.At))
        {
            result.RemoveRange(at, remove);
            result.InsertRange(at, lines);
        }
        return new(string.Join(_eol, result));
    }

    private EditResult? EditScalar(Service s, ServiceEdit edit, string field, Scalar? now, bool editable, string wanted, List<(int, int, List<string>)> splices, List<string> inserts)
    {
        if (!editable) return new(null, s.Name, field, "not_editable");
        wanted = wanted.Trim();
        if (field == "image" && (wanted.Length == 0 || wanted.Length > 255 || wanted.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))) return new(null, s.Name, field, wanted.Length == 0 ? "required" : "invalid");
        if (field == "restart" && wanted.Length > 0 && !RestartRule().IsMatch(wanted)) return new(null, s.Name, field, "invalid");
        if ((now?.Decoded ?? "") == wanted) return null;
        if (now is null)
        {
            if (wanted.Length > 0) inserts.Add(new string(' ', s.FieldIndent) + field + ": " + Plain(wanted, false));
            return null;
        }
        if (wanted.Length == 0) { splices.Add((now.Line, 1, [])); return null; }
        splices.Add((now.Line, 1, [now.Prefix + Plain(wanted, now.Quoted) + now.Suffix]));
        return null;
    }

    private string EnvLine(Block b, string indent, string name, string? value, bool map) =>
        map ? indent + name + ": " + Quote(value ?? "")
            : indent + "- " + (value is null ? name : EnvPlainSafe().IsMatch(name + "=" + value) ? name + "=" + value : Quote(name + "=" + value));

    private EditResult? Items(Service s, string service, string field, Block b, List<EnvEntry> wanted, bool environment, List<(int, int, List<string>)> splices, List<string> inserts)
    {
        if (!b.Editable) return new(null, service, field, "not_editable");
        // what each wanted item comes to: the value (an environment entry without a value keeps the file's)
        var resolved = new List<(string Name, string? Value, string Key)>();
        foreach (var w in wanted)
        {
            if (environment)
            {
                if (!EnvName().IsMatch(w.Name)) return new(null, service, field, "invalid");
                if (w.Value is { } v && (v.Any(char.IsControl) || v.Length > 4000)) return new(null, service, field, "invalid");
                var value = w.Value ?? b.Items.FirstOrDefault(i => i.Name == w.Name)?.EnvValue;
                if (resolved.Any(r => r.Name == w.Name)) return new(null, service, field, "duplicate");
                resolved.Add((w.Name, value, w.Name + "\0" + value));
            }
            else
            {
                if (!Clean(w.Name)) return new(null, service, field, "invalid");
                resolved.Add((w.Name, null, w.Name));
            }
        }
        var same = resolved.Count == b.Items.Count && resolved.Select(r => r.Key).SequenceEqual(b.Items.Select(i => environment ? i.Name + "\0" + i.EnvValue : i.Value));
        if (same) return null;
        if (resolved.Count == 0)
        {
            if (b.Present) splices.Add((b.Key, b.Last - b.Key + 1, []));
            return null;
        }
        var map = b.Present ? b.Map : environment;
        var indent = b.Present && b.Items.Count > 0 ? b.Indent : new string(' ', s.FieldIndent + s.Unit);
        var unused = b.Items.ToList();
        var lines = new List<string>();
        foreach (var r in resolved)
        {
            var old = unused.FirstOrDefault(i => (environment ? i.Name + "\0" + i.EnvValue : i.Value) == r.Key);
            if (old is not null)
            {
                unused.Remove(old);
                for (var l = old.Lead; l <= old.Line; l++) lines.Add(_lines[l]);
            }
            else lines.Add(environment ? EnvLine(b, indent, r.Name, r.Value, map) : indent + "- " + Quote(r.Name));
        }
        if (!b.Present)
        {
            inserts.Add(new string(' ', s.FieldIndent) + field + ":");
            inserts.AddRange(lines);
            return null;
        }
        var from = b.Items.Count > 0 ? b.Items[0].Lead : b.Key + 1;
        splices.Add((from, b.Last - from + 1, lines));
        return null;
    }
}
