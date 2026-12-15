using Base.Ui;

namespace DockerApp;

/// <summary>
/// After an action the person stays on the page they clicked on (decision 165, the owner: "no odd redirecting, confirm and then do the action"). The post waits a few
/// seconds for the job; when it ended, the clicked page is shown with a note (done, or did not work, with a link to the job); when it still runs, the job's page, where its
/// steps can be followed.
/// </summary>
public static class Stay
{
    private static readonly string[] Places = ["/containers", "/stacks", "/images", "/networks", "/volumes", "/history", "/schedules"];

    /// <summary>The page the form came from (<c>next</c> or <c>h</c>) when it is a path of this list's pages, else <paramref name="fallback"/>.</summary>
    public static string Here(FormData form, string fallback)
    {
        foreach (var name in new[] { "next", "h" })
        {
            var here = form.Get(name);
            if (here is { Length: > 0 and < 400 } && here[0] == '/' && !here.Contains("//") && !here.Contains('\\') && !here.Contains(' ')
                && Places.Any(p => here.StartsWith(p, StringComparison.Ordinal) && (here.Length == p.Length || here[p.Length] is '/' or '?'))) return here;
        }
        return fallback;
    }

    public static async Task<PageResult> Came(PageContext c, ActionRunner runner, FormData form, string fallback, string job)
    {
        var here = Here(form, fallback);
        var until = Environment.TickCount64 + 3000;
        while (runner.Find(job) is { Done: false } && Environment.TickCount64 < until) await Task.Delay(100, c.Ct);
        return runner.Find(job) is { Done: true } done
            ? PageResult.Redirect(here, done.Succeeded ? "act.hint.ok" : "act.hint.failed", null, new HintAction("/actions/" + job, "stk.note.job"))
            : PageResult.Redirect("/actions/" + job);
    }
}
