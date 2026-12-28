using System.Globalization;
using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>A variable of a service. <see cref="Value"/> is what arrives (null: a secret that was not asked for). <see cref="Arrives"/> false: it stands only in .env and no line of the file names it.</summary>
public sealed record SettingVar(string Name, string? Value, bool Secret, bool Shown, bool Arrives = true);

/// <summary>A storage place of a service: a place of its own (a named volume) or a folder of the machine, and where it lies in the container.</summary>
public sealed record SettingMount(int Index, string Source, string Target, bool Folder, bool ReadOnly);

/// <summary>A port of a service: of the machine, of the container, and who reaches it. <see cref="Address"/> is what the file writes in front (empty: every network).</summary>
public sealed record SettingPort(int Index, string Host, string Container, string Address, string Protocol)
{
    public bool OwnOnly => Address is "127.0.0.1" or "[::1]" or "::1";
}

/// <summary>A service as the settings page shows it. A list that is null is written in a form only the text view changes.</summary>
public sealed record SettingService(string Name, string Image, bool ImageEditable, string Restart, bool RestartEditable,
    IReadOnlyList<SettingVar> Variables, bool VariablesEditable, IReadOnlyList<SettingMount>? Mounts, IReadOnlyList<SettingPort>? Ports);

/// <summary>The settings of a stack, service by service; <see cref="Loose"/> are the variables of .env that no service has in its own list.</summary>
public sealed record StackSettings(IReadOnlyList<SettingService> Services, IReadOnlyList<SettingVar> Loose, IReadOnlyList<string> OwnPlaces);

/// <summary>Reads a file and its .env into what the settings page shows. PURE. A secret's value is in the result only for the variable <c>show</c> names (<c>service/NAME</c>, or <c>/NAME</c> for one of no service).</summary>
public static partial class StackSettingsReader
{
    // ${NAME}, ${NAME:-x}, ${NAME-x}, ${NAME?x}, $NAME; "$$" is a dollar sign
    [GeneratedRegex(@"\$\$|\$\{(?<name>[A-Za-z_][A-Za-z0-9_]*)(?:(?<op>:?[-?+])(?<word>[^{}]*))?\}|\$(?<plain>[A-Za-z_][A-Za-z0-9_]*)")] private static partial Regex Reference();

    [GeneratedRegex(@"^\$\{(?<name>[A-Za-z_][A-Za-z0-9_]*)(?::?[-?][^{}]*)?\}\z")] private static partial Regex Only();

    /// <summary>The name a value that is one whole reference points to; null for any other value.</summary>
    public static string? ReferredName(string value) => Only().Match(value) is { Success: true } m ? m.Groups["name"].Value : null;

    /// <summary>A value of the file as it arrives, with what .env says filled in.</summary>
    public static string Resolve(string value, IReadOnlyDictionary<string, string> env) => Reference().Replace(value, m =>
    {
        if (m.Value == "$$") return "$";
        var name = m.Groups["name"].Success ? m.Groups["name"].Value : m.Groups["plain"].Value;
        var op = m.Groups["op"].Value;
        var set = env.TryGetValue(name, out var found) && (found.Length > 0 || !op.StartsWith(':'));
        if (op.EndsWith('+')) return set ? m.Groups["word"].Value : "";
        return set ? found! : op.EndsWith('-') ? m.Groups["word"].Value : "";
    });

