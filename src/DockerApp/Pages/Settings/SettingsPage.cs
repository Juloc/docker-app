using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace DockerApp.Settings;

/// <summary>
/// The old address of the settings: the app's own settings are areas of the settings menu (UI-RULES B3, decision 423), the first of them is the update window, so this address only leads there. The look of the person is the base's area Appearance,
/// so nothing is kept here twice. Whoever may not change the installation's settings goes to the account.
/// </summary>
[Page("/settings", Permissions.Session, MaxBody = 4096)]
public sealed class SettingsPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect(c.Allows(BasePermissions.Settings) ? "/settings/updates" : "/account");
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}
