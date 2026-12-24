namespace DockerApp.Machine;

/// <summary>The automatic tags of a stack (owner's decision of 11 Dec 2026): Core is what the page knows as protected, App is what the family made, Foreign is the rest, Update is "a newer version is known".</summary>
public enum StackLabel { Core, App, Foreign, Update }

/// <summary>What a row can do. The order here is the order of the buttons and of the sheet.</summary>
public enum RowAct { Logs, Terminal, Restart, Stop, Start, Pause, Resume, Update, Pull, Forget, Down, Compose, Env, Versions, Exceptions, Adopt, TakeIn, Uninstall, UninstallData, Inspect }

/// <summary>How an action is offered: <see cref="Post"/> is a button that does it (the button is the confirmation), <see cref="Link"/> leads to a page, <see cref="Disabled"/> is shown, greyed, with a reason.</summary>
public enum ActMode { Post, Link, Disabled }

/// <summary>One action of a row. <paramref name="Reason"/> is a text key, only for a disabled one.</summary>
public sealed record ActionSlot(RowAct Act, ActMode Mode, string? Reason = null);

/// <summary>The numbers of the strip over the stacks list and of its chips.</summary>
public sealed record StackCounts(int All, int Running, int Partly, int Stopped, int Problems, int Updates, int Core, int App, int Foreign, int Containers);

/// <summary>A group of the list: its label (null for the one group of "no grouping") and its rows.</summary>
public sealed record StackGroup(StackLabel? Label, IReadOnlyList<StackLine> Lines);

/// <summary>
/// The rules of the stacks list as pure functions (tested): the tags of a stack, which stacks a chip shows, the counts of the strip, the grouping, and which actions a row offers (shown, disabled with a reason, or asked once). The app's own
/// stack and containers can be restarted but never stopped, taken down or paused; stopping a core stack and taking anything down go to the one question page; everything else is done by the button (base decisions 465, 466).
/// </summary>
public static class StackRules
{
    public static readonly string[] Chips = ["running", "problems", "update"];

    public static string? ParseChip(string? text) => text is "running" or "problems" or "update" ? text : null;

    public static StackLabel? ParseTag(string? text) => text switch { "core" => StackLabel.Core, "app" => StackLabel.App, "foreign" => StackLabel.Foreign, _ => null };

    public static string TagWord(StackLabel l) => l switch { StackLabel.Core => "core", StackLabel.App => "app", StackLabel.Foreign => "foreign", _ => "update" };

    /// <summary>The tag a stack groups under: exactly one of Core, App, Foreign.</summary>
    public static StackLabel Primary(StackLine l) => l.Kind == "core" || l.Protected ? StackLabel.Core : l.Kind == "family" ? StackLabel.App : StackLabel.Foreign;

    /// <summary>All tags of a stack: its one primary tag, and Update when a newer version is known.</summary>
    public static IReadOnlyList<StackLabel> LabelsOf(StackLine l) => l.Update is not null ? [Primary(l), StackLabel.Update] : [Primary(l)];

    /// <summary>Whether all containers run in order: this is the state "running" of the strip. Everything else needs a look.</summary>
    public static bool IsRunning(StackLine l) => l.Tag.Kind == "ok";

    public static bool IsStopped(StackLine l) => l.Running == 0;

    public static bool Matches(StackLine l, string? chip, StackLabel? tag) =>
        (chip switch { "running" => IsRunning(l), "problems" => !IsRunning(l), "update" => l.Update is not null, _ => true }) && (tag is null || Primary(l) == tag);

    public static StackCounts Count(IReadOnlyList<StackLine> all) => new(
        all.Count, all.Count(IsRunning), all.Count(l => !IsRunning(l) && !IsStopped(l)), all.Count(IsStopped), all.Count(l => !IsRunning(l)), all.Count(l => l.Update is not null),
        all.Count(l => Primary(l) == StackLabel.Core), all.Count(l => Primary(l) == StackLabel.App), all.Count(l => Primary(l) == StackLabel.Foreign), all.Sum(l => l.Total));

    /// <summary>The rows in groups: no grouping is one group by name; "tag" makes Core, App, Foreign (a group without rows is left out).</summary>
    public static IReadOnlyList<StackGroup> Group(IReadOnlyList<StackLine> lines, string? by)
    {
        var sorted = lines.OrderBy(l => l.Name, StringComparer.Ordinal).ToList();
        if (by != "tag") return [new(null, sorted)];
        return [.. new[] { StackLabel.Core, StackLabel.App, StackLabel.Foreign }.Select(t => new StackGroup(t, [.. sorted.Where(l => Primary(l) == t)])).Where(g => g.Lines.Count > 0)];
    }

    public static string? ParseGroup(string? text) => text == "tag" ? "tag" : null;

