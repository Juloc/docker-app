using Base.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;

namespace Base.Ui;

/// <summary>
/// Back means back after Save and Delete (decision 1061): the form says where the person came from (<c>_back</c>, Return.js, one address a line) and this says whether the post goes there instead of the page's own target.
/// Only addresses of pages that a person looks at count: a local path of at most <see cref="MaxLength"/> characters that a mapped page answers by GET and that is not public, not post-only, not one another site sends people to and not under a door.
/// The pages are the ones <c>MapPages</c> mapped, so nothing else (a door, an API, a file) can be named. The rights are checked by the page itself, as for any address.
/// </summary>
internal sealed class BackPlaces(IInlineConstraintResolver constraints)
{
    public const string Field = "_back";
    public const int Most = 5, MaxLength = 2000;

    /// <summary>The cookie's value in the header: a browser keeps about 4 KB, so the list is cut from its end.</summary>
    private const int CookieRoom = 3800;

    private static readonly string[] Doors = ["/setup", "/connect", "/outside", "/sign-in", "/api"];

    private sealed record Route(TemplateMatcher Matcher, (string Name, IRouteConstraint Constraint)[] Checks, decimal Order, bool EndsInParameter, bool Landable);

    private readonly List<Route> _routes = [];

    public void Add(PageAttribute info)
    {
        var template = TemplateParser.Parse(info.Route.TrimStart('/'));
        var checks = (from part in template.Parameters from inline in part.InlineConstraints select (part.Name!, constraints.ResolveConstraint(inline.Constraint)!)).ToArray();
        var last = template.Segments.Count > 0 ? template.Segments[^1].Parts : null;
        _routes.Add(new(new TemplateMatcher(template, new RouteValueDictionary()), checks, RoutePrecedence.ComputeInbound(template), last?.Any(p => p.IsParameter) == true,
            !info.PostOnly && !info.IsPublic && !info.BounceCrossSite));
        _routes.Sort(static (a, b) => a.Order.CompareTo(b.Order));
    }

    private Route? Find(string path)
    {
        var decoded = PathString.FromUriComponent(path);
        foreach (var route in _routes)
        {
            var values = new RouteValueDictionary();
            if (route.Matcher.TryMatch(decoded, values) && route.Checks.All(c => c.Constraint.Match(null, null, c.Name, values, RouteDirection.IncomingRequest))) return route;
        }
        return null;
    }

    private static string PathOf(string address) => address.IndexOfAny(['?', '#']) is var at && at >= 0 ? address[..at] : address;

    private static bool Same(string a, string b) => string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    private static bool Under(string path, string folder) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path.Length == folder.Length || path[folder.Length] == '/');

    /// <summary>Whether a post may land on this address. What fails is dropped silently.</summary>
    public bool Allowed(string address)
    {
        if (address.Length > MaxLength || !RequestChecks.IsLocalPath(address)) return false;
        foreach (var c in address) if (c is <= ' ' or > '~' or '#') return false;      // as the browser writes an address: anything else could not stand in a header
        var path = PathOf(address);
        if (path.Contains("//", StringComparison.Ordinal) || path.Contains("%2e", StringComparison.OrdinalIgnoreCase) || path.Contains("%2f", StringComparison.OrdinalIgnoreCase) || path.Contains("%5c", StringComparison.OrdinalIgnoreCase)) return false;
        if (path.Split('/').Any(s => s is "." or "..")) return false;
        if (Doors.Any(door => Under(path, door))) return false;
        return Find(path) is { Landable: true };
    }

    /// <summary>
    /// The places a finished post goes to instead of <paramref name="to"/>, the first one first; null keeps <paramref name="to"/>. The page's own target counts as "finished" when it is above the posted page, a page of one thing
    /// (its route ends in a parameter) or a place of the app; any other target is a next step.
    /// </summary>
    public List<string>? Instead(string to, string posted, string sent, IEnumerable<string>? places)
    {
        if (sent.Length == 0 || !RequestChecks.IsLocalPath(to)) return null;
        var target = PathOf(to);
        if (Same(target, posted)) return null;
        var above = posted.StartsWith(target.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);
        if (!above && places?.Any(p => Same(PathOf(p), target)) != true && Find(target) is not { EndsInParameter: true }) return null;
        var found = sent.Split('\n', Most + 1).Take(Most).Select(line => line.TrimEnd('\r')).Where(Allowed).ToList();
        if (found.Count == 0 || Same(PathOf(found[0]), target) && to.Contains('?')) return null;
        return found;
    }

    /// <summary>The cookie for the landing on <paramref name="at"/>: that address, the page's own target and the places still to try, one a line.</summary>
    public static string Cookie(string at, string fixedTo, IEnumerable<string> rest)
    {
        var value = at + "\n" + fixedTo;
        foreach (var one in rest)
        {
            var next = value + "\n" + one;
            if (Uri.EscapeDataString(next).Length > CookieRoom) break;
            value = next;
        }
        return value;
    }

    /// <summary>
    /// What a GET that found nothing does with the cookie: null when the cookie is none of this address. Else where to go (a place still to try, last the page's own target) and the cookie for it (null: none left).
    /// </summary>
    public (string To, string? Cookie)? Next(string? cookie, HttpRequest request)
    {
        if (cookie is null || cookie.Length > CookieRoom) return null;
        var lines = cookie.Split('\n');
        if (lines.Length < 2 || !IsFor(lines[0], request) || !RequestChecks.IsLocalPath(lines[1])) return null;
        for (var i = 2; i < lines.Length; i++)
            if (Allowed(lines[i]) && !IsFor(lines[i], request)) return (lines[i], Cookie(lines[i], lines[1], lines.Skip(i + 1)));
        return IsFor(lines[1], request) ? null : (lines[1], null);
    }

    /// <summary>Whether this request is a GET of exactly the address.</summary>
    public static bool IsFor(string address, HttpRequest request)
    {
        if (!RequestChecks.IsLocalPath(address)) return false;
        var at = address.IndexOf('?');
        var query = at < 0 ? "" : address[at..];
        return PathString.FromUriComponent(at < 0 ? address : address[..at]) == request.Path && query == (request.QueryString.Value ?? "");
    }
}
