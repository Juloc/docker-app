using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The parts of an updates page (the owner's design of 22 December 2026): the head with the count, the head of one update, the list of updates with its rows, and the step timeline. All data is made up.</summary>
internal static partial class CatalogueExamples
{
    [Example("Updates", "Update hero", "The head of an updates page: one picture with the count as a badge, the state in words, one line of why and, only while something runs, the meter of the whole run (UpdateHero). The four states are Ready, Running, Done (all current, a green check instead of the count) and Failed (some were put back). The head keeps its size in every state. The picture is the family's image of the app (ImageHref, a path of this server); without it a symbol tile is drawn.", typeof(UpdateHero), typeof(UpdateHeroState))]
    private static IComponent UpdateHeroes()
    {
        // show
        return new El(Tag.Div,
            new UpdateHero(UpdateHeroState.Ready, 8) { Why = "3 with a security fix · 1 restart needed · last looked today 01:30" },
            new UpdateHero(UpdateHeroState.Running, 3) { Percent = 42, Now = "Finance: Download · 30 of 72 MB", Why = "Your windows stay open." },
            new UpdateHero(UpdateHeroState.Done, 0) { Why = "All apps and machines are up to date." },
            new UpdateHero(UpdateHeroState.Failed, 1) { Why = "The old version runs again. It is tried again tonight." }).Class("stack");
        // an app: new UpdateHero(state, count) { Why = ..., Percent = ..., Now = ..., ImageHref = "/img/rechner.svg" }; the app writes it again while an update runs (inside a LiveRegion, or the page refreshes with NoScriptRefresh)
        // end
    }

    [Example("Updates", "Update head", "The head of the page of one update (UpdateHead): picture or symbol tile, the name large, \"from to\" and the machine, the tags (security, restart) and a ring with the percent and one small line. Not started shows a dash; running, done (ok) and failed (danger) have the same size. The name is no heading: the page's h1 stands elsewhere.", typeof(UpdateHead))]
    private static IComponent UpdateHeads()
    {
        // show
        static UpdateHead Head(int? percent, string ringText, string ringState = "") => new("Finance", "2.3.0") { From = "2.2.0", Where = "Home server", Security = true, Restart = true, Percent = percent, RingText = ringText, RingState = ringState };
        return new El(Tag.Div,
            Head(null, "ready"),
            Head(7, "step 2/5"),
            Head(100, "done", "ok"),
            Head(64, "failed", "danger")).Class("stack");
        // an app: new UpdateHead(app.Name, next) { From = now, Where = machine.Name, ImageHref = "/img/finance.svg", Percent = ..., RingText = ... }, written again while the update runs
        // end
    }

    [Example("Updates", "Update facts", "The facts of an updates page under its title (UpdateFacts): large tags for security (amber), restart (blue) and put back (amber), one green tag when nothing waits, and when it was looked for at the end (on a phone under the tags). A count of 0 writes no tag.", typeof(UpdateFacts))]
    private static IComponent UpdateFactsLine()
    {
        // show
        return new El(Tag.Div,
            new UpdateFacts { Security = 3, Restart = 1, Checked = "Last looked today 01:30" },
            new UpdateFacts { Done = true, Checked = "Last looked today 01:30" },
            new UpdateFacts { PutBack = 1 }).Class("stack");
        // an app: the page's h1 first, then new UpdateFacts { Security = ..., Restart = ..., Checked = ... }
        // end
    }

    [Example("Updates", "Update list", "The updates of one place (a machine or the apps) in a set-in well with raised rows (UpdateList with UpdateRow; on a phone only the rows are raised): picture, name as a link to the detail page, a small key behind it that opens what is new (Notes), \"from to\" and size, tags (security, restart) and two white raised keys, \"Update\" and \"Skip\" (round on a phone; no menu). A row that runs shows five step marks with the words of the step and its percent; its keys are hidden but keep their room, so nothing moves. Done shows a green badge, Failed a red tint and a badge (and can still be skipped); with PutBack the badge says put back and the first key tries again. In a narrow list the tags and then the keys lose their words, never the name or the version. With Actions (the same MenuItems as RowKeys) each further one is a key where the row is wide enough, else a line of the \"⋯\", in columns over the rows. The group of the skipped ones has one key, \"Show it again\" (Undo), and no count. NowShort is what a narrow list shows in place of the words of the step or the second line. A row can carry a part of the app in the place of \"Update\" that stays in every state and shows its progress itself (Do); the row then writes no percent and no state badge. A place can carry a tag beside its count (Tag). An app can add at most two marks of its own to a row, after security and restart (Marks: text key, icon, tone info, warn or gone; gone is for broken things only). A long reason or note may wrap with WrapNote (two lines on a wide list, three on a narrow one; not while the row runs). A place with nothing to do is the head alone with the tag \"up to date\" (Current).", typeof(UpdateList), typeof(UpdateRow), typeof(UpdateRowState))]
    private static IComponent UpdateLists()
    {
        // show
        (string Name, string Value)[] Of(string id) => [("update", id)];
        UpdateRow Row(string name, string id, string from, string to, long size) => new(name, "/base/catalog?part=update-list&update=" + id) { Id = id, From = from, To = to, SizeBytes = size, ActionAddress = "/base/catalog", ActionFields = Of(id), SkipAddress = "/base/catalog", SkipFields = Of(id) };
        var notes = new UpdateNotes("Finance 2.3.0", [
            new(UpdateNoteKind.New, "Receipts at the booking", "Attach a photo or a PDF, it stays with the booking."),
            new(UpdateNoteKind.Better, "Charts in the new look", "Calmer, with the values at the bars."),
        ]) { Date = "21 December" };
        var waiting = Row("Finance", "finance", "2.2.0", "2.3.0", 72_000_000);
        UpdateRow Own(string name, string id, UpdateRowState state) => new(name, "/base/catalog?part=update-list&update=" + id)
        {
            From = "1.0.0", To = "1.1.0", State = state, Step = 1, StepPercent = 40, Now = "Download · 24 of 61 MB", NowShort = "Download", SkipAddress = "/base/catalog", SkipFields = Of(id),
            Do = new JobKey("/base/catalog", "updaterow.go")
            {
                Kind = ButtonKind.Outline, Fields = Of(id), PhoneRound = true,
                State = state switch { UpdateRowState.Running => JobKeyState.Running(40), UpdateRowState.Done => JobKeyState.Done(), _ => JobKeyState.Ready },
            },
        };
        return new El(Tag.Div,
            new UpdateList([
                new UpdateRow("Finance", "/base/catalog") { Id = "finance", From = "2.2.0", To = "2.3.0", SizeBytes = 72_000_000, Notes = notes, ActionAddress = "/base/catalog", ActionFields = Of("finance"), SkipAddress = "/base/catalog", SkipFields = Of("finance") },
                new UpdateRow("Jularr", "/base/catalog?part=update-list&update=jularr") { From = "1.8.0", To = "1.9.0", SizeBytes = 95_000_000, Security = true, Restart = true, ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
                new UpdateRow("Docker app", "/base/catalog?part=update-list&update=docker") { From = "1.6.0", To = "1.6.1", State = UpdateRowState.Running, Step = 1, StepPercent = 40, Percent = 28, Now = "Download · 24 of 61 MB", NowShort = "Download", ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
                new UpdateRow("Notes", "/base/catalog?part=update-list&update=notes") { From = "3.0.1", To = "3.0.2", State = UpdateRowState.Failed, Step = 4, Now = "Check not green · the old version runs again", ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
                new UpdateRow("Mail", "/base/catalog?part=update-list&update=mail") { From = "1.2.0", To = "1.2.1", State = UpdateRowState.Failed, Step = 4, Now = "Check not green · the old version runs again", NowShort = "Put back", PutBack = true, ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
                new UpdateRow("Calendar", "/base/catalog?part=update-list&update=calendar") { From = "1.4.0", To = "1.5.0", State = UpdateRowState.Done, ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
            ]) { Title = "Home server", Subtitle = "Debian 13 · Docker", Tag = Badge.OfText("Restart needed", BadgeKind.Info) },
            new UpdateList([
                new UpdateRow("Restart needed", "/base/catalog?sheet=1") { Symbol = "power", From = "New kernel", Key = new("catalog.entry.open", "power", "/base/catalog?sheet=1") },
                new UpdateRow("Caddy does not start", "/base/catalog?part=update-list&update=caddy") { Symbol = "power", From = "Apps are away", State = UpdateRowState.Failed, Key = new("catalog.bar_restart", "check"), ActionAddress = "/base/catalog" },
                new UpdateRow("Office PC is back", "/base/catalog?part=update-list&update=office") { Symbol = "check-circle", State = UpdateRowState.Done, Note = "All apps run", NoBadge = true },
            ]) { Title = "Office PC", Subtitle = "Debian 13" },
            new UpdateList([Own("Photos", "own-ready", UpdateRowState.Ready), Own("Music", "own-run", UpdateRowState.Running), Own("Books", "own-done", UpdateRowState.Done)]) { Title = "A part of its own", Subtitle = "Do" },
            new UpdateList([
                new UpdateRow("Finance", "/base/catalog?part=update-list&update=major") { From = "2.3.0", To = "3.0.0", Marks = [("catalog.mark_major", "arrow-up", "warn")], ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
                new UpdateRow("Notes", "/base/catalog?part=update-list&update=data") { From = "3.0.2", To = "3.1.0", Marks = [("catalog.mark_database", "database", "info")], ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
                new UpdateRow("Jularr", "/base/catalog?part=update-list&update=all") { From = "1.9.0", To = "2.0.0", Security = true, Restart = true, Marks = [("catalog.mark_major", "arrow-up", "warn"), ("catalog.mark_database", "database", "info")], ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
                new UpdateRow("Calendar", "/base/catalog?part=update-list&update=long") { From = "1.5.0", To = "1.6.0", State = UpdateRowState.Failed, Step = 2, Now = "The database could not be brought up to date because one table still holds two entries of the same name. Version 1.5.0 runs again, nothing was lost, and the next try waits until the entry is renamed.", NowShort = "Put back", PutBack = true, WrapNote = true, ActionAddress = "/base/catalog", SkipAddress = "/base/catalog" },
                new UpdateRow("Restart needed", "/base/catalog?sheet=1") { Symbol = "power", From = "A new kernel is installed and waits for a restart; the apps are away for about two minutes while the machine comes back", Key = new("catalog.bar_restart", "power", "/base/catalog?sheet=1"), WrapNote = true },
            ]) { Title = "Marks and long reasons", Subtitle = "Marks, WrapNote" },
            new UpdateList([
                new UpdateRow("Finance", "/base/catalog?part=update-list&update=keys") { From = "2.2.0", To = "2.3.0", ActionAddress = "/base/catalog", TwoPlaces = true, Actions = [MenuItem.Link("table.open", "/base/catalog", Ic.External), MenuItem.Link("common.edit", "/base/catalog", Ic.Edit), MenuItem.Link("common.delete", "/base/catalog", Ic.Trash, danger: true)] },
                new UpdateRow("Notes", "/base/catalog?part=update-list&update=fewer") { From = "3.0.1", To = "3.0.2", ActionAddress = "/base/catalog", TwoPlaces = true, Actions = [MenuItem.Link("table.open", "/base/catalog", Ic.External)] },
            ]) { Title = "Keys where there is room", Subtitle = "Actions" },
            new UpdateList([]) { Title = "Laptop", Subtitle = "Windows 11", Current = true },
            new UpdateList([new UpdateRow("Photos", "/base/catalog?part=update-list&update=photos") { To = "1.4.0", Undo = true, SkipAddress = "/base/catalog", SkipFields = Of("photos") }]) { Title = "Skipped", Subtitle = "The next version appears by itself again", Symbol = "x" }).Class("stack");
        // an app: new UpdateList(rows) { Title = machine.Name, Subtitle = ... }; a row is made from what the Rechner server knows: ActionAddress and SkipAddress are its own post addresses with the id (and the version) in the fields
        // end
    }

    [Example("Updates", "Update notes", "What is new in a version (UpdateNotes with UpdateNoteLine): a coloured tile per kind (new, better, fixed, security; a line without kind has a small dot), a head and a sentence, the kind as a word on a wide screen. Written by itself it is the card of the detail page (id \"notes\"); in an UpdateRow it is the popover behind the small key at the name.", typeof(UpdateNotes), typeof(UpdateNoteLine), typeof(UpdateNoteKind))]
    private static IComponent UpdateNotesCard()
    {
        // show
        return new UpdateNotes("New in 2.3.0", [
            new(UpdateNoteKind.New, "Receipts at the booking", "Attach a photo or a PDF, it stays with the booking."),
            new(UpdateNoteKind.Better, "Charts in the new look", "Calmer, with the values at the bars."),
            new(UpdateNoteKind.Fixed, "3 faults fixed", "Windows remember their size again."),
            new(UpdateNoteKind.Security, "Sign-in secured", "Closes a hole, please install soon."),
            new(UpdateNoteKind.Plain, "Smaller download", null),
        ]) { Date = "21 December" };
        // an app: new UpdateNotes(title, lines) { Date = ..., ImageHref = AppPictures.Href("finance") } on the detail page, and the same as Notes of an UpdateRow with the name and version as title
        // end
    }

    [Example("Updates", "Update history", "The card \"Recently\" under the lists of an updates page (UpdateHistory with UpdatePast rows): picture or symbol tile, name and version, when, in the same set-in well as the list, and a tag \"updated\" (green) or \"put back\" (amber). Without rows nothing is written.", typeof(UpdateHistory), typeof(UpdatePast))]
    private static IComponent UpdateHistories()
    {
        // show
        return new UpdateHistory([
            new UpdatePast("Calendar", "1.4.0", "yesterday · 03:12", false),
            new UpdatePast("Mail", "1.2.1", "20 Dec · 03:05", true),
            new UpdatePast("Home server", null, "19 Dec · 03:00", false) { Symbol = "monitor" },
        ]);
        // an app: new UpdatePast(name, version, when, putBack) { ImageHref = AppPictures.Href("calendar") }, with BaseAppOptions.AppPictures and the sets named in <BaseAppIcon>
        // end
    }

    [Example("Updates", "Update note", "The quiet line under the lists of an updates page (UpdateNote): a shield and one sentence of the app about what happens before and after an update.", typeof(UpdateNote))]
    private static IComponent UpdateNoteLineExample()
    {
        // show
        return new UpdateNote("Before every update what is needed is saved. If something goes wrong, the old version runs again.");
        // end
    }

    [Example("Updates", "Step timeline", "The five fixed steps of an update (backup, download, install, restart, check) as a vertical timeline (StepTimeline with a StepTimelineView): every step is its own set-in well with ALL its lines from the start (wait, done or failed per line), an optional meter with done, total and unit, a time per step and one result line with room for two lines, so no size changes between states. The step that runs is a raised white key with an accent edge, done marks are green and the track between them fills, a failed step is red. Written by the server from the view; with script the element asks the page's own server for the same view as JSON every 2 seconds and changes classes and text only; without script the page refreshes every 3 seconds while it runs. The three states below are made up (Live = false) and do not ask.", typeof(StepTimeline), typeof(StepTimelineView), typeof(TimelineStep), typeof(TimelineLine), typeof(TimelineMeter))]
    private static IComponent StepTimelines()
    {
        // show
        static TimelineStep Step(string key, string state, string what, int seconds = 0, TimelineMeter? meter = null, params TimelineLine[] lines) => new(key, state, what, lines, seconds, meter);
        var ready = new StepTimelineView("ready", [
            Step("backup", "wait", "The database and version 2.2.0 are saved", 0, null, new("Database copied · 120 MB"), new("Version 2.2.0 stays for 7 days")),
            Step("download", "wait", "The new image 2.3.0", 0, new(0, 72, "MB")),
            Step("install", "wait", "Finance 2.3.0 is set up", 0, null, new("Database brought up to date (3 steps)"), new("Container made new")),
            Step("restart", "wait", "Finance is out of reach for about 10 seconds", 0, null, new("Stopped"), new("Started")),
            Step("check", "wait", "Does the new version run right?", 0, null, new("Health check green"), new("Sign-in through JulOS works"), new("Version 2.3.0 reports in"))],
            "Ready · about 2 minutes, the old version stays as the way back");
        var running = new StepTimelineView("running", [
            Step("backup", "done", "The database and version 2.2.0 are saved", 14, null, new("Database copied · 120 MB", "done"), new("Version 2.2.0 stays for 7 days", "done")),
            Step("download", "running", "The new image 2.3.0", 22, new(30, 72, "MB")),
            Step("install", "wait", "Finance 2.3.0 is set up", 0, null, new("Database brought up to date (3 steps)"), new("Container made new")),
            Step("restart", "wait", "Finance is out of reach for about 10 seconds", 0, null, new("Stopped"), new("Started")),
            Step("check", "wait", "Does the new version run right?", 0, null, new("Health check green"), new("Sign-in through JulOS works"), new("Version 2.3.0 reports in"))],
            "Running · step 2 of 5 · Download");
        var failed = new StepTimelineView("failed", [
            Step("backup", "done", "The database and version 2.2.0 are saved", 14, null, new("Database copied · 120 MB", "done"), new("Version 2.2.0 stays for 7 days", "done")),
            Step("download", "done", "The new image 2.3.0", 40, new(72, 72, "MB")),
            Step("install", "done", "Finance 2.3.0 is set up", 31, null, new("Database brought up to date (3 steps)", "done"), new("Container made new", "done")),
            Step("restart", "done", "Finance is out of reach for about 10 seconds", 12, null, new("Stopped", "done"), new("Started", "done")),
            Step("check", "failed", "Does the new version run right?", 9, null, new("Health check not green", "failed"), new("Sign-in through JulOS works"), new("Version 2.3.0 reports in"))],
            "Put back · 2.2.0 runs again. A new try tonight.");
        return new El(Tag.Div,
            new Card("steptimeline.steps", new StepTimeline(ready, "/base/catalog") { Live = false }),
            new Card("steptimeline.steps", new StepTimeline(running, "/base/catalog") { Live = false }),
            new Card("steptimeline.steps", new StepTimeline(failed, "/base/catalog") { Live = false })).Class("stack");
        // in an app: the page writes new StepTimeline(view, "/updates/finance/state") and the app's own address answers  Results.Text(view.ToJson(), "application/json")  after it checked that the person may see this update; the view is made from what the agent or the Docker app reported
        // end
    }
}
