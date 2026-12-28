using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>A line of a file that names a variable (1-based) and the service it stands in (null: outside the services).</summary>
public sealed record EnvPlace(string? Service, int Line);

/// <summary>A value that goes into the .env file with a save of the form.</summary>
public sealed record EnvSetting(string Name, string Value);

/// <summary>The form's edits as they are written, and the values that go into .env (<see cref="ComposeModel.Typed"/>).</summary>
public sealed record TypedEdits(IReadOnlyList<ServiceEdit> Edits, IReadOnlyList<EnvSetting> Settings);

/// <summary>The file with the reference in place, or why not (<c>env_not_editable</c>, <c>env_no_service</c>); <see cref="Own"/> are the services that give the name a value of their own.</summary>
public sealed record EnvReferred(string? Text, string? Problem, IReadOnlyList<string> Own);

/// <summary>
/// A value of the .env file reaches a container only when the Compose file names it (decision 258): <c>NAME: ${NAME}</c> in the environment of a service. Adding and taking away exactly that, and finding the places that name it.
/// </summary>
public sealed partial class ComposeModel
{
    private static string ReferenceTo(string name) => "${" + name + "}";

    // `$NAME`, `${NAME}`, `${NAME:-x}`; `$$NAME` is a dollar sign, not a reference
    private static Regex Uses(string name) => new(@"(?<!\$)(?:\$\$)*\$(?:\{" + Regex.Escape(name) + @"(?![A-Za-z0-9_])|" + Regex.Escape(name) + @"(?![A-Za-z0-9_]))");

    /// <summary>The file with <c>NAME: ${NAME}</c> in the chosen service (<paramref name="service"/> null: the only one; <c>*</c>: each). A service that names it already stays as it is. Only lines of the environment are added.</summary>
    public static EnvReferred Refer(string text, string name, string? service)
    {
        // a file the form cannot read is left alone when it already asks for the variable
        if (Parse(text).Model is not { } model)
            return Naming(text, name).Count > 0 ? new(text, null, []) : new(null, "env_not_editable", []);
        var targets = service == "*" || service is null && model._services.Count == 1 ? model._services : [.. model._services.Where(s => s.Name == service)];
        if (targets.Count == 0) return new(null, "env_no_service", []);
        var edits = new List<ServiceEdit>();
        var own = new List<string>();
        foreach (var s in targets)
        {
            var listed = s.Env.Items.FirstOrDefault(i => i.Name == name);
            if (listed is not null) { if (listed.EnvValue is { } v && v != ReferenceTo(name)) own.Add(s.Name); continue; }
            if (!s.Env.Editable)
            {
                if (model.ServiceBlock(s.Name)!.Contains(ReferenceTo(name), StringComparison.Ordinal)) continue;
                return new(null, "env_not_editable", []);
            }
            edits.Add(new ServiceEdit(s.Name, Environment: [.. s.Env.Items.Select(i => new EnvEntry(i.Name, i.EnvValue)), new EnvEntry(name, ReferenceTo(name))]));
        }
        return edits.Count == 0 ? new(text, null, own) : model.Apply(edits).Text is { } made ? new(made, null, own) : new(null, "env_not_editable", own);
    }

    /// <summary>The file without the lines that are exactly <c>NAME: ${NAME}</c> (or <c>- NAME=${NAME}</c>) in an environment the form can read; a block that becomes empty goes with its key. Every other line stays byte for byte.</summary>
    public static string Unrefer(string text, string name)
    {
        if (Parse(text).Model is not { } model) return text;
        var gone = new HashSet<int>();
        foreach (var block in model._services.Select(s => s.Env).Where(b => b.Present && b.Editable))
        {
            if (block.Items.FirstOrDefault(i => i.Name == name && i.EnvValue == ReferenceTo(name)) is not { } item) continue;
            gone.Add(item.Line);
            if (block.Items.Count == 1) gone.Add(block.Key);
        }
        return gone.Count == 0 ? text : string.Join(model._eol, model._lines.Where((_, i) => !gone.Contains(i)));
    }

