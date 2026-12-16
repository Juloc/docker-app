using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Base.Web;

/// <summary>What kind of error a report is: an exception, or an answer with a status of 500 and more that no exception explains.</summary>
public static class ReportKind
{
    public const string Exception = "exception", Status = "status";
}

/// <summary>
/// One error as the app sends it to the hub (decision 784), with nothing personal in it: the kind, the exception's full type name, the fingerprint, at most <see cref="ErrorScrub.MaxFrames"/> frames of the app's own code
/// (<c>Namespace.Type.Method:line</c>, never a file path), the route TEMPLATE of the request (never the path or the query), the status, and for a hosted worker the worker's type name in <see cref="Source"/>.
/// It has no message, no value, no header, no cookie and no person: <see cref="ErrorScrub"/> never reads them.
/// </summary>
public sealed record ErrorReport(string Kind, string Type, string Fingerprint, IReadOnlyList<string> Frames, string? Path, int? Status, string? Source, DateTimeOffset Time);

/// <summary>
/// Makes an <see cref="ErrorReport"/> from an exception or from a status (decision 784). Pure: no clock, no request, no I/O. What is left out on purpose is what keeps it safe: the exception's message (it holds values, e-mail addresses, tokens),
/// <c>ToString()</c> (it holds the message and file paths), the data of the exception, and every frame of System, Microsoft and Npgsql (they say nothing of the app's own mistake and carry no line of it).
/// The fingerprint is the first 16 hex digits of the SHA-256 of the type and the frames without their lines, so the same mistake in the same place has the same fingerprint in every version and every process.
/// </summary>
public static class ErrorScrub
{
    public const int MaxFrames = 20, MaxText = 200;

    /// <summary>The namespaces whose frames are never kept: the platform, the web stack and the database driver.</summary>
    private static readonly string[] Foreign = ["System.", "Microsoft.", "Npgsql."];

