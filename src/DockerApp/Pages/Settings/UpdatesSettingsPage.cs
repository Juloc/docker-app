using Base.Accounts;
using Base.Ui;

namespace DockerApp.Settings;

/// <summary>
/// The old address of the update window's settings (owner's C5): the window is edited only on the Updates page, in its card, so a link or a bookmark leads there with the card open. Whoever may not change the installation's settings sees the card closed.
/// </summary>
[Page("/settings/updates", "docker.read", MaxBody = 4096)]
public sealed class UpdatesSettingsPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect(c.Allows(BasePermissions.Settings) ? "/updates?edit=window" : "/updates");
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}
