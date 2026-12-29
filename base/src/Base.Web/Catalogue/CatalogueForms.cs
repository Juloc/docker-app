using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// "Every form" of the catalogue (decision 1134): a part's choices are its public enums (constructor parameters and properties) and its public bool init properties. For each value the hand-written example that shows
/// the part is made again, the first instance of the part in it gets that one member set, and that instance is drawn. The example is made fresh for every form, so nothing is copied and nothing shared changes.
/// Reflection is for the catalogue only (a signed-in person's page); the plan of which example shows what is computed once and kept. A choice that cannot be drawn this way has a factory in
/// <see cref="Factories"/> or a line with its reason in <see cref="NotShown"/>; the test <c>CatalogueFormsTests</c> fails on any other.
/// </summary>
internal static partial class CatalogueForms
{
    /// <summary>One choice of a part: <paramref name="Type"/> is an enum or <c>bool</c>.</summary>
    internal sealed record Choice(Type Part, string Member, Type Type)
    {
        public string Key => Catalogue.Name(Part) + "." + Member;
        public object[] Values => Type == typeof(bool) ? [false, true] : [.. Enum.GetValues(Type).Cast<object>().Distinct()];
    }

    /// <summary>A choice as the page shows it: the value's name and a maker of the drawn thing.</summary>
    internal sealed record Set(Choice Choice, IReadOnlyList<(string Name, Func<IComponent> Make)> Forms);

    private static readonly Lazy<IReadOnlyList<Choice>> AllChoices = new(FindChoices);
    private static readonly Lazy<ILookup<string, Set>> Planned = new(Plan);

    public static IReadOnlyList<Choice> Choices => AllChoices.Value;

    /// <summary>The sets an example shows under it (a part's forms stand under one example only).</summary>
    public static IReadOnlyList<Set> Of(string entryId) => [.. Planned.Value[entryId]];

    public static IEnumerable<Set> Sets => Planned.Value.SelectMany(g => g);

    public static (int Parts, int Forms, int Shown, int Listed) Count()
    {
        var forms = Choices.Sum(c => c.Values.Length);
        var shown = Sets.Sum(s => s.Forms.Count);
        var listed = Choices.Where(c => Reason(c) is not null).Sum(c => c.Values.Length);
        return (Choices.Select(c => c.Part).Distinct().Count(), forms, shown, listed);
    }

    /// <summary>Why a choice is not drawn, or null.</summary>
    internal static string? Reason(Choice c) => NotShown.GetValueOrDefault(c.Key) ?? NotShown.GetValueOrDefault(Catalogue.Name(c.Part));

    private static bool Ours(Assembly a) => a == typeof(IComponent).Assembly || a.GetName().Name!.StartsWith("Base.", StringComparison.Ordinal);

    private static Type? Choosable(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsEnum && t.IsVisible && Ours(t.Assembly) ? t : null;
    }