    /// <summary>What an exception comes to once its stack is read: the type, the fingerprint and the frames. Kept per throw site, so the same mistake costs the full scrub (file info, SHA-256) once.</summary>
    private sealed record Scrubbed(string Type, string Fingerprint, string[] Frames);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, long), Scrubbed> Cache = new();

    /// <summary>How many throw sites the cache holds before it starts again (a bound, never a policy: a site is a few hundred bytes).</summary>
    internal const int MaxCached = 1000;

    /// <summary>The report of an exception. <paramref name="route"/> is the route template of the request (null for a worker or an address no endpoint answers), <paramref name="source"/> the type name of the worker (null for a request).</summary>
    public static ErrorReport FromException(Exception e, string? route, int? status, string? source, DateTimeOffset time)
    {
        var shown = Unwrap(e);
        // the cheap look first: the methods and IL offsets of the stack, with no file or line (that needs the symbol file); the same throw site is the same mistake and is answered from the cache
        var site = Site(shown);
        Scrubbed result;
        if (site != 0 && Cache.TryGetValue((shown.GetType(), site), out var hit)) result = hit;
        else
        {
            result = Build(shown);
            if (site != 0)
            {
                if (Cache.Count >= MaxCached) Cache.Clear();
                Cache[(shown.GetType(), site)] = result;
            }
        }
        return new ErrorReport(ReportKind.Exception, result.Type, result.Fingerprint, result.Frames, Template(route), status, source is null ? null : Cut(source), time);
    }

    /// <summary>Whether the throw site of this exception is in the cache (for the tests).</summary>
    internal static bool IsCached(Exception e)
    {
        var shown = Unwrap(e);
        var site = Site(shown);
        return site != 0 && Cache.ContainsKey((shown.GetType(), site));
    }

    /// <summary>A number for the stack of the exception and of what it holds (the method and the IL offset of every frame, no file info); 0 when it cannot be made (then nothing is cached).</summary>
    private static long Site(Exception shown)
    {
        try
        {
            var hash = 14695981039346656037UL;
            for (var x = (Exception?)shown; x is not null; x = x.InnerException)
            {
                foreach (var frame in new StackTrace(x, false).GetFrames())
                {
                    hash = (hash ^ (ulong)(frame.GetMethod()?.MethodHandle.Value ?? 0)) * 1099511628211UL;
                    hash = (hash ^ (uint)frame.GetILOffset()) * 1099511628211UL;
                }
                hash = (hash ^ 0xFF) * 1099511628211UL;         // where one exception ends
            }
            return hash == 0 ? 1 : (long)hash;
        }
        catch (Exception) { return 0; }
    }

    private static Scrubbed Build(Exception shown)
    {
        var frames = Own(shown);
        // a wrapper the framework added (a failure of the host, a re-thrown exception) has no frame of ours: the frames of what it holds say more
        for (var inner = shown.InnerException; frames.Count == 0 && inner is not null; inner = inner.InnerException) frames = Own(inner);
        var type = TypeName(shown.GetType());
        return new Scrubbed(type, Fingerprint(type, frames.Select(f => f.Name)), [.. frames.Select(f => f.Line > 0 ? $"{f.Name}:{f.Line}" : f.Name)]);
    }

    /// <summary>The report of an answer with a status of 500 or more that no exception explains (the type is <c>http.500</c>; the route is part of the fingerprint, since there is no frame).</summary>
    public static ErrorReport FromStatus(int status, string? route, DateTimeOffset time)
    {
        var type = "http." + status;
        var path = Template(route);
        return new ErrorReport(ReportKind.Status, type, Fingerprint(type, [path ?? "-"]), [], path, status, null, time);
    }

    /// <summary>The first 16 hex digits of the SHA-256 of the type and the frame names (without lines), one per line.</summary>
    public static string Fingerprint(string type, IEnumerable<string> frameNames)
    {
        var text = type + "\n" + string.Join('\n', frameNames);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>
    /// The route template as a report holds it: <c>{id?}</c>, <c>{id:int}</c> and <c>{**rest}</c> stay as written, a missing leading slash is added (<c>items/{id}</c> is <c>/items/{id}</c>, an empty template is <c>/</c>), and a real query string
    /// (a <c>?</c> outside the braces) or a fragment makes it nothing: that is a raw address, never a template. Null is nothing.
    /// </summary>
    internal static string? Template(string? route)
    {
        if (route is null) return null;
        var depth = 0;
        foreach (var c in route)
        {
            if (c == '{') depth++;
            else if (c == '}') depth = Math.Max(0, depth - 1);
            else if ((c == '?' && depth == 0) || c == '#' || char.IsControl(c)) return null;
        }
        return Cut(route.StartsWith('/') ? route : "/" + route);
    }

    private static string Cut(string text) => text.Length <= MaxText ? text : text[..MaxText];

    /// <summary>The exception a wrapper only carries: an <see cref="AggregateException"/> of one, a <see cref="TargetInvocationException"/>.</summary>
    internal static Exception Unwrap(Exception e)
    {
        while (true)
        {
            if (e is AggregateException { InnerExceptions.Count: 1 } a) e = a.InnerExceptions[0];
            else if (e is TargetInvocationException { InnerException: { } t }) e = t;
            else return e;
        }
    }

    /// <summary>
    /// A client that went away is no mistake of the app: a broken connection (<see cref="IOException"/>, Kestrel's <c>ConnectionAbortedException</c>) with no frame of the app's own code under it, like a cancelled request. An IOException the app's own code
    /// raised (a file, a disk) has its frames and is reported.
    /// </summary>
    internal static bool IsClientAbort(Exception e, ErrorReport report) =>
        report.Frames.Count == 0 && Unwrap(e) is IOException or Microsoft.AspNetCore.Connections.ConnectionAbortedException;

    /// <summary>The full type name (a nested type as <c>Outer.Inner</c>) without the arguments of a generic type (they are assembly-qualified names and may name more than the type).</summary>
    internal static string TypeName(Type t)
    {
        var name = (t.IsGenericType ? t.GetGenericTypeDefinition().FullName : t.FullName) ?? t.Name;
        var bracket = name.IndexOf('[');
        return Cut((bracket < 0 ? name : name[..bracket]).Replace('+', '.'));      // a nested type is Outer.Inner
    }

    private static List<(string Name, int Line)> Own(Exception e)
    {
        var frames = new List<(string Name, int Line)>();
        StackTrace trace;
        try { trace = new StackTrace(e, true); }
        catch (Exception) { return frames; }       // a stack that cannot be read is no stack
        foreach (var frame in trace.GetFrames())
        {
            if (frames.Count >= MaxFrames) break;
            if (frame.GetMethod() is { } method && Name(method) is { } name) frames.Add((name, Math.Max(0, frame.GetFileLineNumber())));
        }
        return frames;
    }

    /// <summary><c>Namespace.Type.Method</c> of a method of the app's own code; null for System, Microsoft and Npgsql and for a method without a type. Compiler-made names (an async method, a lambda, a local function) are given back as the method the person wrote.</summary>
    internal static string? Name(MethodBase method)
    {
        var type = method.DeclaringType;
        if (type is null) return null;
        var name = method.Name;
        // an async method lives in a type named <Method>d__N, a lambda in a method named <Method>b__N_M of a closure class, a local function in a method named <Method>g__Local|N_M (of its own type or a closure class); either way the name is inside the angle brackets
        if (name.StartsWith('<') || Generated(type)) name = Unmangle(name.StartsWith('<') ? name : type.Name);
        while (type is not null && Generated(type)) type = type.DeclaringType;
        if (type is null) return null;
        return Keep(TypeName(type), name);
    }

    /// <summary>Keeps <c>Type.Method</c> unless the type is foreign (System, Microsoft, Npgsql). Pure, so the rule is tested by itself.</summary>
    internal static string? Keep(string typeName, string method) =>
        Foreign.Any(f => typeName.StartsWith(f, StringComparison.Ordinal)) || method.Length == 0 ? null : typeName + "." + method;

    private static bool Generated(Type t) => t.Name.StartsWith('<') || t.Name.Contains("DisplayClass", StringComparison.Ordinal);

    /// <summary><c>&lt;Run&gt;d__5</c> is <c>Run</c>; <c>&lt;&lt;Run&gt;b__0&gt;d</c> is <c>Run</c>; <c>&lt;Run&gt;g__Local|3_0</c> is <c>Run.Local</c>.</summary>
    internal static string Unmangle(string raw)
    {
        if (!raw.StartsWith('<')) return raw.Contains("DisplayClass", StringComparison.Ordinal) ? "" : raw;
        var depth = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '<') depth++;
            else if (raw[i] == '>' && --depth == 0)
            {
                var inner = Unmangle(raw[1..i]);
                var rest = raw[(i + 1)..];
                if (rest.StartsWith("g__", StringComparison.Ordinal) && rest.IndexOf('|') is > 3 and var bar) return inner + "." + rest[3..bar];
                return inner;
            }
        }
        return raw;
    }
}
