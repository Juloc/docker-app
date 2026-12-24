using Base.Ui;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>The foot of a list's panel, only when there is something to say: the last look (at Docker, a count) is older than ten minutes, or this machine has no catalog file. A refused catalog file is a notice of its own.</summary>
public sealed class EngineLine(DateTimeOffset? at, CatalogState catalog = CatalogState.Ok) : IComponent
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);

    public void Write(ref Html h)
    {
        var line = new Sequence();
        var old = at is { } when && h.Context.Now - when > Fresh;
        var missing = catalog == CatalogState.Missing;
        if (!old && !missing) return;
        if (old) line.Add(new T("machine.stand")).Add(new Text(" ")).Add(new AgoText(at!.Value)).Add(new Text(missing ? ". " : ""));
        if (missing) line.Add(new T("machine.catalog_missing"));
        new Muted(line).Write(ref h);
    }
}