    private static IReadOnlyList<Choice> FindChoices()
    {
        var parts = Catalogue.Entries.SelectMany(e => e.Covers).Select(Catalogue.Open)
            .Concat(Catalogue.Required(typeof(IComponent).Assembly).Select(Catalogue.Open))
            .Distinct().Where(t => !t.IsEnum);
        var found = new List<Choice>();
        foreach (var part in parts)
        {
            var members = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            var properties = part.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0).ToList();
            foreach (var p in properties.Where(p => p.SetMethod is { IsPublic: true }))
                if (Choosable(p.PropertyType) is { } e) members[p.Name] = e;
                else if (p.PropertyType == typeof(bool) || p.PropertyType == typeof(bool?)) members[p.Name] = typeof(bool);
            foreach (var parameter in part.GetConstructors().SelectMany(c => c.GetParameters()))
                if (Choosable(parameter.ParameterType) is { } e)
                {
                    var name = properties.FirstOrDefault(p => string.Equals(p.Name, parameter.Name, StringComparison.OrdinalIgnoreCase))?.Name ?? char.ToUpperInvariant(parameter.Name![0]) + parameter.Name[1..];
                    members.TryAdd(name, e);
                }
            found.AddRange(members.Select(m => new Choice(part, m.Key, m.Value)));
        }
        foreach (var (choice, make) in ByMethod)
        {
            found.Add(choice);
            if (make is not null) Factories.Add(choice.Key, make);
        }
        return [.. found.OrderBy(c => c.Key, StringComparer.Ordinal)];
    }

    private static ILookup<string, Set> Plan()
    {
        var planned = new List<(string Entry, Set Set)>();
        // one make per example to find which parts it holds
        var held = Catalogue.Entries.Select(e => (Entry: e, Parts: Walk(e.Make()).Select(x => Catalogue.Open(x.Target.GetType())).ToHashSet())).ToList();
        foreach (var choice in Choices.Where(c => Reason(c) is null))
        {
            var holding = held.Where(h => h.Parts.Contains(choice.Part)).OrderByDescending(h => h.Entry.Covers.Any(t => Catalogue.Open(t) == choice.Part)).Select(h => h.Entry)
                .OrderByDescending(e => e.Id == Home.GetValueOrDefault(Catalogue.Name(choice.Part)));
            if (Factories.TryGetValue(choice.Key, out var factory))
            {
                var home = holding.FirstOrDefault() ?? Catalogue.Entries.First(e => e.Covers.Any(t => Catalogue.Open(t) == choice.Part));
                planned.Add((home.Id, new Set(choice, [.. choice.Values.Select(v => (ValueName(v), (Func<IComponent>)(() => factory(v))))])));
                continue;
            }
            // the first example whose instance takes the member
            foreach (var entry in holding)
            {
                if (Find(entry, choice.Part, At(choice)) is not { } first || Find(entry, choice.Part, At(choice)) is not { } second) continue;
                if (ReferenceEquals(first.Changed, second.Changed) || Setter(first.Target.GetType(), choice) is null) continue;   // a shared instance is never changed
                planned.Add((entry.Id, new Set(choice, [.. choice.Values.Select(v => (ValueName(v), Form(entry, choice, v)))])));
                break;
            }
        }
        return planned.ToLookup(x => x.Entry, x => x.Set);
    }

    private static int At(Choice c) => Nth.TryGetValue(c.Key, out var n) || Nth.TryGetValue(Catalogue.Name(c.Part), out n) ? n : 0;

    private static string ValueName(object v) => v is bool b ? (b ? "true" : "false") : v.ToString()!;

    private static Func<IComponent> Form(Catalogue.Entry entry, Choice choice, object value) => () =>
    {
        var found = Find(entry, choice.Part, At(choice))!;
        Setter(found.Target.GetType(), choice)!(found.Target, value);
        found.Store();   // a struct was changed in its box: put it back where it came from
        return found.Drawn;
    };

    /// <summary>One object of a made example: what draws it (itself, or the nearest component around it), how to put it back after a change (nothing to do for a class) and the nearest class instance that would be changed.</summary>
    private sealed record Held(object Target, IComponent Drawn, Action Store, object Changed);

    private static Held? Find(Catalogue.Entry entry, Type part, int nth = 0)
    {
        var made = entry.Make();
        var skip = nth;
        foreach (var held in Walk(made))
            if (Catalogue.Open(held.Target.GetType()) == part && skip-- == 0)
                // the files an example names for its plain markup go with the form
                return made is WithFiles w && !ReferenceEquals(held.Drawn, w) ? held with { Drawn = w.Around(held.Drawn) } : held;
        return null;
    }

    /// <summary>Every object of ours the made example holds, outermost first.</summary>
    private static IEnumerable<Held> Walk(object root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        // in the order the example writes them (depth first)
        var open = new Stack<Held>();
        open.Push(new Held(root, (IComponent)root, () => { }, root));
        var children = new List<Held>();
        while (open.TryPop(out var next))
        {
            var (o, drawn, store, _) = next;
            var type = o.GetType();
            if (o is string or Delegate or Type || type.IsPrimitive || type.IsEnum || !seen.Add(o)) continue;
            if (Ours(type.Assembly)) yield return next;
            void Child(object? value, Action<object> put)
            {
                if (value is null) return;
                var inStruct = value.GetType().IsValueType;
                Action back = !inStruct ? () => { } : () => { put(value); if (type.IsValueType) store(); };
                children.Add(new Held(value, value as IComponent ?? drawn, back, inStruct ? (type.IsValueType ? next.Changed : o) : value));
            }
            if (o is IDictionary map) foreach (var key in map.Keys.Cast<object>().ToArray()) Child(map[key], v => map[key] = v);
            else if (o is IList { IsReadOnly: false } list) for (var i = 0; i < list.Count; i++) { var at = i; Child(list[at], v => list[at] = v); }
            else if (Ours(type.Assembly) || o is ITuple or ICollection)
                foreach (var field in Fields(type)) Child(field.GetValue(o), v => field.SetValue(o, v));
            for (var i = children.Count - 1; i >= 0; i--) open.Push(children[i]);
            children.Clear();
        }
    }

    private static IEnumerable<FieldInfo> Fields(Type type)
    {
        for (var t = type; t is not null && t != typeof(object); t = t.BaseType)
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                yield return f;
    }

    /// <summary>
    /// How one member of a made part is set: its property's setter (init too), else the field that holds the constructor parameter (a get-only property's, or the one the compiler makes for a primary constructor).
    /// Null when the part keeps no such value (it turned the parameter into something else): then it needs a factory. A part that keeps the parameter and also derives from it in its constructor would be drawn
    /// wrong; none does today (looked through with decision 1134).
    /// </summary>
    internal static Action<object, object>? Setter(Type type, Choice choice)
    {
        var property = type.GetProperty(choice.Member, BindingFlags.Public | BindingFlags.Instance);
        if (property?.SetMethod is { IsPublic: true }) return property.SetValue;
        var names = new[] { $"<{choice.Member}>k__BackingField", $"<{choice.Member}>P", "_" + choice.Member, choice.Member };
        var fields = Fields(type).Where(f => names.Contains(f.Name, StringComparer.OrdinalIgnoreCase) && (Nullable.GetUnderlyingType(f.FieldType) ?? f.FieldType) == choice.Type).ToList();
        return fields.Count == 0 ? null : (o, v) => { foreach (var f in fields) f.SetValue(o, v); };
    }
}