    // ------------------------------------------------------------------ the actions of a row

    private static bool Core(StackLine l) => l.Protected && !l.Own;

    /// <summary>The actions of a stack row in the order of the buttons and the sheet. A person who may not write gets the pages that only read.</summary>
    public static IReadOnlyList<ActionSlot> StackActions(StackLine l, bool canWrite)
    {
        List<ActionSlot> r = [new(RowAct.Logs, ActMode.Link)];
        if (l.Name == StackMath.Apps) return r;
        if (!canWrite) { r.Add(new(RowAct.Versions, ActMode.Link)); return r; }
        r.Add(new(RowAct.Restart, ActMode.Post));
        if (l.Running > 0) r.Add(l.Own ? new(RowAct.Stop, ActMode.Disabled, "sk.why.own") : new(RowAct.Stop, ActMode.Post));
        else r.Add(new(RowAct.Start, ActMode.Post));
        // (decisions 246, 248) a stack no update is rolled out for has no update key
        if (!l.Held) r.Add(l.Own ? new(RowAct.Update, ActMode.Disabled, "sk.why.own") : new(RowAct.Update, l.Update is not null ? ActMode.Post : ActMode.Link));
        r.Add(new(RowAct.Pull, ActMode.Post));
        if (l.Adopted) { r.Add(new(RowAct.Compose, ActMode.Link)); r.Add(new(RowAct.Env, ActMode.Link)); }
        else if (!Core(l) && !l.Own) r.Add(new(RowAct.Adopt, ActMode.Link));
        if (l.TakeIn) r.Add(new(RowAct.TakeIn, ActMode.Link));
        r.Add(new(RowAct.Versions, ActMode.Link));
        r.Add(new(RowAct.Exceptions, ActMode.Link));
        // the destructive ones come last, in the row's menu as on the stack's page (decision 199)
        r.Add(l.Own ? new(RowAct.Down, ActMode.Disabled, "sk.why.own") : new(RowAct.Down, ActMode.Post));
        // decision 175: a store stack can be uninstalled from its page too (what the tool uninstall_app does: its data stays); a system app is never offered
        if (l.Uninstallable) r.Add(new(RowAct.Uninstall, ActMode.Post));
        // the owner (16 Dec): the same with the data, after a question that names the volumes; only when the stack has named volumes
        if (l.Uninstallable && l.Foot is { Volumes: > 0 }) r.Add(new(RowAct.UninstallData, ActMode.Link));
        // "Vergessen" (service ForgetStack, the question page once): a kept stack that has no container left
        if (l.Adopted && l.Total == 0 && l.Kids is not { Count: > 0 } && !l.Own) r.Add(new(RowAct.Forget, ActMode.Post));
        return r;
    }

    /// <summary>The actions of a container row (of its stack's <paramref name="l"/>).</summary>
    public static IReadOnlyList<ActionSlot> KidActions(StackLine l, StackKid k, bool canWrite)
    {
        List<ActionSlot> r = [new(RowAct.Logs, ActMode.Link)];
        if (canWrite)
        {
            var running = k.Row.State == "running";
            var paused = k.Row.State == "paused";
            if (running) r.Add(new(RowAct.Terminal, ActMode.Link));
            if (running || paused) r.Add(new(RowAct.Restart, ActMode.Post));
            if (running || paused) r.Add(k.Own ? new(RowAct.Stop, ActMode.Disabled, "sk.why.own") : new(RowAct.Stop, ActMode.Post));
            else r.Add(new(RowAct.Start, ActMode.Post));
            if (running) r.Add(k.Own ? new(RowAct.Pause, ActMode.Disabled, "sk.why.own") : new(RowAct.Pause, ActMode.Post));
            else if (paused) r.Add(new(RowAct.Resume, ActMode.Post));
        }
        r.Add(new(RowAct.Inspect, ActMode.Link));
        return r;
    }

    /// <summary>The names of the containers a "Logs of all containers" link asks for (up to eight, the ones that run first).</summary>
    public static IReadOnlyList<string> LogNames(StackLine l) =>
        [.. (l.Kids ?? []).OrderBy(k => k.Row.Running ? 0 : 1).ThenBy(k => k.Row.Name, StringComparer.Ordinal).Take(8).Select(k => k.Row.Name)];

    /// <summary>The words of a stack's "3/3 ready": how many containers run of how many.</summary>
    public static string Ready(StackLine l) => l.Running.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + l.Total.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The thin bar under a CPU number: its width in twentieths (0 to 20), full at 25 per cent of the machine, at least one when there is any load.</summary>
    public static int Bar(double percent) => percent <= 0 ? 0 : Math.Clamp((int)Math.Round(percent / 25 * 20), 1, 20);
}
