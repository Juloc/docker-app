namespace Base.Ui;

/// <summary>
/// The words for "in 2 days" from a span: the text key and the number to put in it. A pure helper (lifted from Kata). The keys are <c>learncard.in_*</c>; the
/// singular has its own key (<c>_one</c>), because "1 Tage" is wrong.
/// </summary>
public static class IntervalText
{
    public static (string Key, int N) Of(TimeSpan span)
    {
        var minutes = span.TotalMinutes;
        if (minutes < 1) return ("learncard.in_soon", 0);
        if (minutes < 60) return Pick("minutes", (int)Math.Round(minutes));
        var hours = (int)Math.Round(span.TotalHours);
        if (hours < 24) return Pick("hours", hours);
        var days = (int)Math.Round(span.TotalDays);
        if (days < 30) return Pick("days", days);
        var months = (int)Math.Round(days / 30.4);
        if (months < 12) return Pick("months", Math.Max(1, months));
        return Pick("years", Math.Max(1, (int)Math.Round(days / 365.0)));
    }

    private static (string, int) Pick(string unit, int n) => ("learncard.in_" + unit + (n == 1 ? "_one" : ""), n);
}
