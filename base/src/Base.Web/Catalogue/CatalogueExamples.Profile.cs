using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The profile (decisions 868 and 877): the row of a computer, the avatar of a phone and the page's tray, each in every state. Only the catalogue shows a state on demand: the real shell writes what the person's own jobs and notifications are.</summary>
internal static partial class CatalogueExamples
{
    private static readonly DateTimeOffset ProfileDay = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static ActivityResult Ended(string label, bool failed) => new(1, label, failed, false, ProfileDay.AddMinutes(-3));

    [Example("Frame", "Profile", "The bell is its own key with the number of new notifications; the picture (a row at the foot of the side list on a computer, a key in the top bar on a phone) opens the profile popover with the running action, all actions, the account, light or dark and the sign-out. At the picture stands ONE sign: the ring while something runs (known = an arc, unknown = Material's turning arc), otherwise a small round mark (a tick or an exclamation mark). Every state, row on the left and keys on the right.", typeof(ShellProfile), typeof(ProfileSnapshot), Wide = true, Files = ["c/Profile.css", "c/ActivityRing.css"])]
    private static IComponent ProfileExample()
    {
        // show
        IReadOnlyList<ActivityView> none = [];
        IReadOnlyList<ActivityResult> nothing = [];
        (string Key, IReadOnlyList<ActivityView> Run, IReadOnlyList<ActivityResult> Ended, int Unread)[] states =
        [
            ("catalog.profile.none", none, nothing, 0),
            ("catalog.profile.new", none, nothing, 3),
            ("catalog.profile.run", [new("Backup", 0.4)], nothing, 3),
            ("catalog.profile.items", [new("Upload pictures", 0.33, 4, 12)], nothing, 3),
            ("catalog.profile.two", [new("Backup", 0.6), new("Import", 0.3)], nothing, 0),
            ("catalog.profile.open", [new("Import", null)], nothing, 0),
            ("catalog.profile.done", none, [Ended("Backup", false)], 3),
            ("catalog.profile.failed", none, [Ended("Backup", true)], 3),
        ];
        var rows = new List<IComponent>();
        foreach (var (key, run, ended, unread) in states)
            rows.Add(new El(Tag.Div,
                new El(Tag.Div, new T(key)).Class("rm"),
                new El(Tag.Nav, new ShellProfile("Mara Beispiel", run, ended, unread)).Class("nav").Class("catalog-profile-pc"),
                new El(Tag.Div, new ShellProfile("Mara Beispiel", run, ended, unread) { Phone = true }).Class("catalog-profile-phone")).Class("catalog-profile"));
        return new El(Tag.Div, [.. rows]).Class("stack");
        // end
    }

    [Example("Frame", "Notifications tray", "The content of the notifications page: one set-in tray with raised cards. First what runs (a thin flat bar: one fill when the progress is known, Material's moving bar when it is not), then what ended and was not seen (red before green), then the notifications by day; each card has a 3D tile and a tag with an icon at the right (Running, New, Done, Failed). Nothing at all is the empty state.", typeof(NoticeTray), Wide = true, Files = ["c/NoticeTray.css", "c/ActivityRing.css"])]
    private static IComponent NoticeTrayExample()
    {
        // show
        var now = ProfileDay;
        NoticeEntry[] notes =
        [
            new(1, "Start App", "Bank connected: Example Bank", "", null, "info", now.AddHours(-2), false),
            new(2, "Start App", "Contract \"Streaming\" ends in 14 days", "", null, "warn", now.AddDays(-1).AddHours(-3), false),
            new(3, "Start App", "Import finished: 42 bookings", "", null, "ok", now.AddDays(-3), true),
        ];
        return new El(Tag.Div,
            new NoticeTray([new("Upload pictures", 0.33, 4, 12), new("Import", null)], [Ended("Backup", true), Ended("Export", false)], notes),
            new NoticeTray([], [], [])).Class("stack");
        // end
    }
}
