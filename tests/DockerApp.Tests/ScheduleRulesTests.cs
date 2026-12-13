using DockerApp.Schedules;

namespace DockerApp.Tests;

/// <summary>The rules of the schedules (decision 91), pure: when the next run is (also on the days the clocks change), what is late, what a person may type. No database.</summary>
public class ScheduleRulesTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static DateTimeOffset Utc(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0, TimeSpan.Zero);

    [Fact]
    public void A_daily_run_is_today_when_the_time_is_ahead_and_tomorrow_when_it_has_passed()
    {
        var w = new ScheduleWhen("daily", null, null, 3, 0);
        Assert.Equal(Utc(2026, 12, 10, 3), ScheduleRules.NextRun(w, TimeZoneInfo.Utc, Utc(2026, 12, 10, 1)));
        Assert.Equal(Utc(2026, 12, 11, 3), ScheduleRules.NextRun(w, TimeZoneInfo.Utc, Utc(2026, 12, 10, 3)));          // strictly after: the run that just began is not the next one
        Assert.Equal(Utc(2026, 12, 11, 3), ScheduleRules.NextRun(w, TimeZoneInfo.Utc, Utc(2026, 12, 10, 9)));
    }

    [Fact]
    public void The_time_is_the_clock_of_the_zone_not_of_utc()
    {
        var w = new ScheduleWhen("daily", null, null, 3, 0);
        Assert.Equal(Utc(2026, 12, 11, 2), ScheduleRules.NextRun(w, Berlin, Utc(2026, 12, 10, 12)));                    // winter: 03:00 is 02:00 UTC
        Assert.Equal(Utc(2026, 7, 11, 1), ScheduleRules.NextRun(w, Berlin, Utc(2026, 7, 10, 12)));                      // summer: 03:00 is 01:00 UTC
    }

    [Fact]
    public void A_weekly_run_is_on_its_weekday_and_a_monthly_run_on_its_day_with_a_short_month_on_the_last_day()
    {
        var sunday = new ScheduleWhen("weekly", 0, null, 3, 0);
        Assert.Equal(Utc(2026, 12, 13, 3), ScheduleRules.NextRun(sunday, TimeZoneInfo.Utc, Utc(2026, 12, 10, 12)));      // 10 Dec 2026 is a Thursday
        Assert.Equal(Utc(2026, 12, 20, 3), ScheduleRules.NextRun(sunday, TimeZoneInfo.Utc, Utc(2026, 12, 13, 3)));
        var first = new ScheduleWhen("monthly", null, 1, 5, 0);
        Assert.Equal(Utc(2027, 1, 1, 5), ScheduleRules.NextRun(first, TimeZoneInfo.Utc, Utc(2026, 12, 10, 12)));
        var last = new ScheduleWhen("monthly", null, 31, 5, 0);
        Assert.Equal(Utc(2027, 2, 28, 5), ScheduleRules.NextRun(last, TimeZoneInfo.Utc, Utc(2027, 2, 1)));              // February has no 31st
        Assert.Equal(Utc(2028, 2, 29, 5), ScheduleRules.NextRun(last, TimeZoneInfo.Utc, Utc(2028, 2, 1)));              // a leap year
    }

    [Fact]
    public void A_time_the_clocks_skip_runs_once_at_the_end_of_the_gap()
    {
        // Europe/Berlin, 29 March 2026: 02:00 goes to 03:00, so 02:30 does not exist
        var w = new ScheduleWhen("daily", null, null, 2, 30);
        var next = ScheduleRules.NextRun(w, Berlin, Utc(2026, 3, 28, 12));
        Assert.Equal(Utc(2026, 3, 29, 1), next);                                                                          // 03:00 summer time = 01:00 UTC
        Assert.Equal(Utc(2026, 3, 30, 0, 30), ScheduleRules.NextRun(w, Berlin, next));                                    // the day after it is 02:30 as always (00:30 UTC)
    }

    [Fact]
    public void A_time_in_the_middle_of_the_gap_runs_at_its_end_and_not_half_an_hour_later()
    {
        var w = new ScheduleWhen("daily", null, null, 2, 15);
        Assert.Equal(Utc(2026, 3, 29, 1), ScheduleRules.NextRun(w, Berlin, Utc(2026, 3, 28, 12)));                      // 03:00 summer time, not 03:15
    }

    [Fact]
    public void A_time_that_happens_twice_runs_at_the_first_one_and_not_again_in_the_second_pass()
    {
        // 25 October 2026: 03:00 goes back to 02:00, so 02:30 happens twice (00:30 UTC and 01:30 UTC)
        var w = new ScheduleWhen("daily", null, null, 2, 30);
        var first = ScheduleRules.NextRun(w, Berlin, Utc(2026, 10, 24, 12));
        Assert.Equal(Utc(2026, 10, 25, 0, 30), first);
        var after = ScheduleRules.NextRun(w, Berlin, first);
        Assert.Equal(Utc(2026, 10, 26, 1, 30), after);                                                                    // the next day (winter time), not the second 02:30
    }

    [Theory]
    [InlineData(-1, DueState.NotYet)]       // a minute ahead
    [InlineData(0, DueState.Run)]
    [InlineData(59, DueState.Run)]          // late by less than an hour: made up
    [InlineData(60, DueState.Run)]
    [InlineData(61, DueState.Missed)]       // later: skipped
    public void A_run_that_is_late_by_an_hour_or_less_is_made_up_and_a_later_one_is_skipped(int minutesLate, DueState expected) =>
        Assert.Equal(expected, ScheduleRules.Due(Utc(2026, 12, 10, 3), Utc(2026, 12, 10, 3).AddMinutes(minutesLate)));

    [Theory]
    [InlineData("03:00", true, 3, 0)]
    [InlineData("3:05", true, 3, 5)]
    [InlineData("23:59", true, 23, 59)]
    [InlineData("24:00", false, 0, 0)]
    [InlineData("03:60", false, 0, 0)]
    [InlineData("0300", false, 0, 0)]
    [InlineData("03:0", false, 0, 0)]
    [InlineData("-3:00", false, 0, 0)]
    [InlineData("", false, 0, 0)]
    [InlineData(null, false, 0, 0)]
    public void A_time_of_day_is_hours_and_two_digit_minutes_and_nothing_else(string? text, bool ok, int hour, int minute)
    {
        Assert.Equal(ok, ScheduleRules.TryParseTime(text, out var h, out var m));
        if (ok) Assert.Equal((hour, minute), (h, m));
    }

    [Fact]
    public void The_choices_must_fit_together_and_the_kinds_are_the_five_the_app_can_do()
    {
        Assert.True(ScheduleRules.ValidWhen(new("daily", null, null, 0, 0)));
        Assert.True(ScheduleRules.ValidWhen(new("weekly", 6, null, 23, 59)));
        Assert.True(ScheduleRules.ValidWhen(new("monthly", null, 31, 12, 0)));
        Assert.False(ScheduleRules.ValidWhen(new("weekly", null, null, 3, 0)));       // a weekday is needed
        Assert.False(ScheduleRules.ValidWhen(new("daily", 1, null, 3, 0)));           // and not where it does not belong
        Assert.False(ScheduleRules.ValidWhen(new("monthly", null, 32, 3, 0)));
        Assert.False(ScheduleRules.ValidWhen(new("yearly", null, null, 3, 0)));
        Assert.Equal(5, ScheduleRules.Kinds.Length);
        Assert.True(ScheduleRules.NeedsTarget(ScheduleRules.RestartStack));
        Assert.False(ScheduleRules.NeedsTarget(ScheduleRules.CleanupImages));
        Assert.True(ScheduleRules.ValidName("Sunday clean-up"));
        Assert.False(ScheduleRules.ValidName(" padded"));
        Assert.False(ScheduleRules.ValidName("two\nlines"));
        Assert.False(ScheduleRules.ValidName(new string('a', 51)));
    }
}
