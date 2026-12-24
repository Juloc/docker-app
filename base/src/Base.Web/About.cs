using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Web.Auth;

namespace Base.Web;

/// <summary>
/// <c>GET /api/about</c>: the app describes itself, once, from the one object that names it (<see cref="BaseAppOptions"/>). Anonymous, so it holds nothing
/// private: fixed fields only (CONTRACT-02). A hub, a launcher or a monitor builds its tile from this and needs no code that knows the app.
/// </summary>
internal static partial class Describe
{
    public const int PerMinute = 60;

    [GeneratedRegex("^[a-z][a-z0-9-]{0,31}$")]
    private static partial Regex Slug();

    /// <summary>Stops the start when the description is wrong, so an app never publishes nonsense.</summary>
    public static void Check(BaseAppOptions o)
    {
        if (!Slug().IsMatch(o.Id)) throw new InvalidOperationException($"The id '{o.Id}' of the app is not a slug (a-z, 0-9, dash).");
        if (string.IsNullOrWhiteSpace(o.Name) || o.Name.Length > 60) throw new InvalidOperationException("The name of the app is empty or longer than 60 characters.");
        if (o.LocalName is { } local && (BadName(local.En) || (local.De is not null && BadName(local.De)))) throw new InvalidOperationException("A local name of the app (LocalName) is empty or longer than 60 characters.");
        if (o.Dock && !o.Embeddable) throw new InvalidOperationException("Dock needs Embeddable: the pills go to the desk of the connected hub that frames the app.");
        if (o.AccentHue is < 0 or > 359) throw new InvalidOperationException("AccentHue is an angle from 0 to 359.");
        if (!o.Start.StartsWith('/') || o.Start.StartsWith("//", StringComparison.Ordinal)) throw new InvalidOperationException("Start is a path on the app's own address (it begins with one slash).");
        if (o.Description is { } d && (d.En.Length > 200 || (d.De?.Length ?? 0) > 200)) throw new InvalidOperationException("The description is longer than 200 characters.");
        if (o.Widgets.Count > Desk.WidgetCatalog.MaxPerApp) throw new InvalidOperationException($"An app declares at most {Desk.WidgetCatalog.MaxPerApp} widgets.");
        foreach (var w in o.Widgets)
        {
            if (!Desk.DeskRules.IsId(w.Id) || o.Widgets.Count(x => x.Id == w.Id) > 1) throw new InvalidOperationException($"The widget id '{w.Id}' is not a plain id or is declared twice.");
            if (string.IsNullOrWhiteSpace(w.Name.En) || w.Name.En.Length > Desk.WidgetCatalog.MaxName || (w.Name.De?.Length ?? 0) > Desk.WidgetCatalog.MaxName) throw new InvalidOperationException($"The name of the widget '{w.Id}' is empty or longer than {Desk.WidgetCatalog.MaxName} characters.");
            if (w.Sizes.Count == 0 || w.Sizes.Any(s => Base.Ui.WidgetSize.Parse(s) is null) || w.Sizes.Distinct().Count() != w.Sizes.Count) throw new InvalidOperationException($"The sizes of the widget '{w.Id}' are some of 1x1, 2x1 and 2x2, none twice.");
            if (!Desk.WidgetCatalog.PathOk(w.Path)) throw new InvalidOperationException($"The path of the widget '{w.Id}' is /widgets/<name>.");
            if (string.IsNullOrWhiteSpace(w.Permission)) throw new InvalidOperationException($"The widget '{w.Id}' names its permission.");
        }
        _ = new AppRoles(o.Roles);                  // throws when the roles are not valid
    }

    private static bool BadName(string? name) => string.IsNullOrWhiteSpace(name) || name.Length > 60;

    public static void MapAbout(this IEndpointRouteBuilder app, AppInfo info, BaseAppOptions options)
    {
        var about = new About(AppInfo.ContractVersion, info.Id, info.Name, options.Description ?? new Base.Core.Localized(info.Name), info.Version, info.BaseVersion,
            options.Icon, options.AccentHue, options.Start, [.. options.Roles], new EmbedInfo(false),
            options.Widgets.Count == 0 ? null : [.. options.Widgets.Select(w => new Desk.WidgetAbout(w.Id, w.Name, [.. w.Sizes], w.Path))],
            // how this app wants to be connected: the same return path, roles (signin_roles) and rights the connect page of the app sends and shows, so a hub's store asks exactly that and a reconnect asks nothing extra
            new ConnectInfo(BeginConnectAsk.ReturnPath, [.. options.Roles.Select(r => r.Key)], [.. AskRules.HubAllowed(options)]),
            options.LocalName is null ? null : new Base.Core.Localized(options.NameFor("en"), options.NameFor("de")));
        app.MapGet(RawDoors.About, (HttpContext ctx, RateLimit limit) =>
        {
            // a host without the hub's store says the app cannot be shown in the hub's window
            var hub = ctx.RequestServices.GetService<HubSettingsStore>();
            if (!limit.Allow("about", ctx.ClientIp(), PerMinute, out var wait)) return Base.Core.Error.TooMany(wait).ToHttp();
            // the one answer of the API a proxy or hub may keep for a few minutes: it is the same for everybody and holds nothing private
            ctx.Response.Headers.CacheControl = "public, max-age=300";
            // embed.hub: the app allows it and a hub is connected now, so the headers name it as the one allowed frame ancestor (SEC-01)
            return Results.Json(about with { Embed = new EmbedInfo(options.Embeddable && hub?.ActiveOrigin is not null) }, WebJson.Default.About);
        });
    }
}
