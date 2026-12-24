using System.Text.Json;
using System.Text.RegularExpressions;
using DockerApp.Stacks;
using DockerApp.Updates;

namespace DockerApp.Install;

/// <summary>A stack's files: the Compose text and the settings (<c>.env</c>).</summary>
public sealed record FileSet(string Compose, string Env);

/// <summary>An environment entry that is the person's own and goes into the new file: its service (empty: the settings file) and its name. <see cref="Value"/> is as the file writes it and is never said anywhere; <see cref="OverRecipe"/> is true when the new
/// recipe has another value for it, and the person's one wins.</summary>
public sealed record KeptEntry(string Service, string Name, string? Value, bool OverRecipe)
{
    /// <summary>What a person reads: the service (or <c>settings</c>) and the name, never the value.</summary>
    public string Words => (Service.Length == 0 ? "settings" : Service) + " " + Name;

    public override string ToString() => Words;
}

/// <summary>What a person or another tool changed in the running files: <see cref="Own"/> cannot be merged (what and where, in words), <see cref="Kept"/> are the environment entries that go into the new file.</summary>
public sealed record Compared(IReadOnlyList<string> Own, IReadOnlyList<KeptEntry> Kept);

/// <summary>
/// The three-way comparison before a file is written anew from its recipe (decision 226), pure. BASE is what the installer wrote last, MINE what runs now, THEIRS the new recipe rendered. An environment entry that MINE added or changed against BASE is
/// carried; anything else MINE changed (a service, a port, a volume, a network, a label, a limit, a command, a health check, a user, another image in a service's place) is not merged and is named. With no BASE everything MINE has that THEIRS lacks counts as its own. A newer tag or fingerprint of an image
/// is the recipe's and the updates', and <c>BASE_PROXY_TRUSTED</c> has a rule of its own (decision 198): neither is compared. What a merge carried is named in a comment line of the written file, so the next comparison still knows it is the person's.
/// </summary>
public static partial class OwnChanges
{
    private const string Mark = "# docker app kept:";

    [GeneratedRegex(@"\$\$|\$\{([A-Za-z_][A-Za-z0-9_]*)(?:(:?[-?+])([^}]*))?\}|\$([A-Za-z_][A-Za-z0-9_]*)")] private static partial Regex Variable();

    private sealed class Tree : SortedDictionary<string, object?>
    {
        public Tree() : base(StringComparer.Ordinal) { }
    }

    /// <summary>A Compose file read twice: as written, and with the settings put in.</summary>
    private sealed record Read(Tree Raw, Tree Filled, IReadOnlyDictionary<string, string> Settings);

