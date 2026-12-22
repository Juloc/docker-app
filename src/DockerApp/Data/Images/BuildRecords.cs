using Base.Core;

namespace DockerApp.Images;

/// <summary>The words of a recipe's source and place, and of a build's state and steps (decision 208).</summary>
public static class BuildWords
{
    public const string Text = "text", GitHub = "github", Machine = "machine";
    public const string Queued = "queued", Running = "running", Ok = "ok", Failed = "failed", Stopped = "stopped", Interrupted = "interrupted";
    public const string StepFetch = "fetch", StepRead = "read", StepBuild = "build", StepSave = "save";
}

/// <summary>A recipe as saved: <c>Id</c> null makes one. <c>Tag</c> empty is <c>latest</c>. A <c>text</c> source has a <c>Dockerfile</c>; a <c>github</c> source has <c>Url</c> (a public repository), <c>Branch</c> (empty: <c>main</c>) and <c>Folder</c> (empty: the root) and reads the Dockerfile there.</summary>
public sealed record RecipeInput(string Name, string Source, Guid? Id = null, string? Tag = null, string? Dockerfile = null, string? Url = null, string? Branch = null, string? Folder = null, string? Place = null);

/// <summary>One recipe by its id.</summary>
public sealed record RecipeKey(Guid Id)
{
    public Error? Check() => Id == Guid.Empty ? Error.Invalid("id", "Say which recipe.") : null;
}

/// <summary>The start of a build: the recipe and the revision the person (or the question) saw; a recipe changed since then is refused <c>recipe_changed</c>.</summary>
public sealed record BuildInput(Guid Id, string Revision);

/// <summary>The last build of a recipe: <c>Lines</c> at most that many of its log (default 100, at most 400).</summary>
public sealed record BuildLogInput(Guid Id, int? Lines = null);

public sealed record RecipeRow(Guid Id, string Name, string Tag, string Source, string? Url, string? Branch, string? Folder, string? Dockerfile, string Place,
    DateTimeOffset CreatedAt, string CreatedBy, string CreatedKind, DateTimeOffset UpdatedAt, string UpdatedBy, string UpdatedKind)
{
    public string Image => Name + ":" + Tag;
}

/// <summary>A build as the database has it (the log is read apart).</summary>
public sealed record BuildRow(long Id, Guid RecipeId, string Image, long? Job, string State, DateTimeOffset QueuedAt, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, long? Size, string? ImageId, string? Step, string? Code);

/// <summary>A recipe and its newest build, as the list shows it.</summary>
public sealed record RecipeView(Guid Id, string Name, string Tag, string Image, string Source, string? Url, string? Branch, string? Folder, string? Dockerfile, string Place, string Revision,
    DateTimeOffset CreatedAt, string CreatedBy, bool MadeByAi, DateTimeOffset UpdatedAt, string UpdatedBy, bool ChangedByAi, BuildRow? LastBuild);

public sealed record RecipeList(IReadOnlyList<RecipeView> Recipes);

/// <summary>What a save answers: the recipe, its image and revision, and <c>Id</c>, the note of the change the undo works from (a save that changed nothing has no note behind it, and its undo finds nothing).</summary>
public sealed record RecipeSaved(Guid Recipe, string Image, string Revision, Guid Id);

/// <summary>A note of a save: what stood there <c>Before</c> (null: the save made the recipe) and the fingerprint it left.</summary>
public sealed record RecipeNote(Guid Id, Guid RecipeId, RecipeValues? Before, string After, DateTimeOffset At, string By, string Kind);

/// <summary>One line of a build's log: when, whether it is an error line, and the text (masked, cut to a length).</summary>
public sealed record BuildLine(DateTimeOffset At, bool Error, string Text);

/// <summary>The last build of a recipe: its state, and while it runs the step of the Dockerfile it is at. <c>Dropped</c> is how many older lines the cap left out.</summary>
public sealed record BuildView(Guid Id, string Image, BuildRow? Build, int? StepNumber, int? Steps, string? Instruction, IReadOnlyList<BuildLine> Lines, int Dropped);

public sealed record BuildStarted(Guid Id, long Build, long Job, string Image, string State);

public sealed record BuildStopped(Guid Id, long Build, string State);

/// <summary>What building a recipe would do, for the question of <c>build_image</c>: the source, the images its FROM and COPY --from lines name, and why it would be refused (<c>Refusal</c>, a code) or why the images are not known (<c>Note</c>).</summary>
public sealed record BuildPreview(Guid Id, string Image, string Source, IReadOnlyList<string> From, string Revision, string? Refusal, string? Note, long MemoryBytes, int TimeMinutes);
