using System.Globalization;

namespace Base.Ui;

/// <summary>What a dragged block posts: its <see cref="Id"/>, the day it stands on now, and its start and end in minutes after that day's midnight (the end may be 1440, midnight).</summary>
public readonly record struct BlockTimes(string Id, DateOnly Day, int Start, int End);

/// <summary>
/// A block of a time grid that a mouse may move and stretch (decision 947): the address its form posts to and its id, plus hidden <see cref="Fields"/> of the app (a version). The post carries the session's token, <c>id</c>,
/// <c>day</c> (<c>2026-12-23</c>), <c>start</c> and <c>end</c> (<c>HH:MM</c>; read them with <see cref="TryRead"/>). The server decides: a redirect takes it (the page loads again, with the redirect's toast), a redirect with a
/// toast also refuses it (the block is where it was), and a page with a dialog card (a question about guests or a series) opens that card over the grid. Touch does not drag; nothing is kept in the browser.
/// </summary>
public sealed record BlockMove(string Action, string Id)
{
    public const string IdField = "id", DayField = "day", StartField = "start", EndField = "end";

    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>The posted id, day and times; false when one of them is missing or wrong, or the end is not after the start.</summary>
    public static bool TryRead(FormData form, out BlockTimes times)
    {
        times = default;
        var id = form.Get(IdField);
        if (id.Length == 0 || !DateOnly.TryParseExact(form.Get(DayField), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return false;
        if (Minutes(form.Get(StartField)) is not { } start || Minutes(form.Get(EndField)) is not { } end || end <= start) return false;
        times = new BlockTimes(id, day, start, end);
        return true;
    }

    private static int? Minutes(string? clock) =>
        clock is { Length: 5 } && clock[2] == ':' && int.TryParse(clock.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var h) && int.TryParse(clock.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m)
        && m < 60 && (h < 24 || (h == 24 && m == 0)) ? h * 60 + m : null;
}