    public static Dictionary<string, string> Env(string env) => EnvFile.Parse(env).Vars.GroupBy(v => v.Name).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);

    /// <summary>The parts of a port as the file writes it (<c>[address:][machine:]container[/protocol]</c>); a colon inside a reference parts nothing. Null for anything else.</summary>
    public static (string Address, string Host, string Container, string Protocol)? Port(string item)
    {
        var protocol = "";
        var slash = item.LastIndexOf('/');
        if (slash >= 0 && item.IndexOf('}', slash) < 0) { protocol = item[(slash + 1)..]; item = item[..slash]; }
        var parts = Split(item);
        if (parts.Count == 0 || parts[^1].Length == 0) return null;
        if (item.StartsWith('[')) return item.IndexOf(']') is var end && end > 0 && Split(item[(end + 2)..]) is [var host, var target] ? (item[..(end + 1)], host, target, protocol) : null;
        return parts.Count switch { 1 => ("", "", parts[0], protocol), 2 => ("", parts[0], parts[1], protocol), 3 => (parts[0], parts[1], parts[2], protocol), _ => null };
    }

    /// <summary>The text parted at its colons, but not at those inside <c>${...}</c>.</summary>
    public static List<string> Split(string item)
    {
        var parts = new List<string>();
        int depth = 0, from = 0;
        for (var i = 0; i < item.Length; i++)
        {
            if (item[i] == '{') depth++;
            else if (item[i] == '}') depth--;
            else if (item[i] == ':' && depth == 0) { parts.Add(item[from..i]); from = i + 1; }
        }
        parts.Add(item[from..]);
        return parts;
    }

    public static StackSettings Read(ComposeModel model, string compose, string envText, string? show)
    {
        var env = Env(envText);
        var services = new List<SettingService>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in model.Services)
        {
            var variables = new List<SettingVar>();
            foreach (var entry in s.Environment.Value)
            {
                var raw = entry.Value;
                var value = raw is null ? env.GetValueOrDefault(entry.Name, "") : Resolve(raw, env);
                var from = raw is null ? entry.Name : ReferredName(raw);
                if (from is not null) listed.Add(from);
                var secret = value.Length > 0 && (ComposeModel.IsSecret(entry.Name, value) || from is not null && ComposeModel.IsSecret(from, value));
                var shown = secret && show == s.Name + "/" + entry.Name;
                variables.Add(new(entry.Name, secret && !shown ? null : value, secret, shown));
            }
            IReadOnlyList<SettingMount>? mounts = null;
            if (s.Volumes.Editable)
                mounts = [.. s.Volumes.Value.Select((item, i) => Mount(i, item, env)).OfType<SettingMount>()];
            IReadOnlyList<SettingPort>? ports = null;
            if (s.Ports.Editable)
                ports = [.. s.Ports.Value.Select((item, i) => Port(item) is { } p ? new SettingPort(i, Resolve(p.Host, env), Resolve(p.Container, env), Resolve(p.Address, env), p.Protocol) : null).OfType<SettingPort>()];
            services.Add(new(s.Name, Resolve(s.Image.Value, env), s.Image.Editable, s.Restart.Value, s.Restart.Editable, variables, s.Environment.Editable, mounts, ports));
        }
        var loose = new List<SettingVar>();
        foreach (var (name, value) in env)
        {
            if (listed.Contains(name)) continue;
            var secret = value.Length > 0 && ComposeModel.IsSecret(name, value);
            var shown = secret && show == "/" + name;
            loose.Add(new(name, secret && !shown ? null : value, secret, shown, ComposeModel.Naming(compose, name).Count > 0));
        }
        return new(services, loose, model.OwnPlaces());
    }

    private static SettingMount? Mount(int index, string item, IReadOnlyDictionary<string, string> env)
    {
        var parts = Split(item);
        if (parts.Count == 1) return new(index, "", Resolve(parts[0], env), false, false);
        var source = Resolve(parts[0], env);
        return new(index, source, Resolve(parts[1], env), source.StartsWith('/') || source.StartsWith('.') || source.StartsWith('~'), parts.Count > 2 && parts[2].Split(',').Contains("ro"));
    }

    /// <summary>A port number (or a range) as a person types it.</summary>
    public static bool PortNumber(string value) =>
        value.Split('-') is { Length: 1 or 2 } parts && parts.All(p => p.Length is > 0 and <= 5 && p.All(char.IsAsciiDigit) && int.Parse(p, CultureInfo.InvariantCulture) is > 0 and <= 65535);
}
