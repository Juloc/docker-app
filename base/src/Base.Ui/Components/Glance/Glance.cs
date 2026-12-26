using System.Globalization;

namespace Base.Ui;

/// <summary>An appointment as the glance parts show it (decision 852): the app gives data only. <see cref="Start"/> is when it starts (for picking the next one), <see cref="Time"/> the words the app shows for it (<c>15:00</c>), <see cref="Colour"/> one of the base's ten category colours.</summary>
public sealed record AgendaEvent(string Title, DateTimeOffset Start, string Time, string? Place = null, int Colour = 0);

/// <summary>A task as the Today card shows it (decision 852): its words, and whether it is done (a done one is not listed).</summary>
public sealed record TaskLine(string Text, bool Done = false);

/// <summary>The pure choices of the glance parts (decision 852); no markup, so they are tested alone.</summary>
public static class GlanceText
{
    public const int Colours = 10, TasksShown = 3, EventsShown = 2;

    /// <summary>The next appointment: the earliest one that has not started before <paramref name="now"/>; none when all are past.</summary>
    public static AgendaEvent? Next(IEnumerable<AgendaEvent> events, DateTimeOffset now) => events.Where(e => e.Start >= now).OrderBy(e => e.Start).FirstOrDefault();

    /// <summary>The second line of an appointment: <c>15:00 · Doctor's office</c>, or the time alone.</summary>
    public static string Detail(AgendaEvent e) => string.IsNullOrWhiteSpace(e.Place) ? e.Time : e.Time + " \u00b7 " + e.Place;

    /// <summary>The tasks still to do, in the given order.</summary>
    public static IReadOnlyList<TaskLine> Open(IEnumerable<TaskLine> tasks) => [.. tasks.Where(t => !t.Done)];

    /// <summary>How many of <paramref name="count"/> do not fit into <paramref name="shown"/> lines ("+1 more").</summary>
    public static int Rest(int count, int shown) => Math.Max(0, count - shown);

    /// <summary>The colour class of an appointment: <c>gl-c0</c> to <c>gl-c9</c>, any number maps into the ten.</summary>
    public static string ColourClass(int colour) => "gl-c" + (((colour % Colours) + Colours) % Colours).ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// What the phone's home shows at a glance (decision 852): the big time, the date and "Up next" with the next appointment (a bar in its colour, the title, the time and place). Data only: the app gives its appointments, the part picks the next one
/// (<see cref="GlanceText.Next"/>). The time keeps itself current (<c>b-clock</c>, in the person's zone, else the device's). Goes into <c>Launcher.Glance</c> (<c>DeskFrame.Glance</c>).
/// </summary>
public sealed class GlanceCard(IReadOnlyList<AgendaEvent> events) : IComponent
{
    public string? Zone { get; init; }

    public string? DeviceZone { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Launcher.css"); h.Use("c/Glance.css");
        h.Open(Tag.Div); h.Class("gl-glance"u8);
        Tray.WriteClock(ref h, new TrayData { Zone = Zone, DeviceZone = DeviceZone }, "gl-clock", longDate: true);
        if (GlanceText.Next(events, h.Context.Now) is { } next)
        {
            h.Open(Tag.Div); h.Class("gl-next"u8);
            h.Open(Tag.Span); h.Class("gl-cap"u8); h.T("glance.next"); h.Close(Tag.Span);
            WriteEvent(ref h, next);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    internal static void WriteEvent(ref Html h, AgendaEvent e)
    {
        h.Open(Tag.Div); h.Class("gl-ev"u8);
        h.Open(Tag.I); h.Class("gl-bar"u8); h.Class(GlanceText.ColourClass(e.Colour)); h.Close(Tag.I);
        h.Open(Tag.Div);
        h.Open(Tag.B); h.Text(e.Title); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("gl-sub"u8); h.Text(GlanceText.Detail(e)); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// A card of tasks for a widget tile (decision 852): the title, a chip with how many are open ("3 open") and the first three open ones, each with a round tick and its words, then "+n more". With none open it says so. Data only: the app gives
/// the tasks; the card is for display (the app's own page changes them). Written as the content of a <see cref="WidgetEntry"/> or of an app's <see cref="Widget"/>.
/// </summary>
public sealed class TasksCard(string title, IReadOnlyList<TaskLine> tasks) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/Glance.css");
        var open = GlanceText.Open(tasks);
        h.Open(Tag.Div); h.Class("gl-card"u8);
        h.Open(Tag.Div); h.Class("gl-head"u8);
        h.Open(Tag.B); h.Text(title); h.Close(Tag.B);
        if (open.Count > 0) { h.Open(Tag.Span); h.Class("badge"u8); h.Class("gl-chip"u8); h.T("glance.open", "n", open.Count.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        if (open.Count == 0)
        {
            h.Open(Tag.Div); h.Class("gl-done"u8); Tick(ref h, true); h.Open(Tag.Span); h.T("glance.done"); h.Close(Tag.Span); h.Close(Tag.Div);
        }
        else
        {
            h.Open(Tag.Ul); h.Class("gl-tasks"u8);
            foreach (var t in open.Take(GlanceText.TasksShown)) { h.Open(Tag.Li); Tick(ref h, false); h.Open(Tag.Span); h.Text(t.Text); h.Close(Tag.Span); h.Close(Tag.Li); }
            h.Close(Tag.Ul);
            More(ref h, GlanceText.Rest(open.Count, GlanceText.TasksShown));
        }
        h.Close(Tag.Div);
    }

    private static void Tick(ref Html h, bool on)
    {
        h.Open(Tag.Span); h.Class("gl-tick"u8); if (on) h.Class("on"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, Ic.Check); h.Close(Tag.Span);
    }

    internal static void More(ref Html h, int rest)
    {
        if (rest <= 0) return;
        h.Open(Tag.Span); h.Class("gl-more"u8); h.T("glance.more", "n", rest.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span);
    }
}

/// <summary>
/// A card of a day's appointments for a widget tile (decision 852): the day's number in the accent colour with its weekday, the first two appointments (a bar in each one's colour, the title, the time and place), then "+n more". Data only: the app gives
/// the day and its appointments in the order it wants them. Written as the content of a <see cref="WidgetEntry"/> or of an app's <see cref="Widget"/>.
/// </summary>
public sealed class AgendaCard(DateOnly day, IReadOnlyList<AgendaEvent> events) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/Glance.css");
        h.Open(Tag.Div); h.Class("gl-card"u8);
        h.Open(Tag.Div); h.Class("gl-day"u8);
        h.Open(Tag.B); h.Number(day.Day); h.Close(Tag.B);
        h.Open(Tag.Span); h.T("glance.day." + (((int)day.DayOfWeek + 6) % 7 + 1).ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span);
        h.Close(Tag.Div);
        foreach (var e in events.Take(GlanceText.EventsShown)) GlanceCard.WriteEvent(ref h, e);
        TasksCard.More(ref h, GlanceText.Rest(events.Count, GlanceText.EventsShown));
        h.Close(Tag.Div);
    }
}
