using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The list of the administration (decision 859): the areas the person may open that are not settings, each with its icon, name, line and an arrow, as the app's settings page lists the settings. A phone reaches it from the link "Administration" in the person menu
/// and an area leads back to it; a wide screen leaves it for the first area (the entry "Administration" at the foot of the side menu). A person who may open none of the areas gets the same answer as for a page that does not exist; the areas check their own permission (SEC-03).
/// </summary>
[Page("/administration", Permissions.Session)]
internal sealed class AdministrationPage(ShellInfo shell) : Page
{
    public override ValueTask Load(PageContext c)
    {
        if (!shell.HasAdminArea(c.Allows, c.Caller)) c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("shell.admin").Layout("narrow stack");
        page.Add(new SettingsAreas { Admin = true });
    }
}