    /// <summary>The places that name a variable: a reference to it anywhere outside comments, and an environment entry of that name.</summary>
    public static IReadOnlyList<EnvPlace> Naming(string text, string name)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var model = Parse(text).Model;
        var uses = Uses(name);
        var found = new SortedSet<int>(Enumerable.Range(0, lines.Length).Where(i => Content(lines[i]) && uses.IsMatch(CutComment(lines[i]))));
        if (model is not null) found.UnionWith(model._services.SelectMany(s => s.Env.Items).Where(i => i.Name == name).Select(i => i.Line));
        return [.. found.Select(i => new EnvPlace(model?._services.FirstOrDefault(s => i >= s.Start && i <= s.End)?.Name, i + 1))];
    }

    // a whole reference of Compose: `${NAME}`, `${NAME:-x}`, `${NAME?err}` and the like
    [GeneratedRegex(@"\$\{[A-Za-z_][A-Za-z0-9_]*(?::?[-?+][^{}]*)?\}")] private static partial Regex WholeReference();

    [GeneratedRegex(@"^\$\{([A-Za-z_][A-Za-z0-9_]*)\}\z")] private static partial Regex OnlyName();

    /// <summary>A value of the file as the form shows it: Compose reads <c>$$</c> as one dollar sign.</summary>
    public static string Shown(string fileValue) => fileValue.Replace("$$", "$", StringComparison.Ordinal);

    /// <summary>Every <c>$</c> that is not a whole reference written as <c>$$</c>, so what was typed is what arrives.</summary>
    private static string Escaped(string typed)
    {
        var made = new System.Text.StringBuilder();
        var from = 0;
        foreach (Match reference in WholeReference().Matches(typed))
        {
            made.Append(typed[from..reference.Index].Replace("$", "$$", StringComparison.Ordinal)).Append(reference.Value);
            from = reference.Index + reference.Length;
        }
        return made.Append(typed[from..].Replace("$", "$$", StringComparison.Ordinal)).ToString();
    }

    /// <summary>
    /// What a person typed into the form as environment values (decision 258). A line left as it was keeps the file's value; a whole reference stays; a new value of a name that looks like a secret goes into .env and the file only refers to it;
    /// every other new value is written so that each <c>$</c> arrives as typed.
    /// </summary>
    public TypedEdits Typed(IReadOnlyList<ServiceEdit> edits, string env)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        var existing = EnvFile.Parse(env).Vars.GroupBy(v => v.Name).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
        var text = string.Join(_eol, _lines);
        var result = new List<ServiceEdit>();
        foreach (var edit in edits)
        {
            var service = _services.FirstOrDefault(s => s.Name == edit.Name);
            if (service is null || edit.Environment is null) { result.Add(edit); continue; }
            var entries = edit.Environment.Select(entry =>
            {
                if (entry.Value is not { } typed) return entry;
                var now = service.Env.Items.FirstOrDefault(i => i.Name == entry.Name)?.EnvValue;
                if (now is not null && typed == Shown(now)) return entry with { Value = null };
                var whole = WholeReference().Match(typed) is { Success: true } m && m.Length == typed.Length;
                if (!IsSecret(entry.Name, typed) || entry.Name.EndsWith("_FILE", StringComparison.Ordinal) || typed.Length == 0 || whole) return entry with { Value = Escaped(typed) };
                return entry with { Value = ReferenceTo(Setting(service.Name, entry.Name, typed, now)) };
            }).ToList();
            result.Add(edit with { Environment = entries });
        }
        return new(result, [.. settings.Select(s => new EnvSetting(s.Key, s.Value))]);

        // the name of the setting: the one the line refers to when nothing else does, else the entry's own, else the service's in front; never one that already holds another value
        string Setting(string service, string name, string value, string? now)
        {
            static string Clean(string word) => Regex.Replace(word, "[^A-Za-z0-9_]", "_") is var c && char.IsAsciiDigit(c[0]) ? "_" + c : Regex.Replace(word, "[^A-Za-z0-9_]", "_");
            var held = now is not null && OnlyName().Match(now) is { Success: true } m ? m.Groups[1].Value : null;
            var free = (string n) => (!settings.TryGetValue(n, out var chosen) || chosen == value) && (!existing.TryGetValue(n, out var old) || old == value);
            var picked = held is not null && !settings.ContainsKey(held) && Naming(text, held).Count <= 1 ? held : Clean(name);
            if (picked != held && !free(picked)) picked = Clean(service + "_" + name);
            for (var n = 2; picked != held && !free(picked); n++) picked = Clean(service + "_" + name) + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            settings[picked] = value;
            return picked;
        }
    }
}
