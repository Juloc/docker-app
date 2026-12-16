using System.Text;
using System.Text.RegularExpressions;
using DockerApp.Machine;

namespace DockerApp.Install;

/// <summary>The outcome for one app: the entry's text, or the reason it is left out.</summary>
public sealed record StoreExportResult(string? Yaml, string? Skipped);

/// <summary>
/// Turns one catalog entry (the parsed install block, the version to run) into a store entry in a second, compose-based format (decision 181). Pure and deterministic: the same entry gives the same bytes; install.json stays the one source.
/// The format: a normal Compose file with a top-level <c>x-matos:</c> block (<c>id</c>, <c>name</c>, <c>tagline</c>, <c>description</c>, <c>category</c>, <c>role</c>, <c>state</c>, <c>ui</c>, <c>variables</c>, <c>folders</c>, <c>notes</c>).
/// Rules kept here: the UI port is not published, only named volumes, every <c>${KEY}</c> has a variable or a default (the platform injects <c>MAT_PUBLIC_URL</c> and <c>MAT_INTERNAL_URL</c>), no value holds a quote or a line break,
/// and an app that asks the installer for a database brings its own <c>db</c> service instead. An entry that cannot be made right is skipped with a reason. The text of the Compose file is changed line by line (no YAML reader is needed).
/// </summary>
public static partial class StoreExport
{
    public const string SignInNote = "Signs in with its own accounts when run outside its family hub.";
    public const string SystemReason = "a system app of the family";
    private const string DbVolume = "db-data";

    private static readonly Dictionary<string, string> Categories = new(StringComparer.Ordinal)
    {
        ["todo"] = "Productivity", ["calendar"] = "Productivity", ["school-notes"] = "Productivity", ["files"] = "Files", ["nas"] = "Files", ["pages"] = "Websites",
        ["mail"] = "Communication", ["finance"] = "Finance", ["remote"] = "Tools", ["julos"] = "System", ["docker-app"] = "System", ["caddy"] = "System", ["ai"] = "System",
    };

