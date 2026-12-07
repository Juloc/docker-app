using Base.Ui;

namespace DockerApp.Events;

/// <summary>
/// The address the button "Seen" of the list "needs a look" posts to (slice 7, decision 75): the event leaves the list and the answer leads back to the first page. It takes a form only; opened with a plain address (no form) it leads to the first page,
/// where the button is. Works without script.
/// </summary>
[Page("/events/{id}/seen", "docker.write", MaxBody = 4096)]
public sealed class EventSeenPage(MarkEventSeen mark) : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect("/");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(mark, new EventId(long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0));
        return result.Ok ? PageResult.Redirect("/") : DockerApp.Databases.Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page) { }
}
