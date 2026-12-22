using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web;

/// <summary>
/// The anonymous description of the app for a hosting platform: <c>GET /api</c> (decision 782, CONTRACT-05). It is written once per language from what the app already declares (<see cref="BaseAppOptions"/>, <see cref="PlatformOptions"/>) and from the environment as it was at the start;
/// it holds names, labels and limits and NEVER a value, a key or an address, and it is the same for every caller who has no key (apart from the language of its texts, which follows <c>Accept-Language</c>); with the key of the platform the answer also names the pages only the administrator reaches, the patterns of the settings and which of them the environment fixes. The ETag is a hash of the bytes, so a platform that asks again gets a 304.
/// </summary>
internal sealed class PlatformDocs(BaseAppOptions options, AppInfo info, PlatformEnv env, TextCatalog texts, Microsoft.Extensions.Configuration.IConfiguration cfg, IServiceProvider services)
{
    /// <summary>The version of the platform contract (the field <c>contract</c> of <c>GET /api</c>; the hub contract of <c>/api/about</c> has its own).</summary>
    public const int Contract = 2;

    public sealed record Doc(byte[] Bytes, string ETag);

    private readonly ConcurrentDictionary<string, Doc> _docs = new();

    public PlatformOptions Platform => options.Platform ?? new PlatformOptions();

    /// <summary>The texts for this request's language (the browser's <c>Accept-Language</c>, else the family's default).</summary>
    public TextSet TextsOf(HttpContext ctx) => texts.For(null, ctx.Request.Headers.AcceptLanguage);

    /// <summary>The description in this language: <paramref name="full"/> for a caller with the key of the platform, else the public one (no page only the administrator reaches, no pattern of a setting, no word on which setting the environment fixes).</summary>
    public Doc For(TextSet set, bool full = false) => _docs.GetOrAdd(set.Language + (full ? "+" : "-"), _ => Build(set, full));

    /// <summary>A page that only the administrator reaches: its right is none of the session and none that another role holds.</summary>
    private bool AdminOnly(Place p) => p.Permission != Permissions.Session && !options.Roles.Any(r => r.Key != Permissions.AdminRole && r.Permissions?.Contains(p.Permission) == true);

    /// <summary>The roles, the most powerful first: the administrator, then the others in the order the app declared them.</summary>
    public IEnumerable<AppRole> RolesOrdered() => options.Roles.OrderBy(r => r.Key == Permissions.AdminRole ? 0 : 1);

    public bool IsFixed(PlatformField field) => PlatformEnv.Read(cfg, field.Env) is not null;

