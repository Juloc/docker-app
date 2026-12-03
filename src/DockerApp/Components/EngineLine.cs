using Base.Ui;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>The quiet line under the stacks (<c>quiet</c> with a clock): when the last look was, and the version of Docker and of the filter. Words from the texts, values encoded.</summary>
public sealed class EngineLine(MachineView view) : IComponent
{
    public void Write(ref Html h)
    {
        if (view.At is null && view.Engine is null) return;
        h.Open(Tag.P); h.Class("quiet"u8); Icon.Write(ref h, Ic.Clock);
        if (view.At is { } at) { h.T("machine.looked"); h.Text(" "); h.Ago(at); }
        if (view.Engine is { } e)
        {
            if (view.At is not null) h.Text(" · ");
            h.T("machine.engine", ("docker", e.DockerVersion ?? "?"), ("filter", e.FilterVersion));
        }
        h.Close(Tag.P);
    }
}