    private static Dictionary<string, string> Settings(string env)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var v in EnvFile.Parse(env).Vars) found[v.Name] = v.Value;
        return found;
    }

    private static string Fill(string text, IReadOnlyDictionary<string, string> settings) => Variable().Replace(text, m =>
    {
        if (m.Value == "$$") return "$";
        var value = settings.GetValueOrDefault(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[4].Value);
        return m.Groups[2].Value switch { ":-" when string.IsNullOrEmpty(value) => m.Groups[3].Value, "-" when value is null => m.Groups[3].Value, ":+" or "+" => string.IsNullOrEmpty(value) ? "" : m.Groups[3].Value, _ => value ?? "" };
    });

    private static object? Node(Y node, IReadOnlyDictionary<string, string>? settings) => node switch
    {
        YScalar s => s.Text is null || settings is null ? s.Text : Fill(s.Text, settings),
        YSeq q => q.Items.Select(i => Node(i, settings)).ToList(),
        YMap m => Map(m, settings),
        _ => null,
    };

    private static Tree Map(YMap map, IReadOnlyDictionary<string, string>? settings)
    {
        var tree = new Tree();
        foreach (var (key, value, _) in map.Entries) tree[key] = Node(value, settings);
        return tree;
    }

    private static Read? Parse(string project, FileSet files)
    {
        try
        {
            var yaml = MiniYaml.Parse(files.Compose);
            var settings = Settings(files.Env);
            return new Read(Normal(project, Map(yaml, null)), Normal(project, Map(yaml, settings)), settings);
        }
        catch (YamlError) { return null; }
    }

    private static string Text(object? node) => JsonSerializer.Serialize(node);

    /// <summary>The short and the long forms of a file made one, so that a file written out from what runs does not differ by its form alone.</summary>
    private static Tree Normal(string project, Tree top)
    {
        foreach (var section in new[] { "volumes", "networks" })
            if (top.GetValueOrDefault(section) is Tree entries)
                foreach (var key in entries.Keys.ToList())
                    if (entries[key] is Tree entry)
                    {
                        if (entry.GetValueOrDefault("name") as string == project + "_" + key) entry.Remove("name");
                        if (entry.Count == 0) entries[key] = null;
                    }
        if (top.GetValueOrDefault("services") is not Tree services) return top;
        foreach (var service in services.Values.OfType<Tree>())
        {
            foreach (var key in new[] { "environment", "labels" })
                if (service.ContainsKey(key)) service[key] = Named(service[key], '=');
            foreach (var key in new[] { "networks", "depends_on" })
                if (service.ContainsKey(key))
                {
                    var named = Named(service[key], null);
                    foreach (var name in named.Keys.ToList())
                        if (named[name] is Tree set && (set.Count == 0 || key == "depends_on" && set.GetValueOrDefault("condition") as string == "service_started")) named[name] = null;
                    service[key] = named;
                }
            if (service.GetValueOrDefault("ports") is List<object?> ports) service["ports"] = Sorted(ports.Select(Port));
            if (service.GetValueOrDefault("volumes") is List<object?> volumes) service["volumes"] = Sorted(volumes.Select(Mount));
            foreach (var key in new[] { "expose", "cap_add", "cap_drop", "devices", "dns", "extra_hosts", "security_opt", "group_add" })
                if (service.GetValueOrDefault(key) is List<object?> list) service[key] = Sorted(list);
        }
        return top;
    }

    private static Tree Named(object? node, char? split)
    {
        if (node is Tree map) return map;
        var tree = new Tree();
        foreach (var item in (node as List<object?> ?? []).OfType<string>())
        {
            var at = split is { } c ? item.IndexOf(c, StringComparison.Ordinal) : -1;
            if (at < 0) tree[item] = null; else tree[item[..at]] = item[(at + 1)..];
        }
        return tree;
    }

    private static List<object?> Sorted(IEnumerable<object?> items) => [.. items.OrderBy(Text, StringComparer.Ordinal)];

    private static object? Port(object? item)
    {
        if (item is Tree t)
        {
            var host = t.GetValueOrDefault("host_ip") as string;
            var published = t.GetValueOrDefault("published") as string;
            var target = t.GetValueOrDefault("target") as string;
            item = (host is null ? "" : host + ":") + (published is null ? "" : published + ":") + target + (t.GetValueOrDefault("protocol") as string is "udp" ? "/udp" : "");
        }
        return item is string s && s.EndsWith("/tcp", StringComparison.Ordinal) ? s[..^4] : item;
    }

    private static object? Mount(object? item)
    {
        if (item is not Tree t || t.Keys.Any(k => k is not ("type" or "source" or "target" or "read_only"))) return item;
        return (t.GetValueOrDefault("source") is string source ? source + ":" : "") + (t.GetValueOrDefault("target") as string) + (t.GetValueOrDefault("read_only") as string == "true" ? ":ro" : "");
    }

    private static bool Holds(object? whole, object? part) => part switch
    {
        null => true,
        Tree p => p.Count == 0 || whole is Tree w && p.All(e => w.ContainsKey(e.Key) && Holds(w[e.Key], e.Value)),
        List<object?> p => whole is List<object?> w && p.All(i => w.Any(j => Text(i) == Text(j))),
        _ => Text(whole) == Text(part),
    };

    private static Tree Services(Tree top) => top.GetValueOrDefault("services") as Tree ?? new Tree();

    private static Tree Of(Tree services, string name) => services.GetValueOrDefault(name) as Tree ?? new Tree();

    private static Tree Env(Tree service) => service.GetValueOrDefault("environment") as Tree ?? new Tree();

    /// <summary>The image of a service without its tag and fingerprint (null: none, or no reference that can be read).</summary>
    private static string? Image(Tree service) => ImageRef.Parse(service.GetValueOrDefault("image") as string) is { } found ? found.Registry + "/" + found.Repository : null;

    /// <summary>The same as written, or the same with the settings put in: a file that names a setting where the other writes the value is no change.</summary>
    private static bool Same(Tree a, Tree aFilled, Tree b, Tree bFilled, string key) =>
        a.ContainsKey(key) == b.ContainsKey(key) && (Text(a.GetValueOrDefault(key)) == Text(b.GetValueOrDefault(key)) || Text(aFilled.GetValueOrDefault(key)) == Text(bFilled.GetValueOrDefault(key)));

    private static bool NotCompared(string key) => key is "environment" or "image" or "pull_policy";

    private static IEnumerable<string> Both(IEnumerable<string> a, IEnumerable<string> b) => a.Concat(b).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    private static bool Section(string key) => key is not ("services" or "name" or "version") && !key.StartsWith("x-", StringComparison.Ordinal);

    /// <summary>The entries a merge carried into this file, as its comment line names them.</summary>
    private static HashSet<(string, string)> Marked(string compose) =>
        compose.Split('\n').Where(l => l.StartsWith(Mark, StringComparison.Ordinal)).SelectMany(l => l[Mark.Length..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Select(w => w.Split('/', 2)).Where(w => w.Length == 2).Select(w => (w[0], w[1])).ToHashSet();

    public static Compared Compare(string project, FileSet? basis, FileSet mine, FileSet theirs)
    {
        var own = new List<string>();
        var kept = new List<KeptEntry>();
        var carried = basis is null ? [] : Marked(basis.Compose);

        // ---- the settings file (read line by line, whatever the Compose files are)
        var (ms, ts) = (Settings(mine.Env), Settings(theirs.Env));
        var bs = basis is null ? null : Settings(basis.Env).Where(e => !carried.Contains(("", e.Key))).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        // a value over several lines ends the reading: what comes after it is not seen, so a file that would be replaced is not
        if (EnvFile.Parse(mine.Env).Why is not null && mine.Env != theirs.Env && mine.Env != basis?.Env) own.Add("the settings file");
        foreach (var name in Both(ms.Keys, bs?.Keys ?? Enumerable.Empty<string>()).Where(n => n != InstallRules.ProxyTrustedName))
        {
            var (mh, th) = (ms.TryGetValue(name, out var mv), ts.TryGetValue(name, out var tv));
            string? bv = null;
            var bh = bs is not null && bs.TryGetValue(name, out bv);
            // (an entry carried before has no value of the recipe to tell a change of the recipe by)
            if (mh && (bs is null ? !th || tv != mv : !bh || bv != mv)) kept.Add(new KeptEntry("", name, mv, th && tv != mv && !carried.Contains(("", name)) && (!bh || tv != bv)));
            else if (!mh && bh && th) own.Add("settings: " + name + " (removed)");
        }

        var t = Parse(project, theirs);
        var m = Parse(project, mine);
        var b = basis is null ? null : Parse(project, basis);
        if (m is null || t is null)
        {
            // a file the reader cannot follow is taken as it is: unchanged since the installer wrote it, or somebody's own
            if (basis is null || basis.Compose != mine.Compose) own.Add("the compose file");
            return new Compared(own, kept);
        }

        // ---- the services
        var (mServices, mFilled, tServices, tFilled) = (Services(m.Raw), Services(m.Filled), Services(t.Raw), Services(t.Filled));
        var bServices = b is null ? null : Services(b.Raw);
        var bFilled = b is null ? null : Services(b.Filled);
        foreach (var name in Both(mServices.Keys, bServices?.Keys ?? Enumerable.Empty<string>()))
        {
            var inMine = mServices.ContainsKey(name);
            var inTheirs = tServices.ContainsKey(name);
            var inBase = bServices?.ContainsKey(name) == true;
            if (!inMine) { if (inTheirs) own.Add("service " + name + " (removed)"); continue; }
            if (!inTheirs || bServices is not null && !inBase)
            {
                if (!inTheirs || !Same(mServices, mFilled, tServices, tFilled, name)) own.Add("service " + name + (bServices is null ? "" : " (added)"));
                continue;
            }
            var (mine1, mine2, theirs1, theirs2) = (Of(mServices, name), Of(mFilled, name), Of(tServices, name), Of(tFilled, name));
            var base1 = bServices is null ? null : Of(bServices, name);
            var base2 = bFilled is null ? null : Of(bFilled, name);
            foreach (var key in Both(mine1.Keys, base1?.Keys ?? Enumerable.Empty<string>()).Where(k => !NotCompared(k)))
            {
                var change = base1 is null ? !Holds(theirs1.GetValueOrDefault(key), mine1[key]) && !Holds(theirs2.GetValueOrDefault(key), mine2[key])
                    : !Same(mine1, mine2, base1, base2!, key) && !Same(mine1, mine2, theirs1, theirs2, key);
                if (change) own.Add(name + ": " + key);
            }
            // a newer tag or fingerprint of the same image is the updates' and the recipe's; another image in the service's place is somebody's own
            var image = Image(mine2);
            if (image is not null && image != Image(theirs2) && (base2 is null || image != Image(base2))) own.Add(name + ": image");
            var (me, mf, te, tf) = (Env(mine1), Env(mine2), Env(theirs1), Env(theirs2));
            var be = base1 is null ? null : Env(base1);
            var bf = base2 is null ? null : Env(base2);
            foreach (var entry in Both(me.Keys, be?.Keys ?? Enumerable.Empty<string>()).Where(n => n != InstallRules.ProxyTrustedName))
            {
                var recipeHas = te.ContainsKey(entry) && Same(me, mf, te, tf, entry);
                var baseHas = be is not null && be.ContainsKey(entry) && !carried.Contains((name, entry));
                if (me.ContainsKey(entry))
                {
                    if (recipeHas || baseHas && Same(me, mf, be!, bf!, entry)) continue;
                    kept.Add(new KeptEntry(name, entry, me[entry] as string, te.ContainsKey(entry) && !carried.Contains((name, entry)) && (!baseHas || !Same(te, tf, be!, bf!, entry))));
                }
                else if (baseHas && te.ContainsKey(entry)) own.Add(name + ": environment " + entry + " (removed)");
            }
        }

        // ---- what stands beside the services
        foreach (var section in Both(m.Raw.Keys, b?.Raw.Keys ?? Enumerable.Empty<string>()).Where(Section))
        {
            var (mine1, theirs1) = (m.Raw.GetValueOrDefault(section) as Tree ?? new Tree(), t.Raw.GetValueOrDefault(section) as Tree ?? new Tree());
            var base1 = b?.Raw.GetValueOrDefault(section) as Tree;
            foreach (var key in Both(mine1.Keys, base1?.Keys ?? Enumerable.Empty<string>()))
            {
                var inTheirs = theirs1.ContainsKey(key);
                var change = b is null ? !inTheirs || !Holds(theirs1[key], mine1[key])
                    : (mine1.ContainsKey(key) != (base1?.ContainsKey(key) == true) || Text(mine1.GetValueOrDefault(key)) != Text(base1?.GetValueOrDefault(key)))
                      && (mine1.ContainsKey(key) != inTheirs || Text(mine1.GetValueOrDefault(key)) != Text(theirs1.GetValueOrDefault(key)));
                if (change) own.Add(section + ": " + key);
            }
        }
        return new Compared(own, kept);
    }

    /// <summary>
    /// The new files with the person's entries in them, and the comment line that names them; null when they cannot be written into the recipe's file. A setting that a carried entry names and the new settings lack is taken from <paramref name="mine"/>.
    /// </summary>
    public static FileSet? Carry(FileSet theirs, FileSet mine, IReadOnlyList<KeptEntry> kept)
    {
        if (kept.Count == 0) return theirs;
        var (compose, env) = (theirs.Compose, theirs.Env);
        var settings = Settings(mine.Env);
        bool Set(string name, string value)
        {
            if (Settings(env).TryGetValue(name, out var now) && now == value) return true;
            if (EnvFile.Set(env, name, value) is not { } next) return false;
            env = next;
            return true;
        }
        foreach (var e in kept.Where(e => e.Service.Length == 0))
            if (!Set(e.Name, e.Value ?? "")) return null;
        foreach (var service in kept.Where(e => e.Service.Length > 0).GroupBy(e => e.Service))
        {
            if (ComposeModel.Parse(compose).Model is not { } model || model.Services.FirstOrDefault(s => s.Name == service.Key) is not { Environment.Editable: true } found) return null;
            var entries = found.Environment.Value.Where(x => service.All(e => e.Name != x.Name)).Concat(service.Select(e => new EnvEntry(e.Name, e.Value))).ToList();
            if (model.Apply([new ServiceEdit(service.Key, Environment: entries)]).Text is not { } text) return null;
            compose = text;
            foreach (var e in service)
                foreach (Match x in Variable().Matches(e.Value ?? ""))
                {
                    var name = x.Groups[1].Success ? x.Groups[1].Value : x.Groups[4].Value;
                    if (name.Length > 0 && !Settings(env).ContainsKey(name) && settings.TryGetValue(name, out var value) && !Set(name, value)) return null;
                }
        }
        return new FileSet(Mark + " " + string.Join(", ", kept.Select(e => e.Service + "/" + e.Name)) + "\n" + compose, env);
    }
}
