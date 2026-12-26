using Base.Service;

namespace Base.Ui;

/// <summary>
/// The route and the permission of a part (design 5.2, PERF-01). Like a page, a part cannot be made without its permission (SEC-03); a part that needs no session says <see cref="PageAttribute.Public"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class PartAttribute : Attribute
{
    public string Route { get; }
    public string Permission { get; }

    public PartAttribute(string route, string permission)
    {
        if (string.IsNullOrWhiteSpace(route) || route[0] != '/') throw new ArgumentException("A part route starts with a slash.", nameof(route));
        if (string.IsNullOrWhiteSpace(permission)) throw new ArgumentException("A part names its permission.", nameof(permission));
        Route = route;
        Permission = permission;
    }
}

/// <summary>
/// A part: ONE component that a page asks for after it has been sent (see <see cref="Deferred"/>). It is a class like a page, with a route and a permission, and goes through the same guard,
/// the same budgets (calls, trips and size as a page; the time is 100 ms and not 30, because a part exists for what a page may not do in its own request) and the same <c>Server-Timing</c> and
/// <c>X-Base-Counts</c>. A request for a part reads the caller and nothing else of the shell. Its answer is the component alone, without head and shell; asked for directly in a browser (no loader
/// header, <c>Accept</c> takes HTML) it is a small whole page with the shell around the part, so the link a page without script shows leads somewhere that works.
/// </summary>
public abstract class Part
{
    /// <summary>The header the loader sends; a request without it from a browser is a person who opened the address.</summary>
    public const string Marker = "X-Base-Part";

    /// <summary>The time a part may take on the server: 100 ms (PERF-01).</summary>
    public const int Milliseconds = 100;

    /// <summary>Fetches all the data the part needs (it may await); <see cref="Define"/> awaits nothing.</summary>
    public abstract ValueTask Load(PageContext c);

    /// <summary>The one component of the part.</summary>
    public abstract IComponent Define();

    /// <summary>The heading of the small whole page, a text key; null for a page without a head (the part is the page).</summary>
    public virtual string? TitleKey => null;
}

/// <summary>The part as a page, for the request of a person who opened its address: the shell around it, the same guard and the same data.</summary>
internal sealed class PartPage(Part part) : Page
{
    public Part Part => part;

    public override ValueTask Load(PageContext c) => part.Load(c);

    public override void Define(PageBody page)
    {
        if (part is Widget) { if (part.TitleKey is { } widgetKey) page.Title(widgetKey); page.Bare().Add(part.Define()); return; }
        if (part.TitleKey is { } key) page.Title(key); else page.WithoutHead();
        page.Add(part.Define());
    }
}

/// <summary>
/// The parts of the server by their routes, so a page writes a part of an address into itself (<see cref="Deferred"/>): the path, its route values and query as a request of its own would read them, with this request's headers and person. No HTTP call.
/// </summary>
internal sealed class InlineParts(Microsoft.AspNetCore.Routing.IInlineConstraintResolver constraints)
{
    private readonly List<(Microsoft.AspNetCore.Routing.Template.RouteTemplate Template, Microsoft.AspNetCore.Routing.Template.TemplateMatcher Matcher, PageRunner Runner)> _parts = [];

    public void Add(string route, PageRunner runner)
    {
        var template = Microsoft.AspNetCore.Routing.Template.TemplateParser.Parse(route.TrimStart('/'));
        _parts.Add((template, new Microsoft.AspNetCore.Routing.Template.TemplateMatcher(template, []), runner));
    }

    /// <summary>The part that answers this address and the request it would have been, or null.</summary>
    public (PageRunner Runner, Microsoft.AspNetCore.Http.HttpContext Request)? Find(Microsoft.AspNetCore.Http.HttpContext from, string address)
    {
        var cut = address.IndexOf('#');
        if (cut >= 0) address = address[..cut];
        var q = address.IndexOf('?');
        var path = Microsoft.AspNetCore.Http.PathString.FromUriComponent(q < 0 ? address : address[..q]);
        // the order of the routes: a literal segment before a parameter, as routing does
        foreach (var (template, matcher, runner) in _parts.OrderBy(p => p.Template.Parameters.Count))
        {
            var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary();
            if (!matcher.TryMatch(path, values) || !Holds(template, values)) continue;
            var asked = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = from.RequestServices };
            var request = asked.Request;
            foreach (var header in from.Request.Headers) request.Headers[header.Key] = header.Value;
            request.Headers[Part.Marker] = "1";
            request.Method = "GET";
            request.Scheme = from.Request.Scheme;
            request.Host = from.Request.Host;
            request.PathBase = from.Request.PathBase;
            request.Path = path;
            request.QueryString = q < 0 ? default : new Microsoft.AspNetCore.Http.QueryString(address[q..]);
            request.RouteValues = values;
            asked.Connection.RemoteIpAddress = from.Connection.RemoteIpAddress;
            asked.RequestAborted = from.RequestAborted;
            return (runner, asked);
        }
        return null;
    }

    private bool Holds(Microsoft.AspNetCore.Routing.Template.RouteTemplate template, Microsoft.AspNetCore.Routing.RouteValueDictionary values)
    {
        foreach (var parameter in template.Parameters)
            foreach (var inline in parameter.InlineConstraints)
                if (values.ContainsKey(parameter.Name!) && constraints.ResolveConstraint(inline.Constraint) is { } constraint && !constraint.Match(null, null, parameter.Name!, values, Microsoft.AspNetCore.Routing.RouteDirection.IncomingRequest)) return false;
        return true;
    }
}
