using System.Text.Json;
using System.Text.Json.Nodes;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Docker;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Images;

// Image recipes and builds (decision 208): the only door to them, for the pages to come and for an AI.

internal static class RecipeViews
{
    /// <summary>The recipe as a list shows it. To a caller that is no person in the browser the Dockerfile's secret-looking values are hidden.</summary>
    public static RecipeView Of(RecipeRow r, BuildRow? last, bool browser) => new(r.Id, r.Name, r.Tag, r.Image, r.Source, r.Url, r.Branch, r.Folder,
        r.Dockerfile is not { } d || browser ? r.Dockerfile : new SecretMask(SecretMask.ComposeSecretValues(d)).Apply(d).Text,
        r.Place, BuildRules.Revision(r), r.CreatedAt, r.CreatedBy, r.CreatedKind == "ai", r.UpdatedAt, r.UpdatedBy, r.UpdatedKind == "ai", last);

    public static JsonObject Json(RecipeValues v) => new() { ["name"] = v.Name, ["tag"] = v.Tag, ["source"] = v.Source, ["url"] = v.Url, ["branch"] = v.Branch, ["folder"] = v.Folder, ["dockerfile"] = v.Dockerfile, ["place"] = v.Place };
}

/// <summary>Every recipe with its newest build.</summary>
[Tool]
public sealed class ReadImageRecipes(BuildStore store) : Service<None, RecipeList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override async ValueTask<Result<RecipeList>> Run(Call<None> c)
    {
        var last = await store.NewestAsync(c.Sql, c.Ct);
        var browser = c.Caller.Via == Via.Browser;
        return new RecipeList([.. (await store.ListAsync(c.Sql, c.Ct)).Select(r => RecipeViews.Of(r, last.GetValueOrDefault(r.Id), browser))]);
    }
}

/// <summary>The newest build of a recipe: state, step and the last lines of its log (masked).</summary>
[Tool]
public sealed class ReadImageBuild(BuildStore store, BuildDesk desk) : Service<BuildLogInput, BuildView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { Transient = true };

    protected override Error? Validate(BuildLogInput input) => input.Lines is < 1 or > BuildLog.MaxLines ? Error.Invalid("lines", "1 to 400 lines.") : new RecipeKey(input.Id).Check();

    protected override async ValueTask<Result<BuildView>> Run(Call<BuildLogInput> c)
    {
        if (await store.FindAsync(c.Sql, c.In.Id, c.Ct) is not { } recipe) return Error.NotFound();
        var build = await store.LastAsync(c.Sql, recipe.Id, c.Ct);
        if (build is null) return new BuildView(recipe.Id, recipe.Image, null, null, null, null, [], 0);
        var live = desk.Live(build.Id);
        var (lines, dropped) = live is not null ? live.Snapshot() : ((IReadOnlyList<BuildLine>)await store.LogAsync(c.Sql, build.Id, c.Ct), 0);
        var most = c.In.Lines ?? 100;
        if (lines.Count > most) (lines, dropped) = ([.. lines.Skip(lines.Count - most)], dropped + lines.Count - most);
        return new BuildView(recipe.Id, recipe.Image, build, live?.Step, live?.Steps, live?.Instruction, lines, dropped);
    }
}

/// <summary>The one way a recipe's text is replaced: the change and the note of what it replaced, in the caller's transaction.</summary>
internal static class RecipeChanges
{
    public static RecipeValues ValuesOf(RecipeRow r) => new(r.Name, r.Tag, r.Source, r.Url, r.Branch, r.Folder, r.Dockerfile, r.Place);

    /// <summary>Makes (<paramref name="before"/> null) or changes a recipe. Nothing changed: no note, no id.</summary>
    public static async ValueTask<Result<RecipeSaved>> SaveAsync<TIn>(Call<TIn> c, BuildStore store, RecipeRow? before, RecipeValues values)
    {
        var by = Actor.Of(c.Caller);
        if (before is not null && ValuesOf(before) == values) return new RecipeSaved(before.Id, before.Image, BuildRules.Revision(before), Ids.New());
        if (await store.TakenAsync(c.Tx, values.Name, values.Tag, before?.Id, c.Ct)) return Error.Conflict("recipe_exists", "A recipe of this name and tag exists.");
        Guid id;
        if (before is null)
        {
            if (await store.CountAsync(c.Tx, c.Ct) >= BuildRules.MaxRecipes) return Error.Conflict("too_many_recipes", "There are as many recipes as are allowed.");
            id = await store.InsertAsync(c.Tx, values, by.Id, by.Kind, c.Ct);
        }
        else await store.UpdateAsync(c.Tx, id = before.Id, values, by.Id, by.Kind, c.Ct);
        var saved = (await store.FindAsync(c.Tx, id, c.Ct))!;
        var note = await store.AddNoteAsync(c.Tx, id, before is null ? null : ValuesOf(before), BuildRules.Revision(saved), by.Id, by.Kind, c.Ct);
        c.Changed(before is null ? "create" : "update", "image_recipe", id.ToString(), before is null ? null : RecipeViews.Json(ValuesOf(before)), RecipeViews.Json(values));
        return new RecipeSaved(id, saved.Image, BuildRules.Revision(saved), note);
    }
}

