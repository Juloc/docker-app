using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Stacks;
using DockerApp.Updates;

namespace DockerApp;

/// <summary>One version of an app that the catalog names (DESIGN section 3: what the machine's copy holds per version). <c>Images</c> are the fingerprints of the entry's further images (<c>images</c> of the install block) at this version.</summary>
public sealed record CatalogVersion(string AppId, string Version, string Fingerprint, DateTimeOffset? MayRunFrom, bool Vetoed, bool AllowedNow, string? Notes = null, IReadOnlyDictionary<string, string>? Images = null);

/// <summary>The texts and dates of an app's page in the store.</summary>
public sealed record CatalogPage(StoreInfo Info, string? AddedAt, string? UpdatedAt);

/// <summary>The catalog as read: its state and all its versions.</summary>
public sealed record CatalogData(CatalogState State, IReadOnlyList<CatalogVersion> Versions, IReadOnlyList<CatalogInstall>? InstallList = null, IReadOnlySet<string>? SystemList = null, IReadOnlyDictionary<string, CatalogPage>? PageList = null)
{
    /// <summary>What the app pages of the store show (decision 216): the texts under <c>store</c> and the two dates; an app with none of them is not here.</summary>
    public CatalogPage? PageOf(string app) => PageList?.GetValueOrDefault(app);

    public static readonly CatalogData Missing = new(CatalogState.Missing, []);
    public static readonly CatalogData Refused = new(CatalogState.Refused, []);

    /// <summary>What the entries say about installing (slice 5, decision 73); an app without an <c>install</c> block is not here.</summary>
    public IReadOnlyList<CatalogInstall> Installs { get; } = InstallList ?? [];

    /// <summary>The apps the catalog marks <c>system</c> (decision 106), with or without an install block: they are updated, never removed or reinstalled.</summary>
    public IReadOnlySet<string> SystemApps { get; } = SystemList ?? new HashSet<string>();

    /// <summary>The apps that are system apps whatever the catalog says (decision 106): a catalog that is missing or refused must not open the way to remove the machine's own system.</summary>
    public static readonly IReadOnlySet<string> FallbackSystemApps = new HashSet<string>(["julos", "docker-app", "caddy", "ai"], StringComparer.Ordinal);

    /// <summary>The mark of the catalog, for the list.</summary>
    public bool IsMarked(string app) => SystemApps.Contains(app);

    /// <summary>For the refusals (uninstall, reinstall): marked by the catalog or one of the fixed names.</summary>
    public bool IsSystem(string app) => SystemApps.Contains(app) || FallbackSystemApps.Contains(app);

    /// <summary>The names of the apps that have an install block (the entry "Take into the store" is offered only for these).</summary>
    public IReadOnlySet<string> InstallNames() => Installs.Select(i => i.AppId).ToHashSet(StringComparer.Ordinal);

    public CatalogInstall? InstallOf(string app) => Installs.FirstOrDefault(i => i.AppId == app);

    /// <summary>Whether a version may run now: the machine's view says <c>allowed_now</c>; a plain catalog says <c>may_run_from</c>; a version with neither is taken as old enough (the first line and the catalog come from the same place, DESIGN 3).</summary>
    public static bool MayRun(CatalogVersion v, DateTimeOffset now) => v.AllowedNow || v.MayRunFrom is null || v.MayRunFrom <= now;

