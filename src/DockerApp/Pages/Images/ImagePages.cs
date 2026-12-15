using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;
using DockerApp.Machine;

namespace DockerApp.Images;

/// <summary>
/// Pulls or removes an image: a small post from the row, the panel or the menu, no question (decision 165: the button is the confirmation; an image that a container was made from is refused by the service with its reason). The address only leads
/// to the list; the answer is the job's page (the steps of a pull or a removal are worth following).
/// </summary>
[Page("/images/{id}/{verb}", "docker.write", MaxBody = 4096)]
public sealed class ImageActionPage(PullImage pull, RemoveImage remove, ActionRunner runner) : Page
{
    private string _id = "";

    public override ValueTask Load(PageContext c)
    {
        _id = c.Route("id") ?? "";
        if (c.Route("verb") is not ("pull" or "remove")) { c.Fail(Error.NotFound()); return ValueTask.CompletedTask; }
        if (c.Request.Method == "GET") c.Redirect("/images");
        return ValueTask.CompletedTask;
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
        return result.Ok ? await Stay.Came(c, runner, form, "/images", result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page) => ActionFailed.Define(page, _id.Length > 12 ? _id[..12] : _id, "/images", Form.Problem);
}