/// <summary>Makes or changes a recipe. Nothing is built. Routine with an undo: the text before is kept (the newest <see cref="BuildStore.KeepRevisions"/>).</summary>
[Tool]
public sealed class SaveImageRecipe(BuildStore store) : Service<RecipeInput, RecipeSaved>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write") { Undo = typeof(UndoImageRecipe) };

    protected override Error? Validate(RecipeInput input) => BuildRules.Check(input).Error;

    protected override async ValueTask<Result<RecipeSaved>> Run(Call<RecipeInput> c)
    {
        var (values, error) = BuildRules.Check(c.In);
        if (error is not null) return error;
        RecipeRow? before = null;
        if (c.In.Id is { } old && (before = await store.FindAsync(c.Tx, old, c.Ct)) is null) return Error.NotFound();
        // a text read through a tool has its secrets as ***: saving that back would lose them
        if (before?.Dockerfile is { } kept && values!.Dockerfile is { } next && next.Contains(SecretMask.Stars, StringComparison.Ordinal) && !kept.Contains(SecretMask.Stars, StringComparison.Ordinal))
            return Error.Invalid("dockerfile_masked", "The text holds *** where a value was hidden. Leave the Dockerfile's secret values out or let a person edit it.");
        return await RecipeChanges.SaveAsync(c, store, before, values!);
    }
}

/// <summary>Takes a save back: the id is the one save_image_recipe answered. Refused <c>changed_since</c> when the recipe is no longer how that save left it. A save that made a recipe is taken back by removing it.</summary>
[Tool]
public sealed class UndoImageRecipe(BuildStore store) : Service<Guid, RecipeSaved>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write");

    protected override async ValueTask<Result<RecipeSaved>> Run(Call<Guid> c)
    {
        if (await store.FindNoteAsync(c.Tx, c.In, c.Ct) is not { } note) return Error.NotFound();
        if (await store.FindAsync(c.Tx, note.RecipeId, c.Ct) is not { } recipe || BuildRules.Revision(recipe) != note.After) return Error.Conflict("changed_since", "The recipe is not how that save left it, so it is not put back.");
        if (note.Before is { } before) return await RecipeChanges.SaveAsync(c, store, recipe, before);
        if (await store.LastAsync(c.Tx, recipe.Id, c.Ct) is { State: BuildWords.Queued or BuildWords.Running }) return Error.Conflict("build_running", "Stop the build first.");
        await store.DeleteAsync(c.Tx, recipe.Id, c.Ct);
        c.Changed("delete", "image_recipe", recipe.Id.ToString(), RecipeViews.Json(RecipeChanges.ValuesOf(recipe)), null);
        return new RecipeSaved(recipe.Id, recipe.Image, note.After, note.Id);
    }
}

/// <summary>What <see cref="BuildImage"/> would do: where the files come from, which images it starts from, and why it would be refused. The question the owner reads.</summary>
[NoTool("it only feeds the question of build_image")]
public sealed class PreviewBuildImage(BuildStore store, BuildDesk desk, BuildContext context, BuildLimits limits, DockerEngine engine, NpgsqlDataSource db) : Service<BuildInput, BuildPreview>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(BuildInput input) => new RecipeKey(input.Id).Check();

    protected override async ValueTask<Result<BuildPreview>> Run(Call<BuildInput> c)
    {
        RecipeRow? r;
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct)) r = await store.FindAsync(tx, c.In.Id, c.Ct);
        if (r is null) return Error.NotFound();
        var source = r.Source == BuildWords.GitHub ? r.Url + " (branch " + r.Branch + (r.Folder!.Length > 0 ? ", folder " + r.Folder : "") + ")" : "the Dockerfile text of the recipe";
        var text = r.Dockerfile;
        string? note = null;
        if (r.Source == BuildWords.GitHub) (text, note) = await context.DockerfileAsync(r.Url!, r.Branch!, r.Folder!, c.Ct);
        var read = text is null ? null : BuildRules.Read(text);
        var machine = await engine.LimitsAsync(c.Ct);
        var refusal = BuildRules.Revision(r) != c.In.Revision ? "recipe_changed" : r.Place != BuildWords.Machine ? "build_place_not_yet" : !machine.Ok ? "build_engine" : !machine.Value!.CanLimitMemory ? "build_no_limits"
            : read?.Error ?? await desk.TagRefusalAsync(r, c.Ct);
        return new BuildPreview(r.Id, r.Image, source, read?.Images ?? [], BuildRules.Revision(r), refusal, note, BuildLimits.Memory(machine.Value?.Memory ?? 0), (int)limits.Time.TotalMinutes);
    }
}

