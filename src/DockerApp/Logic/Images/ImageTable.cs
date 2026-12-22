using DockerApp.Machine;
using DockerApp.Updates;

namespace DockerApp.Images;

/// <summary>The rows of the images table, made from what runs on the machine and from the recipes (decision 208). Pure.</summary>
public static class ImageTable
{
    private static readonly StringComparer Natural = StringComparer.Create(System.Globalization.CultureInfo.InvariantCulture, System.Globalization.CompareOptions.NumericOrdering);

    private static string Hex(string id) => id.StartsWith("sha256:", StringComparison.Ordinal) ? id[7..] : id;

    public static IReadOnlyList<ImageRow> Build(MachineView view, IReadOnlyList<RecipeRow> recipes, IReadOnlyDictionary<Guid, BuildRow> newest, IReadOnlyList<(Guid Recipe, string Id, DateTimeOffset? At)> built, IReadOnlyDictionary<string, string> composes)
    {
        var rows = new List<ImageRow>();
        var builtIds = built.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var taken = new HashSet<Guid>();
        foreach (var image in view.Storage?.ImageList ?? [])
        {
            var names = image.Tags.Select(BuildRules.Canonical).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var recipe = recipes.FirstOrDefault(r => !taken.Contains(r.Id) && BuildRules.Canonical(r.Image) is { } own && names.Contains(own) && built.Any(b => b.Recipe == r.Id && b.Id == image.Id));
            if (recipe is not null) taken.Add(recipe.Id);
            var users = view.Stacks.SelectMany(s => s.Containers.Where(c => c.ImageId == image.Id).Select(c => (Stack: s.Name, c.Name))).ToList();
            var stacks = users.Select(u => u.Stack).Concat(recipe is null ? [] : Named(composes, recipe)).Distinct(StringComparer.Ordinal).Order(Natural).ToList();
            var containers = users.Select(u => u.Name).Order(StringComparer.Ordinal).ToList();
            var first = recipe is null ? image.Tags.FirstOrDefault() : recipe.Image;
            var reference = ImageRef.Parse(image.Tags.FirstOrDefault());
            var digest = Hex(image.Fingerprints.Count > 0 ? image.Fingerprints[0] : image.Id);
            var made = built.Where(b => b.Id == image.Id).Select(b => b.At).Max();
            var origin = recipe is not null || builtIds.Contains(image.Id) ? ImageWords.Own : ImageWords.Loaded;
            var state = recipe is not null ? StateOf(newest.GetValueOrDefault(recipe.Id), hasImage: true) : users.Count > 0 ? ImageWords.Used : ImageWords.Unused;
            rows.Add(new ImageRow(first, image.Tags, Hex(image.Id), recipe?.Id, recipe is null ? null : BuildRules.Revision(recipe), origin, state, image.Size, stacks, containers,
                made ?? MachineBuild.Time(image.Created), origin == ImageWords.Own ? null : reference?.Registry, recipe is null ? null : Repository(recipe), recipe?.Folder, digest[..Math.Min(12, digest.Length)]));
        }
        foreach (var r in recipes.Where(r => !taken.Contains(r.Id)))
        {
            var last = newest.GetValueOrDefault(r.Id);
            rows.Add(new ImageRow(r.Image, [r.Image], null, r.Id, BuildRules.Revision(r), ImageWords.Own, StateOf(last, hasImage: false), -1, [.. Named(composes, r).Order(Natural)], [],
                last?.EndedAt, null, Repository(r), r.Folder, null));
        }
        return rows;
    }

    private static IEnumerable<string> Named(IReadOnlyDictionary<string, string> composes, RecipeRow r) => composes.Where(c => BuildRules.ComposeUses(c.Value, r.Name, r.Tag)).Select(c => c.Key);

    /// <summary>The repository's name of a GitHub recipe (<c>tools</c> of <c>github.com/example/tools</c>), null for a Dockerfile text.</summary>
    private static string? Repository(RecipeRow r) => r.Source == BuildWords.GitHub && r.Url is { } url ? url[(url.LastIndexOf('/') + 1)..] : null;

    private static string StateOf(BuildRow? last, bool hasImage) => last?.State switch
    {
        BuildWords.Queued or BuildWords.Running => ImageWords.Building,
        BuildWords.Failed => ImageWords.Failed,
        _ => hasImage ? ImageWords.Built : ImageWords.NotBuilt,
    };

    public static IReadOnlyList<ImageRow> Cut(IReadOnlyList<ImageRow> rows, ImageTableFilter filter)
    {
        var query = filter.Query?.Trim();
        bool Word(ImageRow r) => string.IsNullOrEmpty(query)
            || string.Join(' ', r.Tags.Append(r.Name).Append(r.Id).Append(r.Digest).Append(r.Registry).Append(r.Repository)).Contains(query, StringComparison.OrdinalIgnoreCase);
        // "used" and "unused" are about every image there is, the built ones too; the other states are the tag the row shows
        bool State(ImageRow r, string s) => s switch { ImageWords.Used => r.Id is not null && r.InUse, ImageWords.Unused => r.Id is not null && !r.InUse, _ => r.State == s };
        return [.. rows.Where(r => Word(r)
            && (filter.Origin is not { Length: > 0 } origins || origins.Contains(r.Origin))
            && (filter.State is not { Length: > 0 } states || states.Any(s => State(r, s)))
            && (filter.Stack is not { Length: > 0 } stacks || stacks.Any(r.Stacks.Contains)))];
    }

    public static readonly string[] SortKeys = ["name", "origin", "state", "size", "used", "date", "source"];

    public static IReadOnlyList<ImageRow> Sort(IReadOnlyList<ImageRow> rows, string key, bool descending)
    {
        // images without a name stand at the end of the list by name
        var byName = rows.OrderBy(r => r.Name is null).ThenBy(r => r.Name ?? r.Id ?? "", Natural).ToList();
        var ordered = key switch
        {
            "origin" => byName.OrderBy(r => r.Origin, StringComparer.Ordinal),
            "state" => byName.OrderBy(r => r.State, StringComparer.Ordinal),
            "size" => byName.OrderBy(r => r.Size),
            "used" => byName.OrderBy(r => string.Join(',', r.Stacks), Natural),
            "date" => byName.OrderBy(r => r.Date ?? DateTimeOffset.MinValue),
            "source" => byName.OrderBy(r => r.Repository ?? r.Registry ?? "", Natural),
            _ => null,
        };
        var list = ordered?.ToList() ?? byName;
        if (descending) list.Reverse();
        return list;
    }
}
