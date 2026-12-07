using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;
using DockerApp.Machine;

namespace DockerApp.Images;

/// <summary>
/// The page that asks before an image is removed, and takes the post of a pull (slice 3b, decision 70; works without script). Removing says what is lost: nothing but the image, which a pull brings back while the registry still has its tag; an image that a
/// container (a stopped one too) was made from shows why it cannot go and has no button. A pull is one click in the row (a form that posts to this address), so the page asks nothing for it; opened by its address it shows what is fetched.
/// </summary>
[Page("/images/{id}/confirm/{verb}", "docker.write", MaxBody = 4096)]
public sealed class ImageConfirmPage(ReadImageAsk read, PullImage pull, RemoveImage remove) : Page
{
    private string _verb = "";
    private ImageAsk? _ask;

    public override async ValueTask Load(PageContext c)
    {
        _verb = c.Route("verb") ?? "";
        if (_verb is not ("pull" or "remove")) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new ImageIdInput(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _ask = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var input = new ImageIdInput(c.Route("id") ?? "");
        var result = c.Route("verb") switch
        {
            "pull" => await c.Run(pull, input),
            "remove" => await c.Run(remove, input),
            _ => Error.NotFound(),
        };
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var a = _ask!;
        var back = "/images";
        var action = "/images/" + a.Id + "/confirm/" + _verb;
        var kv = new List<El>
        {
            KitParts.Kv(new T("confirm.kv.image"), new Text(a.Name)),
            KitParts.Kv(new T("confirm.kv.size"), new SayBytes("confirm.kv.size_value", [("size", a.Size)])),
            KitParts.Kv(new T("confirm.kv.used_by"), a.UsedBy.Count == 0 ? new T("store.unused") : new Text(string.Join(", ", a.UsedBy))),
        };
        if (_verb == "pull")
        {
            var tag = a.Tags.FirstOrDefault(t => DockerApp.Docker.DockerAccess.SplitTag(t) is not null);
            if (tag is null)
            {
                page.Title("confirm.pull.title").AddDialog(new DialogCard("confirm.pull.title", back, [new Notice("warn", new T("confirm.pull.no_tag"))], [], [new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }], size: 's'));
                return;
            }
            page.Title("confirm.pull.title").AddDialog(new ConfirmDialog("confirm.pull.title", [new Muted(new TWith("confirm.pull.text", "name", tag)), KitParts.Values([.. kv]), new Muted("confirm.pull.keeps")], "act.pull", action, back, danger: false, icon: "download"));
            return;
        }
        var question = new List<IComponent> { new Muted(new TWith("confirm.remove.image", "name", a.Name)), KitParts.Values([.. kv]) };
        if (a.UsedBy.Count > 0)
        {
            question.Add(new Notice("warn", new T("confirm.remove.refused.in_use")));
            page.Title("confirm.remove.image_title").AddDialog(new DialogCard("confirm.remove.image_title", back, [.. question], [], [new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }], size: 's'));
            return;
        }
        question.Add(new Muted(a.Tags.Count > 0 ? new T("confirm.remove.image_back") : new T("confirm.remove.image_untagged")));
        page.Title("confirm.remove.image_title").AddDialog(new ConfirmDialog("confirm.remove.image_title", [.. question], "act.remove", action, back, danger: true, icon: Ic.Trash));
    }
}
