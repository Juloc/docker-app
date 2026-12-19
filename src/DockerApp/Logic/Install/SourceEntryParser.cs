using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DockerApp.Stacks;

namespace DockerApp.Install;

/// <summary>An entry of a source as it was read from one file: the fields the lists show and the whole parsed block as JSON.</summary>
public sealed record ParsedEntry(string Id, string Name, string? Tagline, string? Description, string? Category, string? IconUrl, string? Homepage, string FieldsJson);

/// <summary>What reading one file came to: not an entry at all (no <c>x-matos</c> block), an entry, or the reasons it is refused. <see cref="Id"/> is the id when it could be told.</summary>
public sealed record EntryRead(bool IsEntry, ParsedEntry? Entry, IReadOnlyList<string> Errors, string? Id)
{
    public bool Ok => Entry is not null && Errors.Count == 0;
}

/// <summary>
/// Reads the block <c>x-matos</c> of a Compose file of a source (decision 182). Pure: the file is read with <see cref="MiniYaml"/>, every rule is a per-file error (a word of the field and of the rule), and a file with an error is never listed as an app.
/// The Compose rules of the file itself (<see cref="ComposeCheck"/>) are not here: the desk asks them afterwards.
/// </summary>
public static partial class SourceEntryParser
{
    public const string FileName = "matos.yml", Block = "x-matos";
    public const int MaxText = 4000;

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]{0,60}[a-z0-9])?\z")] private static partial Regex IdPattern();
    [GeneratedRegex(@"^[a-z][a-z0-9]*(\.[a-z][a-z0-9]*)?\z")] private static partial Regex CapabilityPattern();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,63}\z")] private static partial Regex VariableKey();
    [GeneratedRegex(@"^[a-z][a-z0-9_-]{0,29}\z")] private static partial Regex Word();
    [GeneratedRegex(@"(?m)^x-matos[ \t]*:")] private static partial Regex HasBlock();

    /// <summary>The roles an entry may have: apps only. The roles of the engine (the proxy, the address service, Docker, sign-in, mail, the AI) are refused.</summary>
    private static readonly string[] EngineRoles = ["proxy", "ddns", "docker", "identity", "mail", "ai"];

    /// <summary>A quick look: does the text carry the block at all (a file of a source without it is no entry).</summary>
    public static bool Mentions(string text) => HasBlock().IsMatch(text);

    /// <summary>The start path of an entry's page (<c>ui.path</c>): at most 200 characters, starts with <c>/</c>, no <c>//</c>, no <c>..</c>, no white space. The store asks it again where it hands the path on (decision 197).</summary>
    public static bool IsUiPath(string? path) =>
        path is { Length: > 0 and <= 200 } && path.StartsWith('/') && !path.Contains("//", StringComparison.Ordinal) && !path.Contains("..", StringComparison.Ordinal) && !path.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));

    /// <summary>An https address without credentials (what <c>homepage</c> may be); anything else is left out of the store's list (decision 197).</summary>
    public static bool IsHomepage(string? url) =>
        url is { Length: > 0 and <= 500 } && url.StartsWith("https://", StringComparison.Ordinal) && !url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0;

    /// <summary>Is this id a name an app may have (lowercase letters, digits and dashes)?</summary>
    public static bool IsId(string? id) => id is not null && IdPattern().IsMatch(id) && StackNames.IsValid(id);

    /// <param name="text">The Compose file.</param>
    /// <param name="fallbackId">The id when the block names none: the folder or the file name.</param>
    /// <param name="ownIds">The ids of our own catalog: an entry with one of them is refused.</param>
    public static EntryRead Read(string text, string? fallbackId, IReadOnlySet<string> ownIds)
    {
        YMap root;
        try { root = MiniYaml.Parse(text); }
        catch (YamlError e) { return new EntryRead(Mentions(text), null, [$"file: not readable ({e.Code}, line {e.Line})"], null); }
        if (root.Get(Block) is not { } block) return new EntryRead(false, null, [], null);
        var errors = new List<string>();
        void Fail(string where, string rule) { if (errors.Count < 8) errors.Add(where + ": " + rule); }
        if (block is not YMap b) { Fail(Block, "must be a mapping"); return new EntryRead(true, null, errors, null); }

        var services = Names(root.Get("services") as YMap);
        var json = new JsonObject();

        // the id: the one written, else the folder's or the file's name
        var id = Text(b, "id", 64, Fail) ?? fallbackId;
        if (id is null || !IsId(id)) { Fail("id", id is null ? "missing" : "lowercase letters, digits and dashes only"); id = null; }
        else if (ownIds.Contains(id)) Fail("id", "an id of our own catalog");
        else json["id"] = id;
        var name = Text(b, "name", 80, Fail);
        if (name is null) Fail("name", "required"); else json["name"] = name;
        string? tagline = Text(b, "tagline", 300, Fail), description = Text(b, "description", MaxText, Fail), category = Text(b, "category", 40, Fail);
        Put(json, "tagline", tagline); Put(json, "description", description); Put(json, "category", category);

        // what an engine is, and what only the owner's own apps may be
        var role = Text(b, "role", 30, Fail) ?? "app";
        if (role != "app") Fail("role", EngineRoles.Contains(role) ? "engine roles are refused" : "only the role app is accepted");
        json["role"] = "app";
        foreach (var k in new[] { "core", "provision" })
            if (b.Get(k) is { } v && !(v is YScalar { Text: null } || v is YScalar { Bool: false })) Fail(k, "refused");

        var icon = Link(b, "icon", true, Fail); Put(json, "icon", icon);
        var homepage = Link(b, "homepage", false, Fail); Put(json, "homepage", homepage);
        Put(json, "state", Word(b, "state", Fail)); Put(json, "stateNote", Text(b, "stateNote", 300, Fail)); Put(json, "signInNote", Text(b, "signInNote", 300, Fail));

        if (b.Get("screenshots") is { } shots)
        {
            var list = new JsonArray();
            if (shots is not YSeq ss || ss.Items.Count > 12) Fail("screenshots", "a list of at most 12");
            else foreach (var item in ss.Items)
                {
                    if (item is not YMap m) { Fail("screenshots", "each is {src, caption}"); continue; }
                    var src = Link(m, "src", true, (w, r) => Fail("screenshots." + w, r));
                    if (src is null) { Fail("screenshots.src", "required"); continue; }
                    list.Add(new JsonObject { ["src"] = src, ["caption"] = Text(m, "caption", 200, Fail) });
                }
            json["screenshots"] = list;
        }

        if (b.Get("ui") is { } ui)
        {
            if (ui is not YMap u) Fail("ui", "must be a mapping");
            else
            {
                var o = new JsonObject();
                var service = Text(u, "service", 63, (w, r) => Fail("ui." + w, r));
                if (service is not null && !services.Contains(service)) Fail("ui.service", "not a service of the file");
                Put(o, "service", service);
                foreach (var key in new[] { "port", "hostPort" })
                    if (u.Get(key) is { } pv)
                    {
                        if (pv is YScalar { Quoted: false, Text: { } pt } && int.TryParse(pt, System.Globalization.NumberStyles.None, null, out var port) && port is >= 1 and <= 65535) o[key] = port;
                        else Fail("ui." + key, "must be 1 to 65535");
                    }
                if (u.Get("path") is { } pa)
                {
                    var path = Text(u, "path", 200, (w, r) => Fail("ui." + w, r));
                    if (path is not null && !IsUiPath(path)) Fail("ui.path", "must start with / and have no space or ..");
                    else Put(o, "path", path);
                }
                Put(o, "signIn", Text(u, "signIn", 200, (w, r) => Fail("ui." + w, r)));
                if (u.Get("https") is { } h) { if (h is YScalar { Bool: { } hb }) o["https"] = hb; else Fail("ui.https", "true or false"); }
                json["ui"] = o;
            }
        }

        if (b.Get("shared") is { } shared)
        {
            var arr = new JsonArray();
            if (shared is not YSeq ss) Fail("shared", "must be a list");
            else foreach (var item in ss.Items)
                {
                    if (item is YScalar { Text: { } s } && services.Contains(s)) arr.Add(s); else Fail("shared", "each must be a service of the file");
                }
            json["shared"] = arr;
        }

        if (b.Get("platform") is { } platform)
        {
            var arr = new JsonArray();
            foreach (var item in platform is YSeq ps ? ps.Items : [platform])
            {
                if (item is YScalar { Text: { Length: > 0 and <= 60 } s } && !s.Any(char.IsControl)) arr.Add(s); else Fail("platform", "text or a list of text");
            }
            json["platform"] = arr;
        }

        var consumes = new JsonArray();
        if (b.Get("consumes") is { } cons)
        {
            if (cons is not YSeq cs || cs.Items.Count > 20) Fail("consumes", "a list of at most 20");
            else foreach (var item in cs.Items)
                {
                    if (item is not YMap m) { Fail("consumes", "each is {capability, version, params}"); continue; }
                    var cap = Text(m, "capability", 64, (w, r) => Fail("consumes." + w, r));
                    if (cap is null || !CapabilityPattern().IsMatch(cap)) { Fail("consumes.capability", "like area.verb or notify"); continue; }
                    consumes.Add(Consume(cap, Text(m, "version", 30, (w, r) => Fail("consumes." + w, r)), m.Get("params"), Fail));
                }
        }
        // the older words for the same thing: identity: {} and mail: {} mean consumes
        foreach (var legacy in new[] { "identity", "mail" })
            if (b.Get(legacy) is { } lv)
            {
                if (lv is YMap or YScalar { Text: null }) consumes.Add(Consume(legacy, null, lv, Fail)); else Fail(legacy, "must be a mapping");
            }
        if (consumes.Count > 0) json["consumes"] = consumes;

        if (b.Get("variables") is { } vars)
        {
            var arr = new JsonArray();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (vars is not YSeq vs || vs.Items.Count > 60) Fail("variables", "a list of at most 60");
            else foreach (var item in vs.Items)
                {
                    if (item is not YMap m) { Fail("variables", "each is a mapping"); continue; }
                    void F(string w, string r) => Fail("variables." + w, r);
                    var key = Text(m, "key", 64, F);
                    if (key is null || !VariableKey().IsMatch(key)) { Fail("variables.key", "letters, digits and _, not starting with a digit"); continue; }
                    if (!keys.Add(key)) { Fail("variables.key", "twice: " + key); continue; }
                    var o = new JsonObject { ["key"] = key };
                    Put(o, "label", Text(m, "label", 100, F)); Put(o, "type", Word(m, "type", F)); Put(o, "default", Text(m, "default", 500, F)); Put(o, "help", Text(m, "help", 500, F)); Put(o, "generate", Word(m, "generate", F));
                    foreach (var flag in new[] { "required", "hidden", "advanced" })
                        if (m.Get(flag) is { } fv) { if (fv is YScalar { Bool: { } fb }) o[flag] = fb; else Fail("variables." + flag, "true or false"); }
                    arr.Add(o);
                }
            json["variables"] = arr;
        }

        if (b.Get("folders") is { } folders)
        {
            var arr = new JsonArray();
            var volumes = root.Get("volumes") as YMap;
            var mounted = Mounted(root.Get("services") as YMap);
            if (folders is not YSeq fs || fs.Items.Count > 30) Fail("folders", "a list of at most 30");
            else foreach (var item in fs.Items)
                {
                    if (item is not YMap m) { Fail("folders", "each is a mapping"); continue; }
                    void F(string w, string r) => Fail("folders." + w, r);
                    var volume = Text(m, "volume", 63, F);
                    if (volume is null || volumes is null || !volumes.Has(volume)) { Fail("folders.volume", "not a volume of the file"); continue; }
                    if (volumes.Get(volume) is YMap vm && vm.Get("external") is { } ext && !(ext is YScalar { Bool: false } or YScalar { Text: null })) { Fail("folders.volume", "an external volume is refused"); continue; }
                    if (!mounted.Contains(volume)) { Fail("folders.volume", "not mounted by any service"); continue; }
                    var o = new JsonObject { ["volume"] = volume };
                    Put(o, "name", Text(m, "name", 100, F)); Put(o, "purpose", Text(m, "purpose", 300, F));
                    if (m.Get("readOnly") is { } ro) { if (ro is YScalar { Bool: { } rb }) o["readOnly"] = rb; else Fail("folders.readOnly", "true or false"); }
                    arr.Add(o);
                }
            json["folders"] = arr;
        }

        // what the entry says about itself in free form: kept, cut to a size
        foreach (var key in new[] { "credentials", "notes", "home" })
            if (b.Get(key) is { } free)
            {
                var node = Plain(free, 0);
                if (node is null || (node.ToJsonString().Length > 4000)) Fail(key, "too large or not plain text");
                else json[key] = node;
            }

        if (errors.Count > 0) return new EntryRead(true, null, errors, id);
        return new EntryRead(true, new ParsedEntry(id!, name!, tagline, description, category, icon, homepage, json.ToJsonString()), [], id);
    }

    // ---- reading fields

    private static void Put(JsonObject o, string key, string? value) { if (value is not null) o[key] = value; }

    private static JsonObject Consume(string capability, string? version, Y? parameters, Action<string, string> fail)
    {
        var o = new JsonObject { ["capability"] = capability };
        Put(o, "version", version);
        if (parameters is YMap pm)
        {
            var p = new JsonObject();
            foreach (var (k, v, _) in pm.Entries)
                if (v is YScalar { Text: { Length: <= 300 } t } && !t.Any(char.IsControl) && k.Length <= 64) p[k] = t; else fail("consumes.params", "text values only");
            o["params"] = p;
        }
        return o;
    }

    /// <summary>A text field: trimmed, no control characters, at most <paramref name="max"/> characters (a line break is allowed in a description).</summary>
    private static string? Text(YMap m, string key, int max, Action<string, string> fail)
    {
        if (m.Get(key) is not { } v) return null;
        if (v is not YScalar s) { fail(key, "must be text"); return null; }
        if (s.Text is null) return null;
        var t = s.Text.Trim();
        if (t.Length == 0) return null;
        if (t.Length > max) { fail(key, "longer than " + max); return null; }
        if (t.Any(c => char.IsControl(c) && c is not '\n')) { fail(key, "has a control character"); return null; }
        return t;
    }

    private static string? Word(YMap m, string key, Action<string, string> fail)
    {
        var t = Text(m, key, 30, fail);
        if (t is not null && !Word().IsMatch(t)) { fail(key, "lowercase letters, digits, - and _"); return null; }
        return t;
    }

    /// <summary>An https address, or (when <paramref name="relative"/>) a path inside the source's folder.</summary>
    private static string? Link(YMap m, string key, bool relative, Action<string, string> fail)
    {
        var t = Text(m, key, 500, fail);
        if (t is null) return null;
        if (t.Contains('\n')) { fail(key, "one line"); return null; }
        if (Uri.TryCreate(t, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && t.StartsWith("https://", StringComparison.Ordinal)) return t;
            fail(key, "an https address without credentials"); return null;
        }
        if (relative && !t.StartsWith('/') && !t.Contains("..", StringComparison.Ordinal) && !t.Contains('\\') && !t.Contains(':') && !t.Any(char.IsWhiteSpace)) return t;
        fail(key, relative ? "an https address or a path inside the folder" : "an https address");
        return null;
    }

    private static JsonNode? Plain(Y y, int depth)
    {
        if (depth > 4) return null;
        switch (y)
        {
            case YScalar s: return s.Text is null ? null : JsonValue.Create(s.Text.Length <= 500 ? s.Text : s.Text[..500]);
            case YSeq q:
                var a = new JsonArray();
                foreach (var i in q.Items.Take(50)) a.Add(Plain(i, depth + 1));
                return a;
            case YMap m:
                var o = new JsonObject();
                foreach (var (k, v, _) in m.Entries.Take(50)) if (k.Length <= 64) o[k] = Plain(v, depth + 1);
                return o;
        }
        return null;
    }

    // ---- what the Compose file has

    private static HashSet<string> Names(YMap? services) => services is null ? [] : [.. services.Entries.Select(e => e.Key)];

    /// <summary>The named volumes that a service mounts (the short form <c>name:/path</c> and the long form with <c>source</c>; a path is no volume).</summary>
    private static HashSet<string> Mounted(YMap? services)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (services is null) return set;
        foreach (var (_, svc, _) in services.Entries)
            if (svc is YMap sm && sm.Get("volumes") is YSeq list)
                foreach (var item in list.Items)
                {
                    string? source = item switch
                    {
                        YScalar { Text: { } t } => t.Split(':')[0],
                        YMap im => (im.Get("source") as YScalar)?.Text,
                        _ => null,
                    };
                    if (!string.IsNullOrEmpty(source) && source[0] is not ('/' or '.' or '~')) set.Add(source);
                }
        return set;
    }
}