    /// <summary>The marks (decision 253), by <see cref="VersionMarks.Key"/>: <c>held</c> or <c>released</c>.</summary>
    public IReadOnlyDictionary<string, string> Marks { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether a new <c>-dev</c> version is offered as it appears (decision 220), or only once it is released: the first switch of the installation (decision 255).</summary>
    public DevVersions Dev { get; init; } = DevVersions.Offered;

    /// <summary>
    /// THE rule of whether a version counts (decisions 253, 255), for an app that runs <paramref name="running"/> (null: it does not run). The version that runs always counts, so a repair of it stays possible. Any other one must not be vetoed in the
    /// file nor held; a <c>-dev</c> version, when dev versions need a release, must be released or older than what runs.
    /// </summary>
    public bool Counts(CatalogVersion v, string? running)
    {
        if (v.Version == running) return true;
        var mark = Marks.GetValueOrDefault(VersionMarks.Key(v.AppId, v.Version));
        if (v.Vetoed || mark == "held") return false;
        return Dev == DevVersions.Offered || !CatalogFile.IsPreRelease(v.Version) || mark == "released" || running is not null && CatalogFile.Order(v.Version) < CatalogFile.Order(running);
    }

    /// <summary>
    /// THE rule of which version of an app of the catalog is meant (decision 220): the newest that counts and may run now, by <see cref="CatalogFile.Order"/> (dev versions included; a release stands above its own <c>-dev.n</c>). The store shows it,
    /// an install, a reinstall and a take-over take it.
    /// </summary>
    public CatalogVersion? InstallVersion(string app, DateTimeOffset now, string? running = null) => Versions.Where(v => v.AppId == app && Counts(v, running) && MayRun(v, now)).MaxBy(v => CatalogFile.Order(v.Version));

    /// <summary>
    /// The version for an app that is not installed here: <see cref="InstallVersion"/>, and when dev versions need a release and the app has neither a released one nor a release, the newest dev version that is not held (decision 255), or a fresh machine could
    /// install nothing.
    /// </summary>
    public CatalogVersion? FirstInstall(string app, DateTimeOffset now) =>
        InstallVersion(app, now) ?? (Dev == DevVersions.Offered || Versions.Any(v => v.AppId == app && Free(v) && (!CatalogFile.IsPreRelease(v.Version) || Marks.GetValueOrDefault(VersionMarks.Key(app, v.Version)) == "released")) ? null
            : Versions.Where(v => v.AppId == app && Free(v) && MayRun(v, now)).MaxBy(v => CatalogFile.Order(v.Version)));

    private bool Free(CatalogVersion v) => !v.Vetoed && Marks.GetValueOrDefault(VersionMarks.Key(v.AppId, v.Version)) != "held";

    /// <summary>Why <see cref="InstallVersion"/> found none: <c>not_released</c> when a version would be there but for a mark or the release rule, else <c>no_version</c>.</summary>
    public string NoneBecause(string app, DateTimeOffset now) => Versions.Any(v => v.AppId == app && !v.Vetoed && MayRun(v, now)) ? "not_released" : "no_version";

    /// <summary>
    /// What is offered to an app that runs <paramref name="running"/> (decision 220): <see cref="InstallVersion"/> when it is newer, else the newest version that counts and is newer but still waits for its day (shown with that day, applied by nobody);
    /// null when there is nothing newer.
    /// </summary>
    public CatalogVersion? Offered(string app, string running, DateTimeOffset now)
    {
        bool Newer(CatalogVersion? v) => v is not null && CatalogFile.Order(v.Version) > CatalogFile.Order(running);
        var may = InstallVersion(app, now, running);
        if (Newer(may)) return may;
        var waiting = Versions.Where(v => v.AppId == app && Counts(v, running)).MaxBy(v => CatalogFile.Order(v.Version));
        return Newer(waiting) ? waiting : null;
    }

    /// <summary>The apps whose image (the main one or a further one) is of this repository.</summary>
    private List<CatalogInstall> AppsOf(ImageRef image) =>
        [.. Installs.Where(i => Versions.Any(v => v.AppId == i.AppId) && new[] { i.Image }.Concat(i.Images.Values).Any(n => ImageRef.Parse(n) is { } of && of.Registry == image.Registry && of.Repository == image.Repository))];

    /// <summary>
    /// The version of the catalog an image reference names, of these apps: by its fingerprint (of the main or a further image), else by its tag. Null: the catalog does not know it.
    /// </summary>
    private CatalogVersion? Named(IReadOnlyList<CatalogInstall> apps, ImageRef image) =>
        Versions.FirstOrDefault(v => apps.Any(a => a.AppId == v.AppId) && (image.Digest is { } d ? v.Fingerprint == d || v.Images?.Values.Contains(d) == true : image.Tag is { } t && (v.Version == t || "v" + v.Version == t)));

    /// <summary>
    /// Whether an update the check found may still be offered and started (decision 253): asked at every read and again at the start, so a candidate found before a mark is gone at once. An image of a catalog app is offered only when the catalog knows the
    /// new version and it counts.
    /// </summary>
    public bool Offers(DockerApp.Updates.UpdateCandidate c)
    {
        if (State != CatalogState.Ok) return true;
        if (c.Source == "catalog" && c.App?.Split(' ') is [var app, var from])
            return Versions.FirstOrDefault(v => v.AppId == app && v.Version == c.To) is not { } wanted || Counts(wanted, from);
        if (ImageRef.Parse(c.NewRef.Length > 0 ? c.NewRef : c.Image) is not { } next || AppsOf(next) is not { Count: > 0 } apps) return true;
        var running = Named(apps, ImageRef.Parse(c.Image) is { } now ? now : next)?.Version;
        return Named(apps, next) is { } found && Counts(found, running);
    }

    /// <summary>Whether this image is one of a catalog app that does not count for an app that runs these fingerprints (a tool may not write it, decision 253).</summary>
    public bool Withheld(string reference, IReadOnlyCollection<string> runningPrints)
    {
        if (State != CatalogState.Ok || ImageRef.Parse(reference) is not { } image || AppsOf(image) is not { Count: > 0 } apps || Named(apps, image) is not { } wanted) return false;
        if (runningPrints.Contains(wanted.Fingerprint)) return false;
        var running = Versions.FirstOrDefault(v => apps.Any(a => a.AppId == v.AppId) && runningPrints.Contains(v.Fingerprint))?.Version;
        return !Counts(wanted, running);
    }
}

/// <summary>What becomes of a new <c>-dev</c> version (decision 255).</summary>
public enum DevVersions { Offered, NeedRelease }

/// <summary>
/// Reads the catalog file of this machine, strictly, once per look. Step D1 has no network: the file is a local one (<c>DOCKER_CATALOG</c>, else <c>catalog.json</c> in the data folder; the example is
/// <c>docs/catalog.example.json</c>). Later the machine's own copy, written by root, stands here (DESIGN section 3). Valid UTF-8 JSON, at most 256 KiB, every value by its pattern; a file that breaks one
/// rule is refused as a whole and the page says so. A description or a name is never read: only what a guard would read. The one text of a version that is read is its <c>notes</c> (slice 6, decision 74): at most 600 characters, shown on the Updates page as plain
/// text and never used by a guard.
/// </summary>
public sealed partial class CatalogFile(IConfiguration configuration, VersionMarks? marks = null)
{
    public const int MaxBytes = 256 * 1024;
    public const int MaxNotes = 600;

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,31}\z")] private static partial Regex AppPattern();
    [GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,5}(-dev\.\d{1,5})?\z")] private static partial Regex VersionPattern();
    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")] private static partial Regex FingerprintPattern();

