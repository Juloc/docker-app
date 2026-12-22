using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// Keeps the state of the floating window (<see cref="IFloatWindow"/>, decision 930): the fields <c>state</c> (open, full, small), <c>key</c> and <c>next</c>, with the session's token. A plain post leads back to
/// <c>next</c> (PAGE-01); the script posts the same with <c>quiet</c>, so the next page load does not take the focus. It has no page of its own.
/// </summary>
[Page(FloatWindows.Address, Permissions.Session, PostOnly = true, MaxBody = 4 * 1024)]
internal sealed class WindowPage : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override ValueTask<PageResult> Post(PageContext c, FormData form) =>
        ValueTask.FromResult(c.KeepWindow(form.Get("state"), form.Get("key"), focus: form.Get("quiet") != "1")
            ? PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("next")) ?? "/")
            : PageResult.Fail(Error.Invalid("invalid", "Unknown window state.")));
}
