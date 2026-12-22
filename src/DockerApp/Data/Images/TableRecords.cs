namespace DockerApp.Images;

/// <summary>The words of the images table (decision 208): where an image comes from and how it stands.</summary>
public static class ImageWords
{
    public const string Own = "own", Loaded = "loaded";
    public const string Built = "built", Building = "building", Failed = "failed", Used = "used", Unused = "unused", NotBuilt = "none";
}

/// <summary>What the images table is cut to: a search and the three filters (several choices each; none is everything).</summary>
public sealed record ImageTableFilter(string? Query = null, string[]? Origin = null, string[]? State = null, string[]? Stack = null);

/// <summary>
/// One row of the images table: an image of the machine, or a recipe that has no image yet. <c>Id</c> is the image id in hex (null: no image), <c>Recipe</c> the recipe an own row belongs to, <c>Name</c> null for an image without a name,
/// <c>Size</c> -1 when there is none, <c>Folder</c> the folder of a GitHub recipe.
/// </summary>
public sealed record ImageRow(string? Name, IReadOnlyList<string> Tags, string? Id, Guid? Recipe, string? Revision, string Origin, string State, long Size, IReadOnlyList<string> Stacks, IReadOnlyList<string> Containers,
    DateTimeOffset? Date, string? Registry, string? Repository, string? Folder, string? Digest)
{
    public bool Dangling => Name is null && Id is not null;
    public bool InUse => Containers.Count > 0 || Stacks.Count > 0;
}

public sealed record ImageTableView(string? Error, DateTimeOffset? CountedAt, IReadOnlyList<ImageRow> Rows, IReadOnlyList<string> AllStacks);

/// <summary>An earlier text of a recipe: when it was replaced and by whom.</summary>
public sealed record EarlierText(Guid Id, DateTimeOffset At, string By, bool ByAi, string Image);

/// <summary>A recipe for its page: the text as it is (a person in the browser only), its last build and what stood there before.</summary>
public sealed record RecipePageView(RecipeRow Recipe, BuildRow? LastBuild, BuildRow? LastGood, IReadOnlyList<EarlierText> Earlier);

public sealed record EarlierTextView(RecipeRow Recipe, EarlierText Note, RecipeValues Before);
