using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Images;

// What the pages of the images and recipes read (decision 208). An AI has read_images, read_image_recipes and read_image_build for the same, without secrets.

/// <summary>The images table: the machine's images and the recipes without an image, cut by the search and the filters.</summary>
[NoTool("the page's table; read_images and read_image_recipes say the same")]
public sealed class ReadImageTable(MachineSnapshot machine, BuildStore store, StackStore stacks) : Service<ImageTableFilter, ImageTableView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(ImageTableFilter input) => input.Query is { Length: > 80 } ? Error.Invalid("invalid", "That search is too long.") : null;

    protected override async ValueTask<Result<ImageTableView>> Run(Call<ImageTableFilter> c)
    {
        var view = machine.Current;
        var batch = c.Sql.Batch();
        var (recipes, newest, built) = store.AddTable(batch);
        var composes = stacks.AddComposes(batch);
        await batch.RunAsync(c.Ct);
        var rows = ImageTable.Build(view, recipes.Items, newest.Items.ToDictionary(b => b.RecipeId), built.Items, composes.Items.ToDictionary(x => x.Name, x => x.Compose, StringComparer.Ordinal));
        var all = rows.SelectMany(r => r.Stacks).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return new ImageTableView(view.Storage?.ImageList is null ? view.Error ?? "not_read" : view.Error, view.Storage?.At, ImageTable.Cut(rows, c.In), all);
    }
}

/// <summary>One recipe for its page, with the text as it is.</summary>
[NoTool("the page's recipe, with its text unmasked")]
public sealed class ReadImageRecipePage(BuildStore store) : Service<RecipeKey, RecipePageView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write");

    protected override async ValueTask<Result<RecipePageView>> Run(Call<RecipeKey> c)
    {
        if (await store.FindAsync(c.Sql, c.In.Id, c.Ct) is not { } recipe) return Error.NotFound();
        var last = await store.LastAsync(c.Sql, recipe.Id, c.Ct);
        var good = last is { State: BuildWords.Ok } ? last : await store.LastGoodAsync(c.Sql, recipe.Id, c.Ct);
        var earlier = (await store.NotesAsync(c.Sql, recipe.Id, c.Ct)).Where(n => n.Before is not null).Select(EarlierOf).ToList();
        return new RecipePageView(recipe, last, good, earlier);
    }

    internal static EarlierText EarlierOf(RecipeNote n) => new(n.Id, n.At, n.By, n.Kind == "ai", n.Before!.Name + ":" + n.Before.Tag);
}

/// <summary>One earlier text of a recipe.</summary>
[NoTool("the page's earlier text, unmasked")]
public sealed class ReadEarlierText(BuildStore store) : Service<RecipeKey, EarlierTextView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write");

    protected override async ValueTask<Result<EarlierTextView>> Run(Call<RecipeKey> c)
    {
        if (await store.FindNoteAsync(c.Sql, c.In.Id, c.Ct) is not { Before: { } before } note) return Error.NotFound();
        if (await store.FindAsync(c.Sql, note.RecipeId, c.Ct) is not { } recipe) return Error.NotFound();
        return new EarlierTextView(recipe, ReadImageRecipePage.EarlierOf(note), before);
    }
}

/// <summary>A person brings an earlier text back; what stands now becomes an earlier text itself.</summary>
[NoTool("an AI saves the older text with save_image_recipe, or takes its own save back with undo_image_recipe")]
public sealed class BringBackEarlierText(BuildStore store) : Service<RecipeKey, RecipeSaved>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write");

    protected override async ValueTask<Result<RecipeSaved>> Run(Call<RecipeKey> c)
    {
        if (await store.FindNoteAsync(c.Tx, c.In.Id, c.Ct) is not { Before: { } before } note) return Error.NotFound();
        if (await store.FindAsync(c.Tx, note.RecipeId, c.Ct) is not { } recipe) return Error.NotFound();
        return await RecipeChanges.SaveAsync(c, store, recipe, before);
    }
}
