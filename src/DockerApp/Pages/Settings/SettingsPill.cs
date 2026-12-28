using Base.Ui;
using Base.Web.Settings;

namespace DockerApp.Settings;

/// <summary>
/// The one save of a settings area (UI-26, UI-27): the area's card is a <see cref="SettingsGroup"/> with the id <see cref="FormId"/>, it has <c>Save = false</c> (no button of its own), and the page's action pill carries the save (its button names the form,
/// so it works without script, PAGE-01).
/// </summary>
internal static class SettingsPill
{
    public const string FormId = "settings";

    public static SettingsGroup Group(string titleKey, IReadOnlyList<SettingField> fields, IReadOnlyDictionary<string, string> stored, FormState state, string action) =>
        new(titleKey, fields, stored, state, action) { Id = FormId, Save = false };

    public static ActionBar Save() => new(null, null, new Button("common.save") { FormId = FormId, IconName = Ic.Check }) { Pill = true };       // the key stands from the first picture: nothing comes or goes after the load (rule 30)
}