    public string Path => configuration["DOCKER_CATALOG"] is { Length: > 0 } p ? p : System.IO.Path.Combine(configuration["BASE_DATA"] is { Length: > 0 } d ? d : "data", "catalog.json");

    public CatalogData Read()
    {
        try
        {
            var info = new FileInfo(Path);
            if (!info.Exists) return CatalogData.Missing;
            if (info.Length > MaxBytes) return CatalogData.Refused;
            var bytes = File.ReadAllBytes(Path);
            var data = Parse(bytes);
            return marks is null || data.State != CatalogState.Ok ? data : data with { Marks = marks.Current, Dev = marks.NeedRelease ? DevVersions.NeedRelease : DevVersions.Offered };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return CatalogData.Refused; }
    }

    /// <summary>Strict reading of the file's bytes. Public for the tests.</summary>
    public static CatalogData Parse(byte[] bytes)
    {
        try
        {
            if (HasKeyTwice(bytes)) return CatalogData.Refused;
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Array) return CatalogData.Refused;
            var found = new List<CatalogVersion>();
            var seen = new HashSet<string>();
            var installs = new List<CatalogInstall>();
            var system = new HashSet<string>(StringComparer.Ordinal);
            var pages = new Dictionary<string, CatalogPage>(StringComparer.Ordinal);
            foreach (var app in apps.EnumerateArray())
            {
                if (app.ValueKind != JsonValueKind.Object || Text(app, "id") is not { } id || !AppPattern().IsMatch(id) || !app.TryGetProperty("versions", out var versions) || versions.ValueKind != JsonValueKind.Array) return CatalogData.Refused;
                if (app.TryGetProperty("system", out var mark))
                {
                    if (mark.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return CatalogData.Refused;   // true or false, nothing else (decision 106)
                    if (mark.ValueKind == JsonValueKind.True) system.Add(id);
                }
                if (app.TryGetProperty("install", out var install))
                {
                    if (ParseInstall(id, install) is not { } made) return CatalogData.Refused;
                    installs.Add(made);
                }
                // presentation only: read leniently, a wrong value is left out and never refuses the catalog
                var info = app.TryGetProperty("store", out var shown) ? StoreInfo.Read(shown, []) : new StoreInfo();
                string? Date(string name) => Text(app, name) is { Length: <= 40 } d && DateTimeOffset.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _) ? d : null;
                var (added, updated) = (Date("added_at"), Date("updated_at"));
                if (info.HasText || added is not null || updated is not null) pages[id] = new CatalogPage(info, added, updated);
                foreach (var v in versions.EnumerateArray())
                {
                    if (v.ValueKind != JsonValueKind.Object) return CatalogData.Refused;
                    var version = Text(v, "version"); var fingerprint = Text(v, "fingerprint");
                    if (version is null || fingerprint is null || !VersionPattern().IsMatch(version) || !FingerprintPattern().IsMatch(fingerprint)) return CatalogData.Refused;
                    // the history only grows (T6): a version or a fingerprint named twice is a catalog that contradicts itself
                    if (!seen.Add(id + "/" + version) || !seen.Add(fingerprint)) return CatalogData.Refused;
                    DateTimeOffset? from = null;
                    if (v.TryGetProperty("may_run_from", out var f))
                    {
                        if (f.ValueKind != JsonValueKind.String || !DateTimeOffset.TryParse(f.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)) return CatalogData.Refused;
                        from = t;
                    }
                    string? notes = null;
                    if (v.TryGetProperty("notes", out var n))
                    {
                        notes = n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                        if (notes is null || notes.Length > MaxNotes || notes.Any(ch => char.IsControl(ch) && ch != '\n')) return CatalogData.Refused;
                    }
                    Dictionary<string, string>? extra = null;
                    if (v.TryGetProperty("images", out var prints))
                    {
                        if (prints.ValueKind != JsonValueKind.Object || prints.EnumerateObject().Count() > MaxImages) return CatalogData.Refused;
                        extra = [];
                        foreach (var q in prints.EnumerateObject())
                            if (!ImageNamePattern().IsMatch(q.Name) || q.Value.ValueKind != JsonValueKind.String || !FingerprintPattern().IsMatch(q.Value.GetString()!)) return CatalogData.Refused; else extra[q.Name] = q.Value.GetString()!;
                    }
                    found.Add(new CatalogVersion(id, version, fingerprint, from, Flag(v, "vetoed"), Flag(v, "allowed_now"), notes, extra));
                }
            }
            return new CatalogData(CatalogState.Ok, found, installs, system, pages);
        }
        catch (JsonException) { return CatalogData.Refused; }
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._/-]{0,127}\z")] private static partial Regex ImagePattern();
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,62}\z")] private static partial Regex ServicePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,31}\z")] private static partial Regex ImageNamePattern();
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]{0,62}\z")] private static partial Regex NetworkNamePattern();
    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,31}\z")] private static partial Regex SymbolPattern();
    [GeneratedRegex(@"^[a-z]{2,20}\z")] private static partial Regex HubScopePattern();

    public const int MaxCompose = 16 * 1024, MaxImages = 8, MaxOwnNetworks = 8;

    /// <summary>
    /// The <c>install</c> block of an entry, strictly (null: the whole catalog is refused). The image is a name without tag or fingerprint; the Compose text names the image only as <c>{{image}}</c> and holds no other double brace; reach is <c>home</c> or
    /// <c>internet</c> and a protected address needs the internet; an exception is checked as a person's grant is (<see cref="NewException"/>). A key it does not know is a refusal: a typo must not pass for a setting.
    /// </summary>
    private static CatalogInstall? ParseInstall(string id, JsonElement e)
    {
        string[] known = ["label", "image", "compose", "service", "port", "database", "reach", "protected", "exceptions", "data_volume", "data_user", "images", "owns_networks", "summary", "symbol", "hub_scopes"];
        if (e.ValueKind != JsonValueKind.Object || e.EnumerateObject().Any(p => !known.Contains(p.Name))) return null;
        var label = Text(e, "label") ?? id; var image = Text(e, "image"); var compose = Text(e, "compose"); var service = Text(e, "service");
        if (label.Length is 0 or > 60 || label.Any(char.IsControl) || image is null || !ImagePattern().IsMatch(image) || image.Contains('@') || compose is null || compose.Length is 0 or > MaxCompose || compose.Contains('\0')) return null;
        if (service is null || !ServicePattern().IsMatch(service) || !e.TryGetProperty("port", out var p) || !p.TryGetInt32(out var port) || port is < 1 or > 65535) return null;
        var reach = Text(e, "reach") ?? "home";
        var isProtected = Flag(e, "protected");
        if (reach is not ("home" or "internet") || isProtected && reach != "internet") return null;
        if (!compose.Contains(InstallRules.ImageWord, StringComparison.Ordinal)) return null;
        // further images by name (`{{image:name}}`): a name without tag or fingerprint, like the main image
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        if (e.TryGetProperty("images", out var more))
        {
            if (more.ValueKind != JsonValueKind.Object || more.EnumerateObject().Count() > MaxImages) return null;
            foreach (var q in more.EnumerateObject())
                if (!ImageNamePattern().IsMatch(q.Name) || q.Value.ValueKind != JsonValueKind.String || q.Value.GetString() is not { } other || !ImagePattern().IsMatch(other) || other.Contains('@')) return null; else images[q.Name] = other;
        }
        if (!InstallRules.WordsOk(compose, images.Keys)) return null;
        // the named networks the stack makes and owns (`owns_networks`): grantable names only, and never the shared proxy network
        var owned = new List<string>();
        if (e.TryGetProperty("owns_networks", out var own))
        {
            if (own.ValueKind != JsonValueKind.Array || own.GetArrayLength() > MaxOwnNetworks) return null;
            foreach (var q in own.EnumerateArray())
                if (q.ValueKind != JsonValueKind.String || q.GetString() is not { } net || !NetworkNamePattern().IsMatch(net) || !ComposeCheck.NetworkGrantable(net) || ComposeContext.DefaultExternal.Contains(net) || owned.Contains(net)) return null; else owned.Add(net);
        }
        var exceptions = new List<StackException>();
        if (e.TryGetProperty("exceptions", out var list))
        {
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 20) return null;
            foreach (var x in list.EnumerateArray())
            {
                if (x.ValueKind != JsonValueKind.Object || x.EnumerateObject().Any(q => q.Name is not ("kind" or "value" or "target" or "read_only" or "below"))) return null;
                var n = new NewException("x", Text(x, "kind") ?? "", Text(x, "value") ?? "", Text(x, "target") ?? "", Flag(x, "read_only"), Flag(x, "below"), "");
                if (n.Check() is not null) return null;
                exceptions.Add(n.Grant());
            }
        }
        // the store's tile: one sentence per language (de, en: at least one, 1 to 120 characters) and the name of a kit icon (the pattern only: the kit's set grows, an older docker app must not refuse the catalog for a new name)
        Dictionary<string, string>? summary = null;
        if (e.TryGetProperty("summary", out var sum))
        {
            if (sum.ValueKind != JsonValueKind.Object) return null;
            summary = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var q in sum.EnumerateObject())
                if (q.Name is not ("de" or "en") || q.Value.ValueKind != JsonValueKind.String || q.Value.GetString() is not { } line || line.Length is 0 or > 120 || line != line.Trim() || line.Any(char.IsControl)) return null; else summary[q.Name] = line;
            if (summary.Count == 0) return null;
        }
        string? symbol = null;
        if (e.TryGetProperty("symbol", out var sym) && (sym.ValueKind != JsonValueKind.String || (symbol = sym.GetString()) is null || !SymbolPattern().IsMatch(symbol))) return null;
        // the JulOS hub rights the app declares (0 to 8 words, no duplicate): shown and granted by JulOS, which decides and caps them; never checked against a list, a new right must not break an older docker app. An empty list counts as absent
        List<string>? hubScopes = null;
        if (e.TryGetProperty("hub_scopes", out var hs))
        {
            if (hs.ValueKind != JsonValueKind.Array || hs.GetArrayLength() > 8) return null;
            hubScopes = [];
            foreach (var w in hs.EnumerateArray())
                if (w.ValueKind != JsonValueKind.String || w.GetString() is not { } word || !HubScopePattern().IsMatch(word) || hubScopes.Contains(word)) return null; else hubScopes.Add(word);
            if (hubScopes.Count == 0) hubScopes = null;
        }
        var dataVolume = Text(e, "data_volume") ?? "data";
        if (!ServicePattern().IsMatch(dataVolume)) return null;
        var dataUser = 10020;
        if (e.TryGetProperty("data_user", out var u) && (!u.TryGetInt32(out dataUser) || dataUser is < 1 or > 65535)) return null;
        return new CatalogInstall(id, label, image, compose, service, port, Flag(e, "database"), reach, isProtected, exceptions, dataVolume, dataUser, images, owned, summary, symbol, hubScopes);
    }

    /// <summary>Whether an <c>install</c> block is one the store would read: the parser's own check, for the catalog build (which skips a bad app instead of writing a catalog the store refuses as a whole).</summary>
    public static bool InstallOk(string id, JsonElement block) => ParseInstall(id, block) is not null;

    /// <summary>An app id and a version as the catalog writes them, for the catalog build.</summary>
    public static bool IsAppId(string s) => AppPattern().IsMatch(s);
    public static bool IsVersion(string s) => VersionPattern().IsMatch(s);

    /// <summary>A key twice in one object is refused (a strict reader): the parser would silently take one of them.</summary>
    private static bool HasKeyTwice(byte[] bytes)
    {
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 8 });
        var keys = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject: keys.Push([]); break;
                case JsonTokenType.EndObject: keys.Pop(); break;
                case JsonTokenType.PropertyName: if (!keys.Peek().Add(reader.GetString()!)) return true; break;
            }
        }
        return false;
    }

    private static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    private static bool Flag(JsonElement o, string name) => o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;

    /// <summary>"1.4.2" or "1.5.0-dev.3" to a comparable number; the patterns above keep every part below 100000. A dev version sorts before its release (and after every older release).</summary>
    public static decimal Order(string version)
    {
        var dash = version.IndexOf('-');
        var p = (dash < 0 ? version : version[..dash]).Split('.');
        var core = long.Parse(p[0]) * 10_000_000_000L + long.Parse(p[1]) * 100_000L + long.Parse(p[2]);
        return core * 1_000_000m + (dash < 0 ? 999_999m : long.Parse(version[(version.LastIndexOf('.') + 1)..]));
    }

    /// <summary>A pre-release version (<c>X.Y.Z-dev.N</c>): the store marks it.</summary>
    public static bool IsPreRelease(string? version) => version is not null && version.Contains('-', StringComparison.Ordinal);
}
