using Base.Core;
using Base.Service;
using Base.Ui;

namespace DockerApp.Items;

/// <summary>
/// The three number boxes of the list (open, done, all), as a part that arrives after the page (<see cref="Deferred"/>): a call of its own and a trip of its own, so the page itself keeps its two trips.
/// Two of the boxes lead to the list as the filter shows it.
/// </summary>
[Part("/items/counts", "items.read")]
public sealed class ItemCountsPart(CountItems count) : Part
{
    private ItemCounts _counts = new(0, 0, 0);

    public override string? TitleKey => "items.counts";

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(count, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _counts = result.Value;
    }

    public override IComponent Define() =>
        new NumberStrip("items.counts",
            new NumberBox(Ic.Clock, _counts.Open, "items.state.open", "/?open=1"),
            new NumberBox(Ic.Check, _counts.Done, "items.state.done"),
            new NumberBox(Ic.List, _counts.All, "items.filter.all", "/"));
}
