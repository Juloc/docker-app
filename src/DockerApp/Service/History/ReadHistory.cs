using Base.Core;
using Base.Service;
using DockerApp.Machine;

namespace DockerApp.History;

/// <summary>
/// A page of the history (decision 69): what was done and by whom, the newest first, by cursor; cut by a filter (all, actions of people, an AI and the update window, or failures) and, for the tab of a stack, by the stack. One statement on the request's
/// read connection. The lines hold names and codes only (<c>HistoryLog</c>), but they are the owner's business: no tool for it yet.
/// </summary>
[NoTool("it only feeds the pages")]
public sealed class ReadHistory(HistoryStore store) : Service<HistoryIn, HistoryPageView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(HistoryIn input) =>
        input.Stack is not null && !EngineNames.IsPlain(input.Stack) ? Error.NotFound() : input.Limit is < 1 or > HistoryStore.MaxLimit ? Error.Invalid("invalid", "That is not a number of lines.") : null;

    protected override async ValueTask<Result<HistoryPageView>> Run(Call<HistoryIn> c) =>
        await store.PageAsync(c.Sql, c.In, HistoryRules.ParseFilter(c.In.Filter), c.Ct);
}
