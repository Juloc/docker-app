using Base.Ui;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>The small foot of a list's panel (UI-RULES D1: no loose text under the cards): when the last look at Docker was, and what is known of the catalog. Words from the texts, values encoded.</summary>
public sealed class EngineLine(DateTimeOffset? at, CatalogState catalog) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.P); h.Class("muted"u8);
        if (at is { } when) { h.T("machine.looked"); h.Text(" "); h.Ago(when); h.Text(". "); }
        h.T(catalog switch { CatalogState.Ok => "machine.catalog_ok", CatalogState.Refused => "machine.catalog_refused", _ => "machine.catalog_missing" });
        h.Close(Tag.P);
    }
}