    private Doc Build(TextSet set, bool full)
    {
        var lang = set.Language;
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("contract", Contract);
            w.WriteStartObject("app");
            w.WriteString("id", info.Id);
            w.WriteString("name", info.Name);
            w.WriteString("description", (options.Description ?? new Localized(info.Name)).For(lang));
            w.WriteString("version", info.Version);
            w.WriteString("icon", options.Icon);
            w.WriteString("accent", Pwa.Hex(Pwa.Colours(options).Fill));
            w.WriteString("home", options.Start);
            w.WriteEndObject();
            w.WriteStartObject("auth");
            w.WriteBoolean("apiKey", env.HasApiKey);
            w.WriteBoolean("identity", services.GetService<OidcConfig>()?.Active == true);      // the outside sign-in of the environment is on (AUTH-19)
            w.WriteEndObject();

            w.WriteStartArray("pages");
            foreach (var p in options.Places.Where(p => !p.IsArea && (full || !AdminOnly(p))))
            {
                w.WriteStartObject();
                w.WriteString("path", p.Path);
                w.WriteString("label", TextOr(set, p.TextKey));
                w.WriteString("icon", p.Icon);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("state");
            foreach (var s in Platform.State)
            {
                w.WriteStartObject();
                w.WriteString("key", s.Key);
                w.WriteString("label", s.Label.For(lang));
                w.WriteString("widget", s.Widget);
                if (s.Icon is not null) w.WriteString("icon", s.Icon);
                if (s.Unit is not null) w.WriteString("unit", s.Unit);
                if (s.Decimals is { } d) w.WriteNumber("decimals", d);
                if (s.WarnAbove is { } warn) w.WriteNumber("warnAbove", warn);
                if (s.ErrorAbove is { } error) w.WriteNumber("errorAbove", error);
                if (s.Max is { } max) w.WriteNumber("max", max);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("configure");
            foreach (var f in Platform.Configure)
            {
                w.WriteStartObject();
                w.WriteString("key", f.Key);
                w.WriteString("label", f.Label.For(lang));
                w.WriteString("type", f.Type);
                w.WriteBoolean("required", f.Required);
                if (f.Type == "select")
                {
                    w.WriteStartArray("options");
                    foreach (var o in f.Options) { w.WriteStartObject(); w.WriteString("value", o.Value); w.WriteString("label", o.Label.For(lang)); w.WriteEndObject(); }
                    w.WriteEndArray();
                }
                if (f.Min is { } min) w.WriteNumber("min", min);
                if (f.Max is { } fmax) w.WriteNumber("max", fmax);
                if (full && f.Pattern is not null) w.WriteString("pattern", f.Pattern);
                if (f.Placeholder is not null) w.WriteString("placeholder", f.Placeholder.For(lang));
                if (f.Hint is not null) w.WriteString("hint", f.Hint.For(lang));
                w.WriteBoolean("restart", f.Restart);
                if (full) w.WriteBoolean("fixed", IsFixed(f));      // whether the platform's environment fixes it: a fact about the installation, never the value; only for the one who holds the key
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("actions");
            foreach (var a in Platform.Actions)
            {
                w.WriteStartObject();
                w.WriteString("id", a.Id);
                w.WriteString("label", a.Label.For(lang));
                w.WriteString("icon", a.Icon);
                w.WriteString("kind", a.Url is not null ? "link" : "post");
                w.WriteString("url", a.Url ?? PlatformApi.ActionPath(a.Id));
                if (a.Confirm is not null) w.WriteString("confirm", a.Confirm.For(lang));
                w.WriteBoolean("danger", a.Service is not null && (services.GetService(a.Service) as IService)?.Info.Danger == Danger.Dangerous);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("roles");
            foreach (var r in RolesOrdered()) { w.WriteStartObject(); w.WriteString("key", r.Key); w.WriteString("label", r.Name.For(lang)); w.WriteEndObject(); }
            w.WriteEndArray();

            w.WriteStartArray("permissions");
            foreach (var p in options.Roles.SelectMany(r => r.Permissions ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)) w.WriteStringValue(p);
            w.WriteEndArray();

            w.WriteStartArray("quotas");
            w.WriteEndArray();

            w.WriteStartArray("provides");
            foreach (var p in Provides()) w.WriteStringValue(p);
            w.WriteEndArray();

            w.WriteStartArray("consumes");
            foreach (var c in Consumes()) w.WriteStringValue(c);
            w.WriteEndArray();

            w.WriteStartObject("contributes");
            foreach (var (name, list) in Platform.Contributes) { w.WriteStartArray(name); foreach (var item in list) w.WriteStringValue(item); w.WriteEndArray(); }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        var bytes = ms.ToArray();
        return new Doc(bytes, "\"" + Convert.ToHexStringLower(SHA256.HashData(bytes))[..32] + "\"");
    }

    /// <summary>What the app offers: the scopes other apps may be granted (connect) and what it names itself.</summary>
    public IEnumerable<string> Provides() => (options.Connect?.Scopes.Select(s => s.Key) ?? []).Concat(Platform.Provides).Distinct(StringComparer.Ordinal);

    /// <summary>What the app takes: the rights it asks the hub for (the built-in ones it uses and its own), and what it names itself.</summary>
    public IEnumerable<string> Consumes() =>
        (options.BaseApp.HasFlag(BasePageSet.Ai) ? ["ai"] : Enumerable.Empty<string>()).Concat(options.SendsHubMessages ? ["notify"] : []).Concat(options.ErrorReports ? [AskRules.ReportScope] : []).Concat(AskRules.ExtraScopes(options)).Concat(Platform.Consumes).Distinct(StringComparer.Ordinal);

    private static string TextOr(TextSet set, string key) => set.TryGet(key, out var v) ? Encoding.UTF8.GetString(v) : key;
}
