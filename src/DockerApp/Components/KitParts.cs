using Base.Ui;

namespace DockerApp;

/// <summary>The time of day of a moment, in the person's zone.</summary>
public sealed class ClockText(DateTimeOffset at) : IComponent
{
    public void Write(ref Html h) => h.Clock(at);
}

/// <summary>A moment as date and time of day, in the person's language and zone.</summary>
public sealed class Moment(DateTimeOffset at) : IComponent
{
    public void Write(ref Html h) => h.At(at);
}

/// <summary>A count with its noun from the texts (<c>key.one</c> and <c>key.other</c>): "1 container", "3 containers".</summary>
public sealed class Counted(string key, int n) : IComponent
{
    public void Write(ref Html h) => h.Plural(key, n);
}

/// <summary>
/// Several components one after the other with nothing around them. The body of a live region is a sequence, so the browser compares and replaces its children one by one (the base's <c>LiveRegion</c>): a number that changed glows, the rest of the
/// page stays as it is; the element of the region takes no room of its own, so the children lie in the page's own column.
/// </summary>
public sealed class Sequence : IComponent
{
    private readonly List<IComponent> _items = [];

    public Sequence Add(IComponent item) { _items.Add(item); return this; }

    public void Write(ref Html h)
    {
        foreach (var item in _items) item.Write(ref h);
    }
}
