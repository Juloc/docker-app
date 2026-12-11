using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The first page leads to the stacks (owner's decision of 11 Dec 2026: the menu is Docker-native and the stacks list is where a person starts). The old briefing page is gone; its counters are the strip of <c>/stacks</c>.
/// </summary>
[Page("/", "docker.read", MaxBody = 1024)]
public sealed class MachinePage : Page
{
    public override ValueTask Load(PageContext c) { c.Redirect("/stacks"); return ValueTask.CompletedTask; }

    public override void Define(PageBody page) { }
}
