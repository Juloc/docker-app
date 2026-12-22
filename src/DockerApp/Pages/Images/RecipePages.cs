using System.Globalization;
using Base.Core;
using Base.Ui;
using DockerApp.Machine;
using DockerApp.Databases;

namespace DockerApp.Images;

/// <summary>The addresses of the recipe pages.</summary>
internal static class RecipePaths
{
    /// <summary>The id in the address (a post runs without the page's Load, so it reads it itself).</summary>
    public static Guid? Id(PageContext c) => Guid.TryParse(c.Route("id"), out var id) ? id : null;

    public static string Recipe(Guid id, string end = "") => "/images/recipes/" + id.ToString("D", CultureInfo.InvariantCulture) + end;

    public static string Earlier(Guid note) => "/images/earlier/" + note.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>
/// The one page of a recipe, new or saved (decision 208, the draft the owner chose): name and tag, where the files come from, the Dockerfile or the repository. "Save and build" in the pill, "only save" behind its "⋮". A saved recipe shows its last build,
/// its earlier texts and, apart at the end, "delete recipe".
/// </summary>
public abstract class RecipeFormPage(ReadImageRecipePage read, SaveImageRecipe save, BuildImage build) : Page
{
    private const string FormId = "recipe-form";
    private RecipePageView? _view;

    protected abstract bool Editing { get; }

    public override async ValueTask Load(PageContext c)
    {
        if (!Editing) return;
        if (!Guid.TryParse(c.Route("id"), out var id)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new RecipeKey(id));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (Editing)
        {
            if (RecipePaths.Id(c) is not { } id) return PageResult.From(Error.NotFound());
            var found = await c.Run(read, new RecipeKey(id));
            if (!found.Ok) return PageResult.From(found.Error!);
            _view = found.Value;
        }
        var source = form.Get("source");
        var text = source == BuildWords.Text;
        var input = new RecipeInput(form.Get("name"), source, _view?.Recipe.Id, form.Get("tag"), text ? form.Get("dockerfile") : null, text ? null : form.Get("url"), text ? null : form.Get("branch"), text ? null : form.Get("folder"), _view?.Recipe.Place);
        var saved = await c.Run(save, input);
        if (!saved.Ok) return Answers.Failed(saved.Error!);
        var path = RecipePaths.Recipe(saved.Value.Recipe);
        if (form.Get("do") != "build") return PageResult.Redirect(path, "img.saved");
        var started = await c.Run(build, new BuildInput(saved.Value.Recipe, saved.Value.Revision));
        // the recipe is saved either way: a build that is refused says why on the recipe's own page, so a second press makes no second recipe
        return started.Ok ? PageResult.Redirect(path + "/build") : PageResult.Redirect(path, "err." + started.Error!.Code);
    }

    public override void Define(PageBody page)
    {
        var r = _view?.Recipe;
        if (r is null) page.Title("rec.new"); else page.TitleOf(r.Name);
        page.Back("/images").Layout("narrow stack");
        var tiles = new Tile[] { new(BuildWords.Text, "rec.tile.text", "rec.tile.text_line"), new(BuildWords.GitHub, "rec.tile.github", "rec.tile.github_line") };
        var source = r?.Source ?? BuildWords.Text;
        page.Add(new Form(r is null ? "/images/recipes/new" : RecipePaths.Recipe(r.Id),
            new Card("rec.name_card", new ProblemNotice(Form.Problem),
                new FieldPair(new FormControl("name", "rec.name", Form, maxLength: BuildRules.MaxNameLength, start: r?.Name ?? "").Raw().Required().Hints("off"),
                    new FormControl("tag", "rec.tag", Form, maxLength: 128, start: r?.Tag ?? "").Raw().Placeholder("rec.tag_ph").Hints("off"))),
            new Card(null, new ChoiceTiles("source", "rec.source", Form, tiles, source)),
            new ShownWhen(Form, "source", [BuildWords.Text],
                new Card(null, new FormControl("dockerfile", "rec.dockerfile", Form, ControlKind.Code, BuildRules.MaxTextBytes, r?.Dockerfile ?? ""))),
            new ShownWhen(Form, "source", [BuildWords.GitHub],
                new Card("rec.repository",
                    new FormControl("url", "rec.url", Form, maxLength: 300, start: r?.Url ?? "").Raw().PlaceholderValue("https://github.com/example/tools").Hints("off", "url"),
                    new FormControl("branch", "rec.branch", Form, maxLength: 100, start: r?.Branch ?? "").Raw().Placeholder("rec.branch_ph").Hints("off"),
                    new FormControl("folder", "rec.folder", Form, maxLength: 200, start: r?.Folder ?? "").Raw().Placeholder("rec.folder_ph").Hint("rec.folder_hint").Hints("off")))) { Id = FormId });
        if (_view is { } v) Saved(page, v);
        page.Add(new ActionBar(null, null,
            new Button("rec.save_build", ButtonKind.Primary) { FormId = FormId, Name = "do", Value = "build", IconName = "play" },
            new Button("rec.save", ButtonKind.Quiet) { FormId = FormId, Name = "do", Value = "save", IconName = Ic.Check, InMenu = true }) { Pill = true });
    }

