using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Base.Ui;
using Microsoft.AspNetCore.Hosting;

namespace Base.Web.Catalogue;

/// <summary>
/// The catalogue's group "This app" (KIT-02, decision 1137): the app's own parts, read from the app's own assemblies when the group is first opened and kept. A part is a type that can be written
/// (<see cref="IComponent"/>); a static method without parameters marked <see cref="ExampleAttribute"/> draws one. The number of declarations of the app's own CSS is counted as <c>tools/kit-override.py</c> does.
/// </summary>
internal sealed partial class CatalogueApp(BaseAppOptions options, IWebHostEnvironment? host = null)
{
    internal sealed record Part(string Name, string Namespace, string? Summary);

    internal sealed record Demo(string Id, string Title, string Note, string[] Covers, Func<IComponent> Make, string[] Files);

    internal sealed record Read(Part[] Parts, Demo[] Demos, int Css);

    public const string Group = "This app";

    private readonly Lazy<Read> _read = new(() => Load(BaseApp.AppAssemblies(options), host?.WebRootPath));

    public Read Value => _read.Value;

    internal static Read Load(IReadOnlyList<Assembly> assemblies, string? webRoot)
    {
        var parts = new List<Part>();
        var demos = new List<Demo>();
        var css = 0;
        foreach (var assembly in assemblies)
        {
            var types = TypesOf(assembly);
            var summaries = Summaries(assembly);
            parts.AddRange(types.Where(t => !t.IsInterface && (!t.IsAbstract || t.IsSealed) && t.IsAssignableTo(typeof(IComponent)) && !t.IsDefined(typeof(CompilerGeneratedAttribute)) && !t.Name.StartsWith('<'))
                .Select(t => new Part(Catalogue.Name(t), t.Namespace ?? "", summaries.GetValueOrDefault((t.FullName ?? "").Replace('+', '.')))));
            foreach (var method in types.SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)).OrderBy(m => m.MetadataToken))
                if (method.GetCustomAttribute<ExampleAttribute>() is { } example && method.GetParameters().Length == 0 && !method.ContainsGenericParameters && method.ReturnType.IsAssignableTo(typeof(IComponent)))
                    demos.Add(new Demo("app-" + (example.Id ?? Catalogue.Slug(example.Title)), example.Title, example.Note, [.. example.Covers.Select(Catalogue.Name)],
                        () => example.Files.Length == 0 ? (IComponent)method.Invoke(null, null)! : new WithFiles((IComponent)method.Invoke(null, null)!, example.Files), example.Files));
            foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".css", StringComparison.OrdinalIgnoreCase)))
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                css += Declarations(reader.ReadToEnd());
            }
        }
        if (webRoot is not null && Directory.Exists(webRoot))
            css += Directory.EnumerateFiles(webRoot, "*.css", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(webRoot, f).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj" or "node_modules" or "base"))
                .Sum(f => Declarations(File.ReadAllText(f)));
        return new Read([.. parts.OrderBy(p => p.Namespace, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.Ordinal)], [.. demos], css);
    }

    private static Type[] TypesOf(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return [.. e.Types.OfType<Type>()]; }      // a type whose library is not there
    }

    // the XML documentation beside the library, when the app builds one; without it a part has its name only
    private static Dictionary<string, string> Summaries(Assembly assembly)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var file = assembly.Location.Length == 0 ? "" : Path.ChangeExtension(assembly.Location, ".xml");
        if (!File.Exists(file)) return found;
        try
        {
            foreach (var member in XDocument.Load(file).Descendants("member"))
                if (member.Attribute("name")?.Value is { } name && name.StartsWith("T:", StringComparison.Ordinal) && member.Element("summary") is { } summary)
                {
                    var text = string.Concat(summary.DescendantNodes().Select(n => n switch
                    {
                        XText t => t.Value,
                        XElement { IsEmpty: true } e => (e.Attribute("cref") ?? e.Attribute("name") ?? e.Attribute("langword"))?.Value.Split('.')[^1] ?? "",
                        _ => "",
                    }));
                    found[name[2..]] = Spaces().Replace(text, " ").Trim();
                }
        }
        catch (Exception e) when (e is System.Xml.XmlException or IOException or UnauthorizedAccessException) { }
        return found;
    }

    /// <summary>How many declarations a style sheet has, those in <c>@keyframes</c> and <c>@font-face</c> too: the rule of <c>own_css</c> in <c>tools/kit-override.py</c> (decision 1133).</summary>
    internal static int Declarations(string css)
    {
        css = Quoted().Replace(Comments().Replace(css, " "), "\"\"");
        var count = 0;
        foreach (Match block in Block().Matches(css))
        {
            int depth = 0, start = 0;
            var text = block.Groups[1].Value;
            for (var i = 0; i <= text.Length; i++)
            {
                if (i < text.Length && text[i] is '(' or '[') depth++;
                else if (i < text.Length && text[i] is ')' or ']') depth--;
                else if (i == text.Length || (text[i] == ';' && depth == 0))
                {
                    if (Declaration().IsMatch(text[start..i].Trim())) count++;
                    start = i + 1;
                }
            }
        }
        // in "a:hover {" and "&:hover {" the text before a brace is a selector, not a declaration
        return count - Head().Matches(css).Count(m => Declaration().IsMatch(m.Groups[1].Value.Trim()));
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)] private static partial Regex Comments();
    [GeneratedRegex(@"""(?:[^""\\\n]|\\.)*""|'(?:[^'\\\n]|\\.)*'")] private static partial Regex Quoted();
    [GeneratedRegex(@"[{}]([^{}]*)")] private static partial Regex Block();
    [GeneratedRegex(@"[{};]([^{};]*)(?=\{)")] private static partial Regex Head();
    [GeneratedRegex(@"^-{0,2}[A-Za-z][\w-]*\s*:")] private static partial Regex Declaration();
}

/// <summary>The group "This app" as it stands on the page: the app, its counts, its drawn parts and the list of all of them.</summary>
internal sealed class CatalogueAppView(AppInfo info, CatalogueApp app) : IComponent
{
    public void Write(ref Html h)
    {
        var read = app.Value;
        h.Open(Tag.P); h.Class("muted"u8); h.Text($"{info.Name} {info.Version}: {read.Parts.Length} parts of its own, {read.Css} declarations of its own CSS"); h.Close(Tag.P);
        foreach (var demo in read.Demos)
        {
            h.Open(Tag.Section); h.Class("cat-item"u8); h.Set(Attr.Id, "c-" + demo.Id);
            h.Open(Tag.H3); h.Class("cat-title"u8); h.Text(demo.Title); h.Close(Tag.H3);
            h.Open(Tag.P); h.Class("muted"u8); h.Text(demo.Note); h.Close(Tag.P);
            if (demo.Covers.Length > 0) { h.Open(Tag.P); h.Class("cat-covers"u8); h.Open(Tag.Code); h.Text(string.Join(' ', demo.Covers)); h.Close(Tag.Code); h.Close(Tag.P); }
            h.Open(Tag.Div); h.Class("cat-demo"u8);
            // a factory that needs something it does not have here must not take the whole page with it
            IComponent? made = null;
            try { made = demo.Make(); }
            catch (TargetInvocationException) { h.Open(Tag.P); h.Class("muted"u8); h.Text("This example could not be made."); h.Close(Tag.P); }
            made?.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Section);
        }
        foreach (var part in read.Parts)
        {
            h.Open(Tag.P); h.Class("cat-covers"u8);
            h.Open(Tag.Code); h.Text(part.Name); h.Close(Tag.Code);
            h.Text(" "); h.Open(Tag.Span); h.Class("muted"u8); h.Text(part.Namespace); h.Close(Tag.Span);
            if (part.Summary is { Length: > 0 } summary) h.Text(" " + summary);
            h.Close(Tag.P);
        }
    }
}
