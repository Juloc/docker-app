using Base.Accounts;
using Base.Ui;
using Base.Web;

namespace DockerApp.Backup;

/// <summary>
/// The emergency sheet (decision 210): a page to print and fill in by hand, for the day the machine is gone. Empty lines for the recovery key, the Google sign-in and where the disk is, and four steps in plain words. The app prints no secret on it: what
/// belongs there is written by the person on the paper.
/// </summary>
[Page("/backup/emergency-sheet", BasePermissions.Settings, MaxBody = 4096)]
public sealed class EmergencySheetPage : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    /// <summary>Lines to write on.</summary>
    private static IComponent[] Lines(string line, int count) => [.. Enumerable.Range(0, count).Select(_ => (IComponent)new El(Tag.P, new Text(line)).Class("mono"))];

    public override void Define(PageBody page)
    {
        page.Title("sheet.title").Back("/backup").Layout("narrow stack");
        page.Add(new Card(null, new El(Tag.P, new T("sheet.intro")), new El(Tag.P, new T("sheet.print_hint")).Class("muted")));
        // 52 letters and digits in 13 groups of four, as the key is shown once
        page.Add(new Card("sheet.key", [new El(Tag.P, new T("sheet.key_hint")).Class("muted"), .. Lines("____ - ____ - ____ - ____ - ____", 2), .. Lines("____ - ____ - ____", 1)]));
        page.Add(new Card("sheet.google", [new El(Tag.P, new T("sheet.google_address")), .. Lines("______________________________", 1), new El(Tag.P, new T("sheet.google_codes")), .. Lines("______________  ______________", 4)]));
        page.Add(new Card("sheet.disk", [new El(Tag.P, new T("sheet.disk_hint")).Class("muted"), .. Lines("______________________________", 3)]));
        page.Add(new Card("sheet.steps", new El(Tag.Ol, [.. Enumerable.Range(1, 4).Select(i => (IComponent)new El(Tag.Li, new T("sheet.step" + i)))])));
    }
}
