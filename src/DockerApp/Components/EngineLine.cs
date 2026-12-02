using Base.Ui;
using System.Globalization;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>The quiet line under the stacks: the version of Docker and of the filter, when the last look was, and what is known of the catalog. Words from the texts, values encoded.</summary>
public sealed class EngineLine(MachineView view) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.P); h.Class("muted"u8);
        if (view.Engine is { } e)
        {
            h.T("machine.engine", ("docker", e.DockerVersion ?? "?"), ("api", e.DockerApi ?? "?"), ("filter", e.FilterVersion));
            h.Text(" ");
        }
        if (view.At is { } at) { h.T("machine.looked"); h.Text(" "); h.Ago(at); h.Text(". "); }
        h.T(view.Catalog switch { CatalogState.Ok => "machine.catalog_ok", CatalogState.Refused => "machine.catalog_refused", _ => "machine.catalog_missing" });
        h.Close(Tag.P);
    }
}
