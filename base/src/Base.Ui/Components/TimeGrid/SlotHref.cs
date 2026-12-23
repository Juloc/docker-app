using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The address a tap on an empty time of a <see cref="DayRail"/> or <see cref="WeekGrid"/> opens as a dialog (decision 947), one per column. <c>{time}</c> in it becomes the start of the half hour that was tapped
/// (<c>14:30</c>), <c>{date}</c> the column's date (<c>2026-12-23</c>; needs <see cref="DayHead.Date"/>). Either one template for all columns, or a function of the column (0 is the first) that gives the template of that column.
/// Without script nothing opens: the page keeps its normal "new" button.
/// </summary>
public sealed class SlotHref
{
    private readonly Func<int, string> _of;

    public SlotHref(Func<int, string> ofColumn) => _of = ofColumn ?? throw new ArgumentNullException(nameof(ofColumn));

    public SlotHref(string template) : this(_ => template) => ArgumentException.ThrowIfNullOrEmpty(template);

    public static implicit operator SlotHref(string template) => new(template);

    internal string For(int column, DateOnly? date)
    {
        var address = _of(column);
        if (!address.Contains("{date}", StringComparison.Ordinal)) return address;
        return address.Replace("{date}", (date ?? throw new ArgumentException("{date} in a SlotHref needs the Date of each day.")).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
