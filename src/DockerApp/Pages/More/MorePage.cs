using Base.Ui;

namespace DockerApp.More;

/// <summary>
/// The old address of the phone's "More" page (owner's C8): the base's own "More" menu in the phone's bar holds the rest now, so a link or a bookmark leads to the first place.
/// </summary>
[Page("/more", "docker.read", MaxBody = 4096)]
public sealed class MorePage : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect("/stacks");
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}