    [GeneratedRegex(@"\$\{([A-Za-z_][A-Za-z0-9_]*)([^}]*)\}")] private static partial Regex VariableUse();
    [GeneratedRegex(@"^\s*-?\s*[^#]*:?\s[|>][-+0-9]*\s*$")] private static partial Regex BlockScalar();
    [GeneratedRegex(@"^\s*-\s+""?([^\s:""]+)""?:(/\S*)")] private static partial Regex ShortMount();
    [GeneratedRegex(@"^\s*source:\s*""?([^""\s]+)""?\s*$")] private static partial Regex LongSource();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]*\z")] private static partial Regex VolumeName();
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_ ./-]*\z")] private static partial Regex PlainText();

    public static StoreExportResult Generate(CatalogInstall entry, string? version, bool system = false)
    {
        if (system || entry.Protected) return Skip(SystemReason);
        if (version is null) return Skip("no installable version");
        if (entry.Exceptions.Count > 0) return Skip("needs exceptions: " + string.Join(", ", entry.Exceptions.Select(x => x.Kind).Distinct().Order(StringComparer.Ordinal)));
        var text = entry.Compose.Replace("\r\n", "\n").Replace("\t", "  ");
        text = text.Replace("{{image}}", entry.Image + ":" + version);
        foreach (var (name, image) in entry.Images) text = text.Replace("{{image:" + name + "}}", image + ":" + version);
        if (text.Contains("{{", StringComparison.Ordinal)) return Skip("the file needs a value only the installer knows");

        var lines = text.Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        // the quote and line-break rule is for values that carry a ${...} (the platform writes those into the env); the rest of the file stays as it is
        var scalarIndent = -1;
        foreach (var l in lines)
        {
            if (scalarIndent >= 0 && (Blank(l) || Indent(l) > scalarIndent)) { if (l.Contains("${", StringComparison.Ordinal)) return Skip("a value with a variable spans several lines"); continue; }
            scalarIndent = BlockScalar().IsMatch(l) ? Indent(l) : -1;
            if (l.Contains("${", StringComparison.Ordinal) && l.Contains('\'', StringComparison.Ordinal)) return Skip("a value with a variable holds a quote");
        }

        var services = Services(lines);
        if (services.Count == 0) return Skip("no services");
        var unit = ChildIndent(lines, lines.FindIndex(l => l == "services:"));
        var needsDb = entry.Database;
        if (needsDb)
        {
            if (services.Any(s => s.Name == "db")) return Skip("asks for a database and has its own db service");
            if (lines.Any(l => l.StartsWith("volumes:", StringComparison.Ordinal) && l.TrimEnd() != "volumes:")) return Skip("unusual volumes block");
            lines = lines.Select(l => l.Replace("${DB_CONNECTION}", "Host=db;Port=5432;Database=app;Username=app;Password=${DB_PASSWORD};Maximum Pool Size=2", StringComparison.Ordinal)
                .Replace("${DB_HOST}", "db", StringComparison.Ordinal).Replace("${DB_PORT}", "5432", StringComparison.Ordinal).Replace("${DB_NAME}", "app", StringComparison.Ordinal).Replace("${DB_USER}", "app", StringComparison.Ordinal)).ToList();
            AddDatabase(lines, entry.Service, unit);
        }

        // networks that only the installer's host knows (the proxy, the shared database network) are dropped; any other external network cannot be carried
        var dropped = new HashSet<string>(StringComparer.Ordinal);
        if (TopBlock(lines, "networks") is { } nets)
        {
            foreach (var (n, s, e) in Children(lines, nets.Start, nets.End))
            {
                var external = lines.Skip(s).Take(e - s).Any(l => l.Trim() == "external: true");
                if (!external) continue;
                if (n is "proxy" or "db-apps") dropped.Add(n); else return Skip("joins the external network " + n);
            }
            foreach (var n in dropped) { var c = Children(lines, TopBlock(lines, "networks")!.Value.Start, TopBlock(lines, "networks")!.Value.End).First(x => x.Name == n); lines.RemoveRange(c.Start, c.End - c.Start); }
            if (dropped.Count > 0 && TopBlock(lines, "networks") is { } left && Children(lines, left.Start, left.End).Count == 0) lines.RemoveRange(left.Start, left.End - left.Start);
        }

        var used = new List<string>();
        foreach (var name in Services(lines).Select(s => s.Name).ToList())
        {
            var r = Services(lines).First(s => s.Name == name);
            var inner = ChildIndent(lines, r.Start);
            string? Key(string key) => FindKey(lines, r.Start, r.End, inner, key) is var at && at >= 0 ? at.ToString() : null;
            foreach (var bad in new[] { "privileged", "devices", "network_mode", "pid", "ipc" })
                if (Key(bad) is not null) return Skip(name + " uses " + bad);
            if (FindKey(lines, r.Start, r.End, inner, "ports") is var p && p >= 0)
            {
                if (name != entry.Service) return Skip(name + " publishes ports");
                lines.RemoveRange(p, BlockEnd(lines, p) - p);
                r = Services(lines).First(s => s.Name == name);
            }
            if (FindKey(lines, r.Start, r.End, inner, "volumes") is var v && v >= 0)
                for (var i = v + 1; i < BlockEnd(lines, v); i++)
                {
                    if (lines[i].Trim() == "type: bind") return Skip(name + " uses a bind mount");
                    var src = ShortMount().Match(lines[i]) is { Success: true } m ? m.Groups[1].Value : LongSource().Match(lines[i]) is { Success: true } q ? q.Groups[1].Value : null;
                    if (src is null) continue;
                    if (!VolumeName().IsMatch(src)) return Skip(name + " uses a bind mount (" + src + ")");
                    if (!used.Contains(src)) used.Add(src);
                }
            if (dropped.Count > 0 && FindKey(lines, r.Start, r.End, inner, "networks") is var nk && nk >= 0)
            {
                var end = BlockEnd(lines, nk);
                for (var i = end - 1; i > nk; i--)
                {
                    var t = lines[i].Trim();
                    if (dropped.Contains(t.TrimStart('-', ' ').TrimEnd(':'))) { var stop = t.StartsWith('-') ? i + 1 : BlockEnd(lines, i); lines.RemoveRange(i, stop - i); }
                }
                if (BlockEnd(lines, nk) == nk + 1) lines.RemoveAt(nk);
            }
        }

        var declared = TopBlock(lines, "volumes") is { } vb ? Children(lines, vb.Start, vb.End).ToList() : [];
        foreach (var d in declared) if (lines.Skip(d.Start).Take(d.End - d.Start).Any(l => l.Trim().StartsWith("external:", StringComparison.Ordinal))) return Skip("uses the external volume " + d.Name);
        foreach (var u in used) if (declared.All(d => d.Name != u)) return Skip("the volume " + u + " is not declared");

        var provided = new HashSet<string>(["MAT_PUBLIC_URL", "MAT_INTERNAL_URL"], StringComparer.Ordinal);
        if (needsDb) provided.Add("DB_PASSWORD");
        foreach (var l in lines)
            foreach (Match m in VariableUse().Matches(l.Replace("$$", "")))
                if (!provided.Contains(m.Groups[1].Value) && !m.Groups[2].Value.StartsWith(":-", StringComparison.Ordinal) && !m.Groups[2].Value.StartsWith('-')) return Skip("uses ${" + m.Groups[1].Value + "} with no variable and no default");

        return new(Compose(entry, version, lines, used, needsDb), null);
    }

    private static StoreExportResult Skip(string reason) => new(null, reason);

    private static string Compose(CatalogInstall e, string version, List<string> lines, List<string> volumes, bool needsDb)
    {
        var sb = new StringBuilder();
        void Line(int depth, string text) => sb.Append(' ', depth * 2).Append(text).Append('\n');
        var summary = e.Summary is { } s ? (s.TryGetValue("en", out var en) ? en : s.TryGetValue("de", out var de) ? de : null) : null;
        sb.Append("# Generated from the install data of the catalog (version ").Append(Clean(version)).Append("); do not edit by hand.\n");
        Line(0, "x-matos:");
        Line(1, "id: " + e.AppId);
        Line(1, "name: " + Q(e.Label));
        if (summary is not null) { Line(1, "tagline: " + Q(summary)); Line(1, "description: " + Q(summary)); }
        Line(1, "category: " + (Categories.TryGetValue(e.AppId, out var c) ? c : "Tools"));
        Line(1, "role: app");
        Line(1, "state: third-party");
        Line(1, "ui:");
        Line(2, "service: " + e.Service);
        Line(2, "port: " + e.Port);
        Line(2, "path: /");
        Line(2, "https: false");
        if (needsDb)
        {
            Line(1, "variables:");
            Line(2, "- key: DB_PASSWORD");
            Line(3, "label: Database password");
            Line(3, "type: secret");
            Line(3, "generate: true");
            Line(3, "required: true");
            Line(3, "hidden: true");
        }
        if (volumes.Count > 0)
        {
            Line(1, "folders:");
            foreach (var v in volumes)
            {
                Line(2, "- volume: " + v);
                Line(3, "name: " + Q(v is DbVolume or "db" ? "Database" : v == e.DataVolume ? "Data" : char.ToUpperInvariant(v[0]) + v[1..]));
                Line(3, "purpose: " + Q(v is DbVolume or "db" ? "Database files" : v == e.DataVolume ? "Data of the app" : "Files kept by the app"));
                Line(3, "readOnly: false");
            }
        }
        Line(1, "notes:");
        Line(2, "- " + Q(SignInNote));
        if (needsDb) Line(2, "- " + Q("Brings its own PostgreSQL database."));
        sb.Append('\n');
        foreach (var l in lines) sb.Append(l.TrimEnd()).Append('\n');
        return sb.ToString();
    }

    /// <summary>A text as a YAML value: plain when it is plainly safe, else double-quoted. A quote or a line break never stays in a value.</summary>
    public static string Q(string value)
    {
        var t = Clean(value);
        if (t.Length > 0 && PlainText().IsMatch(t) && !t.EndsWith(' ') && !Reserved.Contains(t.ToLowerInvariant()) && !double.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out _)) return t;
        return "\"" + t.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private static readonly HashSet<string> Reserved = ["true", "false", "yes", "no", "on", "off", "null", "~", "y", "n"];

    private static string Clean(string v) => new string(v.Replace('\'', '’').Select(ch => ch is '\n' or '\r' or '\t' || char.IsControl(ch) ? ' ' : ch).ToArray()).Trim();

    internal static int Indent(string l) { var i = 0; while (i < l.Length && l[i] == ' ') i++; return i; }
    internal static bool Blank(string l) => l.Trim().Length == 0 || l.TrimStart().StartsWith('#');

    internal static int ChildIndent(List<string> lines, int at)
    {
        for (var i = at + 1; i < lines.Count; i++) if (!Blank(lines[i])) return Math.Max(Indent(lines[i]), 1);
        return 2;
    }

    /// <summary>The end (exclusive) of the block that the key line at <paramref name="at"/> opens: deeper lines, and list items at the key's own depth.</summary>
    internal static int BlockEnd(List<string> lines, int at)
    {
        var k = Indent(lines[at]); var j = at + 1;
        while (j < lines.Count && (Blank(lines[j]) || Indent(lines[j]) > k || (Indent(lines[j]) == k && lines[j].TrimStart().StartsWith("- ", StringComparison.Ordinal)))) j++;
        while (j > at + 1 && Blank(lines[j - 1])) j--;
        return j;
    }

    internal static (int Start, int End)? TopBlock(List<string> lines, string key)
    {
        var at = lines.FindIndex(l => l.TrimEnd() == key + ":");
        return at < 0 ? null : (at, BlockEnd(lines, at));
    }

    /// <summary>The direct children (<c>name:</c> keys) of the block at the key line <paramref name="start"/>.</summary>
    internal static List<(string Name, int Start, int End)> Children(List<string> lines, int start, int end)
    {
        var found = new List<(string, int, int)>();
        if (start + 1 >= end) return found;
        var ci = Indent(lines[start + 1]);
        for (var i = start + 1; i < end; i++)
            if (!Blank(lines[i]) && Indent(lines[i]) == ci && lines[i].TrimEnd().EndsWith(':') && !lines[i].TrimStart().StartsWith('-')) found.Add((lines[i].Trim().TrimEnd(':'), i, BlockEnd(lines, i)));
        return found;
    }

    internal static List<(string Name, int Start, int End)> Services(List<string> lines) => TopBlock(lines, "services") is { } b ? Children(lines, b.Start, b.End) : [];

    internal static int FindKey(List<string> lines, int start, int end, int indent, string key)
    {
        for (var i = start + 1; i < end && i < lines.Count; i++) if (Indent(lines[i]) == indent && (lines[i].Trim() == key + ":" || lines[i].Trim().StartsWith(key + ": ", StringComparison.Ordinal))) return i;
        return -1;
    }

    private static void AddDatabase(List<string> lines, string uiService, int u)
    {
        string P(int d, string t) => new string(' ', u * d) + t;
        var at = lines.FindIndex(l => l == "services:");
        string[] db =
        [
            P(1, "db:"), P(2, "image: postgres:18"), P(2, "restart: unless-stopped"), P(2, "environment:"), P(3, "POSTGRES_DB: app"), P(3, "POSTGRES_USER: app"), P(3, "POSTGRES_PASSWORD: ${DB_PASSWORD}"),
            P(2, "volumes:"), P(3, "- " + DbVolume + ":/var/lib/postgresql"), P(2, "healthcheck:"), P(3, "test: [\"CMD-SHELL\", \"pg_isready -U app -d app\"]"), P(3, "interval: 5s"), P(3, "timeout: 3s"), P(3, "retries: 20"),
        ];
        var ui = Services(lines).FirstOrDefault(s => s.Name == uiService);
        if (ui.Name is not null && FindKey(lines, ui.Start, ui.End, ChildIndent(lines, ui.Start), "depends_on") < 0) lines.InsertRange(ui.Start + 1, [P(2, "depends_on:"), P(3, "- db")]);
        lines.InsertRange(at + 1, db);
        if (TopBlock(lines, "volumes") is { } v) lines.Insert(v.Start + 1, P(1, DbVolume + ":"));
        else { lines.Add("volumes:"); lines.Add(P(1, DbVolume + ":")); }
    }

    /// <summary>Writes the folder of every app that can be exported: <c>&lt;target&gt;/&lt;id&gt;/matos.yml</c>. Returns what was written and what was skipped with its reason.</summary>
    public static (List<string> Written, List<(string App, string Reason)> Skipped) Write(CatalogData catalog, string target, DateTimeOffset now)
    {
        var written = new List<string>(); var skipped = new List<(string, string)>();
        foreach (var entry in catalog.Installs.OrderBy(i => i.AppId, StringComparer.Ordinal))
        {
            var r = Generate(entry, catalog.InstallVersion(entry.AppId, now)?.Version, catalog.IsSystem(entry.AppId));
            if (r.Yaml is null) { skipped.Add((entry.AppId, r.Skipped!)); continue; }
            var dir = Path.Combine(target, entry.AppId);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "matos.yml"), r.Yaml, new UTF8Encoding(false));
            written.Add(entry.AppId);
        }
        return (written, skipped);
    }

    /// <summary>The command line: <c>store-export &lt;target folder&gt; [catalog file]</c>. The catalog is the one the app reads (<c>DOCKER_CATALOG</c>, else <c>catalog.json</c> in <c>BASE_DATA</c>). Prints only a summary.</summary>
    public static int RunCommand(string[] args)
    {
        if (args.Length is < 1 or > 2) { Console.Error.WriteLine("usage: store-export <target folder> [catalog file]"); return 2; }
        var settings = new Dictionary<string, string?>();
        if (args.Length == 2) settings["DOCKER_CATALOG"] = args[1];
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddEnvironmentVariables().AddInMemoryCollection(settings).Build();
        var file = new CatalogFile(config);
        var catalog = file.Read();
        if (catalog.State != CatalogState.Ok) { Console.Error.WriteLine("the catalog " + file.Path + " is " + catalog.State.ToString().ToLowerInvariant()); return 1; }
        var (written, skipped) = Write(catalog, args[0], DateTimeOffset.UtcNow);
        Console.WriteLine($"written {written.Count}, skipped {skipped.Count}");
        foreach (var (app, reason) in skipped) Console.WriteLine($"skipped {app}: {reason}");
        return 0;
    }
}