    private static void Saved(PageBody page, RecipePageView v)
    {
        var r = v.Recipe;
        if (v.LastGood is { EndedAt: { } at } good)
            page.Add(new Card("rec.last", new Facts(
                ("rec.when", new Moment(at)),
                ("col.size", new Raw((ref Html h) => { if (good.Size is { } size) h.Text(Fmt.Bytes(ref h, size)); else h.Text("–"); })),
                ("rec.in_stack", new El(Tag.Code, new Text("image: " + r.Image))))));
        if (v.Earlier.Count > 0)
            page.Add(new Card("rec.earlier", new RowList(v.Earlier.Select(e => (IComponent)ListRow.Of(Ic.Clock, "", new Moment(e.At), new Say(e.ByAi ? "rec.replaced_by_ai" : "rec.replaced_by", ("who", e.By)), RecipePaths.Earlier(e.Id), false)).ToList())));
        page.Add(new Card(null, new RowList([ListRow.Of(Ic.Trash, "d", new T("rec.delete"), new T("rec.delete_line"), RecipePaths.Recipe(r.Id, "/delete"), true)])));
    }
}

[Page("/images/recipes/new", "docker.write", MaxBody = 256 * 1024)]
public sealed class RecipeNewPage(ReadImageRecipePage read, SaveImageRecipe save, BuildImage build) : RecipeFormPage(read, save, build)
{
    protected override bool Editing => false;
}

[Page("/images/recipes/{id}", "docker.write", MaxBody = 256 * 1024)]
public sealed class RecipeEditPage(ReadImageRecipePage read, SaveImageRecipe save, BuildImage build) : RecipeFormPage(read, save, build)
{
    protected override bool Editing => true;
}

/// <summary>"Delete recipe": the one short question (the text and its log are gone; a built image stays).</summary>
[Page("/images/recipes/{id}/delete", "docker.write", MaxBody = 4096)]
public sealed class RecipeDeletePage(ReadImageRecipePage read, DeleteImageRecipe delete) : Page
{
    private RecipePageView? _view;

    public override async ValueTask Load(PageContext c)
    {
        if (!Guid.TryParse(c.Route("id"), out var id)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new RecipeKey(id));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (RecipePaths.Id(c) is not { } id) return PageResult.From(Error.NotFound());
        var result = await c.Run(delete, new RecipeKey(id));
        return result.Ok ? PageResult.Redirect("/images", "img.recipe_deleted") : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var r = _view!.Recipe;
        var path = RecipePaths.Recipe(r.Id);
        page.TitleOf(r.Name).AddDialog(new ConfirmDialog("rec.delete_ask", [new ProblemNotice(Form.Problem), new El(Tag.P, new Say("rec.delete_text", ("image", r.Image)))], "rec.delete", path + "/delete", path, danger: true, icon: Ic.Trash));
    }
}

/// <summary>An earlier text of a recipe: what stood there, and "bring it back" (what stands now becomes an earlier text itself, so it can be brought back again).</summary>
[Page("/images/earlier/{id}", "docker.write", MaxBody = 4096)]
public sealed class RecipeEarlierPage(ReadEarlierText read, BringBackEarlierText back) : Page
{
    private EarlierTextView? _view;

    public override async ValueTask Load(PageContext c)
    {
        if (!Guid.TryParse(c.Route("id"), out var id)) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new RecipeKey(id));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (RecipePaths.Id(c) is not { } id) return PageResult.From(Error.NotFound());
        var result = await c.Run(back, new RecipeKey(id));
        return result.Ok ? PageResult.Redirect(RecipePaths.Recipe(result.Value.Recipe), "img.saved") : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var (r, note, before) = (_view!.Recipe, _view.Note, _view.Before);
        page.Title("rec.earlier_one").Back(RecipePaths.Recipe(r.Id)).Layout("narrow stack");
        var facts = new List<(string, IComponent)> { ("rec.name", new Text(note.Image)), ("rec.until", new Moment(note.At)) };
        if (before.Source == BuildWords.GitHub)
        {
            facts.Add(("rec.url", new Text(before.Url ?? "")));
            facts.Add(("rec.branch", new Text(before.Branch ?? "")));
            facts.Add(("rec.folder", new Text(before.Folder is { Length: > 0 } f ? f : "–")));
        }
        page.Add(new Card(null, new ProblemNotice(Form.Problem), new Facts([.. facts])));
        if (before.Dockerfile is { } text) page.Add(new CodeBox(text, "rec.dockerfile"));
        page.Add(new Form(RecipePaths.Earlier(note.Id), Array.Empty<IComponent>()) { Id = "back-form" });
        page.Add(new ActionBar(null, null, new Button("rec.bring_back", ButtonKind.Primary) { FormId = "back-form", IconName = Ic.Refresh }) { Pill = true });
    }
}
