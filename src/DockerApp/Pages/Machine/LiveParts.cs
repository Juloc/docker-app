using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The live values of the containers list: every live cell of the rows the page shows (the same filter in the address), written by <see cref="ContainersTable.LiveCell"/>, the writer of the table itself. A reading person's script asks it when the
/// machine stream names <see cref="LiveNames.RegionContainersList"/>. Opened by hand it shows the values as a plain page.
/// // stopgap: belongs in base (CODE-07): value-only live updates of an explorer table.
/// </summary>
[Part("/parts/containers-values", "docker.read")]
public sealed class ContainersLivePart(ReadContainers read) : Part
{
    public const string Address = "/parts/containers-values";

    private ContainersView _view = ContainersView.NotRead;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new ContainerFilter(ListBuild.ParseState(c.Query("f")), c.Query("q") is { Length: > 0 and <= 80 } q ? q : null));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override IComponent Define() => new LiveCellList((ref Html h) =>
    {
        foreach (var line in _view.Lines)
            foreach (var col in ContainersTable.LiveColumns)
            {
                LiveCells.Open(ref h, ContainersTable.LiveKey(line.Row), col);
                ContainersTable.LiveCell(ref h, col, line, _view.Host);
                LiveCells.Close(ref h);
            }
    });
}

/// <summary>The live values of the stacks list: the stacks the page shows (same chip and search) and the containers of the stacks that are open (<c>?open=</c>), written by <see cref="StacksTable.LiveCell"/>. See <see cref="ContainersLivePart"/>.</summary>
[Part("/parts/stacks-values", "docker.read")]
public sealed class StacksLivePart(ReadOverview read) : Part
{
    public const string Address = "/parts/stacks-values";

    private IReadOnlyList<StackLine> _stacks = [];
    private IReadOnlySet<string> _open = new HashSet<string>();

    public override async ValueTask Load(PageContext c)
    {
        var show = StacksPage.ParseShow(c.Query("f"));
        _open = StacksPage.ParseOpen(c.Query("open"));
        var result = await c.Run(read, new StackFilter(null, c.Query("q") is { Length: > 0 and <= 80 } q ? q : null));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _stacks = show is null ? result.Value.Stacks : [.. result.Value.Stacks.Where(s => StacksPage.Matches(s, show))];
    }

    public override IComponent Define() => new LiveCellList((ref Html h) =>
    {
        foreach (var stack in _stacks)
        {
            StackEntry[] rows = [new(stack), .. _open.Contains(stack.Name) && stack.Kids is { Count: > 0 } kids ? kids.Select(k => new StackEntry(stack, k)) : []];
            foreach (var row in rows)
                foreach (var col in StacksTable.LiveColumns)
                {
                    LiveCells.Open(ref h, StacksTable.LiveKey(row), col);
                    StacksTable.LiveCell(ref h, col, row);
                    LiveCells.Close(ref h);
                }
        }
    });
}
