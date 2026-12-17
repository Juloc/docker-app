using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace DockerApp.Settings;

/// <summary>
/// The settings (UI-12, F25, C9): one page in the app's own menu; the frame lays the areas out beside every page under it (SettingsBeside): the personal ones first, then the app's own (events, copies, terminals, Caddy) and Administration. Each area's way back leads here.
/// Whoever may not change the installation's settings goes to the account.
/// </summary>
[Page("/settings", Permissions.Session, MaxBody = 4096)]
public sealed class SettingsPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        if (!c.Allows(BasePermissions.Settings)) c.Redirect("/account");
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("settings.title").Layout("narrow stack");
    }
}
