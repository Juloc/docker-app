using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.RegularExpressions;

namespace Base.Ui;

/// <summary>
/// The pages an ordinary link opens as a window over the page (DIALOG-01, decision 1090): every page whose code calls <see cref="PageBody.AddDialog(DialogCard)"/> (any of them), found once at start in the compiled
/// code, so no app has to mark a page or a link. Their routes go to the browser as the module <c>c/dialog-pages.js</c>, which <c>DialogHost.js</c> matches a pressed link against. A page that shows its card only
/// sometimes is found too: an answer without a card is followed the ordinary way. <see cref="PageAttribute.Window"/> says otherwise where the search is wrong.
/// </summary>
internal static class DialogPages
{
    /// <summary>The module: an array of patterns, one per route.</summary>
    public static byte[] Module(IEnumerable<Assembly> assemblies)
    {
        var patterns = assemblies.Distinct().SelectMany(a => a.GetTypes()).Where(t => !t.IsAbstract && t.IsAssignableTo(typeof(Page)))
            .Select(t => (Type: t, Info: t.GetCustomAttribute<PageAttribute>()))
            .Where(p => p.Info is { PostOnly: false } info && (info.Window == PageWindow.Auto ? Finds(p.Type) : info.Window == PageWindow.Always))
            .Select(p => Pattern(p.Info!.Route)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return Encoding.UTF8.GetBytes("export default [" + string.Join(',', patterns.Select(p => "'" + p.Replace("\\", "\\\\").Replace("'", "\\'") + "'")) + "];\n");
    }

    /// <summary>A route as a pattern of a path: <c>{id}</c> is one part (digits or a GUID where the route says so), <c>{id?}</c> one or none, <c>{**path}</c> the rest.</summary>
    internal static string Pattern(string route)
    {
        var pattern = new StringBuilder("^");
        foreach (var part in route.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("{*", StringComparison.Ordinal)) { pattern.Append("(/.*)?"); continue; }
            var optional = part.StartsWith('{') && part.EndsWith("?}", StringComparison.Ordinal);
            var one = Regex.Replace(Regex.Escape(part).Replace("}", "\\}"), @"\\\{[^}]*?\\\}", m =>
                m.Value.Contains(":guid", StringComparison.Ordinal) ? "[0-9a-f-]{32,36}" : m.Value.Contains(":int", StringComparison.Ordinal) || m.Value.Contains(":long", StringComparison.Ordinal) ? "-?[0-9]+" : "[^/]+");
            pattern.Append(optional ? "(/" + one + ")?" : "/" + one);
        }
        return pattern.Append("/?$").ToString();
    }

    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    // code the search cannot read (an instruction it does not know, a body cut short) must never stop the start of an app: that page opens as a page
    private static bool Finds(Type page)
    {
        try { return IsDialog(page); }
        catch (Exception e) when (e is KeyNotFoundException or IndexOutOfRangeException or ArgumentException or TypeLoadException or BadImageFormatException or IOException) { return false; }
    }

    /// <summary>Whether the page's code (its own and its base pages', with lambdas and helpers that take the <see cref="PageBody"/>) puts a dialog on it.</summary>
    internal static bool IsDialog(Type page)
    {
        var seen = new HashSet<MethodBase>();
        var todo = new Stack<MethodBase>();
        for (var t = page; t is not null && t != typeof(Page); t = t.BaseType) Add(t);
        while (todo.TryPop(out var method))
        {
            foreach (var called in Calls(method))
            {
                if (called.DeclaringType == typeof(PageBody)) { if (called.Name == nameof(PageBody.AddDialog)) return true; continue; }
                if (called.DeclaringType?.Assembly != typeof(PageBody).Assembly && called.GetParameters().Any(p => p.ParameterType == typeof(PageBody)) && seen.Add(called)) todo.Push(called);
            }
        }
        return false;

        void Add(Type type)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var m in type.GetMethods(all)) if (seen.Add(m)) todo.Push(m);
            foreach (var nested in type.GetNestedTypes(all)) Add(nested);
        }
    }

    // a call the search cannot follow (a generic it cannot bind, a library that is not there) must not stop the start: the page then opens as a page
    private static MethodBase? Resolve(Module module, int token, Type[]? types, Type[]? methods)
    {
        try { var found = module.ResolveMethod(token, types, methods); found?.GetParameters(); return found; }
        catch (Exception e) when (e is ArgumentException or IOException or TypeLoadException or BadImageFormatException) { return null; }
    }

    // the methods a method calls, read from its instructions
    private static IEnumerable<MethodBase> Calls(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null) yield break;
        var typeArguments = method.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null;
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (var at = 0; at < il.Length;)
        {
            var code = Codes[il[at] == 0xFE ? (short)(0xFE00 | il[at + 1]) : il[at]];
            at += code.Size;
            if (code.OperandType == OperandType.InlineMethod && Resolve(method.Module, BitConverter.ToInt32(il, at), typeArguments, methodArguments) is { } called) yield return called;
            at += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
                _ => 4,
            };
        }
    }
}