/// <summary>Builds a recipe on this machine. DANGEROUS: the Dockerfile and the images it starts from are foreign code that runs here, so the owner is asked every time.</summary>
[Tool]
public sealed class BuildImage(BuildDesk desk) : Service<BuildInput, BuildStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { Danger = Danger.Dangerous, Preview = typeof(PreviewBuildImage) };

    protected override Error? Validate(BuildInput input) => new RecipeKey(input.Id).Check() ?? (string.IsNullOrEmpty(input.Revision) ? Error.Invalid("revision", "Say the revision of the recipe you read.") : null);

    protected override async ValueTask<Result<BuildStarted>> Run(Call<BuildInput> c) => await desk.StartAsync(Actor.Of(c.Caller), c.UserId, c.In.Id, c.In.Revision, c.Ct);
}

/// <summary>Stops the recipe's running or waiting build.</summary>
[Tool]
public sealed class StopImageBuild(BuildDesk desk) : Service<RecipeKey, BuildStopped>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(RecipeKey input) => input.Check();

    protected override async ValueTask<Result<BuildStopped>> Run(Call<RecipeKey> c) => await desk.StopAsync(c.In.Id, c.Ct);
}

/// <summary>The archived form of a deleted recipe: the recipe, which images came from it, and its earlier texts.</summary>
public sealed record ArchivedRecipe(RecipeRow Recipe, List<ArchivedImage> Built, List<RecipeNote>? Notes = null);

public sealed record ArchivedImage(string Image, string Id);

/// <summary>Deletes a recipe with its builds and logs; a built image stays on the machine. Dangerous; a tool's delete is archived and a person can put it back.</summary>
[Tool]
public sealed class DeleteImageRecipe(BuildStore store) : Service<RecipeKey, None>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write") { Danger = Danger.Dangerous, Restore = typeof(RestoreImageRecipe) };

    protected override Error? Validate(RecipeKey input) => input.Check();

    protected override async ValueTask<Result<None>> Run(Call<RecipeKey> c)
    {
        if (await store.FindAsync(c.Tx, c.In.Id, c.Ct) is not { } recipe) return Error.NotFound();
        if (await store.LastAsync(c.Tx, recipe.Id, c.Ct) is { State: BuildWords.Queued or BuildWords.Running }) return Error.Conflict("build_running", "Stop the build first.");
        var built = await store.BuiltAsync(c.Tx, recipe.Id, c.Ct);
        c.Archive("image_recipe", recipe.Id.ToString(), JsonSerializer.SerializeToNode(new ArchivedRecipe(recipe, [.. built.Select(b => new ArchivedImage(b.Image, b.Id))], await store.NotesAsync(c.Tx, recipe.Id, c.Ct)))!);
        await store.DeleteAsync(c.Tx, recipe.Id, c.Ct);
        return default(None);
    }
}

[NoTool("an AI never restores for itself")]
public sealed class RestoreImageRecipe(BuildStore store) : Service<AiArchived, None>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write");

    protected override async ValueTask<Result<None>> Run(Call<AiArchived> c)
    {
        if (JsonSerializer.Deserialize<ArchivedRecipe>(c.In.Json) is not { } a) return Error.NotFound();
        if (await store.FindAsync(c.Tx, a.Recipe.Id, c.Ct) is not null || await store.TakenAsync(c.Tx, a.Recipe.Name, a.Recipe.Tag, null, c.Ct)) return Error.Conflict("recipe_exists", "A recipe of this name and tag exists.");
        await store.RestoreAsync(c.Tx, a.Recipe, [.. a.Built.Select(b => (b.Image, b.Id))], c.Ct);
        foreach (var n in (a.Notes ?? []).OrderBy(n => n.At)) await store.AddNoteAsync(c.Tx, a.Recipe.Id, n.Before, n.After, n.By, n.Kind, c.Ct, n.At, n.Id);
        return default(None);
    }
}
