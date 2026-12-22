using Base.Ui;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>The small foot of a list's panel (UI-RULES D1: no loose text under the cards): when the last look at Docker was, and what is known of the catalog. Words from the texts, values encoded.</summary>
public sealed class EngineLine(DateTimeOffset? at, CatalogState catalog) : IComponent
{
    public void Write(ref Html h)
    {
        var line = new Sequence();
        if (at is { } when) line.Add(new T("machine.looked")).Add(new Text(" ")).Add(new AgoText(when)).Add(new Text(". "));
        new Muted(line.Add(new T(catalog switch { CatalogState.Ok => "machine.catalog_ok", CatalogState.Refused => "machine.catalog_refused", _ => "machine.catalog_missing" }))).Write(ref h);
    }
}
