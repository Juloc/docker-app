// The learning scheduler, lifted from Kata so every app uses one copy (CODE-07). Pure logic: no clock, no storage.
namespace Base.Core;

public enum Rating { Again, Hard, Good, Easy }

/// <summary>The memory of one card. A new card has Reps 0 and no LastReviewed.</summary>
public sealed record CardState(
    double Stability,
    double Difficulty,
    DateTimeOffset Due,
    int Lapses,
    int Reps,
    DateTimeOffset? LastReviewed = null)
{
    public bool IsNew => Reps == 0;

    public static CardState New(DateTimeOffset due) => new(0, 5, due, 0, 0);
}

public sealed record SchedulingOptions(double DesiredRetention = 0.90, int AgainMinutes = 10, int HardMinutes = 30);

/// <summary>Port of the scheduler "kata-fsrs-1.0" of the old app: pure, no clock inside, the time of the review is passed in.</summary>
public static class Fsrs
{
    public const string Version = "kata-fsrs-1.0";

    /// <summary>The longest stability and interval: 100 years. Without a bound, ratings at zero elapsed time multiply the stability until the date is out of range.</summary>
    public const double MaxDays = 36500d;

    /// <summary>
    /// The estimated chance (0 to 1) that the answer of this card is still known at <paramref name="at"/>; 0 for a card never reviewed, 1 for a moment before its last review. The scheduler uses the same number, so an app that shows
    /// "how much is remembered" (the mean over its cards) needs no formula of its own.
    /// </summary>
    public static double Retrievability(CardState state, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.LastReviewed is not { } last) return 0d;
        return Math.Pow(0.9d, Math.Max(0d, (at - last).TotalDays) / Math.Max(0.1d, state.Stability));
    }

    public static CardState Review(CardState state, Rating rating, DateTimeOffset reviewedAt, SchedulingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        options ??= new SchedulingOptions();

        var currentStability = Math.Max(0.1d, state.Stability);
        var retrievability = Retrievability(state, reviewedAt);
        var difficultyDelta = rating switch
        {
            Rating.Again => 1.2d,
            Rating.Hard => 0.45d,
            Rating.Good => -0.15d,
            Rating.Easy => -0.65d,
            _ => throw new ArgumentOutOfRangeException(nameof(rating)),
        };
        var difficulty = Math.Clamp(state.Difficulty + difficultyDelta, 1d, 10d);

        var stability = state.Reps == 0
            ? InitialStability(rating)
            : NextStability(currentStability, difficulty, retrievability, rating);
        var retentionScale = Math.Log(Math.Clamp(options.DesiredRetention, 0.75d, 0.98d)) / Math.Log(0.9d);
        stability = Math.Min(MaxDays, stability);
        var intervalDays = Math.Clamp(stability * retentionScale, 0.01d, MaxDays);
        var due = rating switch
        {
            Rating.Again => reviewedAt.AddMinutes(options.AgainMinutes),
            Rating.Hard when intervalDays < 1d => reviewedAt.AddMinutes(options.HardMinutes),
            _ => reviewedAt.AddDays(intervalDays),
        };

        return new CardState(
            Math.Round(stability, 6),
            Math.Round(difficulty, 6),
            due,
            state.Lapses + (rating == Rating.Again && state.Reps > 0 && !IsRelearning(state, options) ? 1 : 0),
            state.Reps + 1,
            reviewedAt);
    }

    /// <summary>
    /// True when the card is in its short relearning loop: its last review gave it the "Again" interval (due again within <see cref="SchedulingOptions.AgainMinutes"/>). Another wrong answer in that loop
    /// is the same forgetting, not a new lapse, so seven wrong answers in one evening are one lapse.
    /// </summary>
    private static bool IsRelearning(CardState state, SchedulingOptions options) =>
        state.LastReviewed is { } last && state.Due - last <= TimeSpan.FromMinutes(options.AgainMinutes);

    private static double InitialStability(Rating rating) => rating switch
    {
        Rating.Again => 0.12d,
        Rating.Hard => 0.6d,
        Rating.Good => 2.4d,
        Rating.Easy => 5.8d,
        _ => throw new ArgumentOutOfRangeException(nameof(rating)),
    };

    private static double NextStability(double stability, double difficulty, double retrievability, Rating rating)
    {
        var forgetting = 1d - Math.Clamp(retrievability, 0d, 1d);
        var difficultyFactor = 1d + ((10d - difficulty) / 18d);
        return rating switch
        {
            Rating.Again => Math.Max(0.12d, stability * (0.28d + forgetting * 0.12d)),
            Rating.Hard => Math.Max(0.3d, stability * (1.12d + forgetting * 0.35d)),
            Rating.Good => Math.Max(0.8d, stability * (1.75d + forgetting * 1.8d) * difficultyFactor),
            Rating.Easy => Math.Max(1.5d, stability * (2.45d + forgetting * 2.4d) * difficultyFactor),
            _ => throw new ArgumentOutOfRangeException(nameof(rating)),
        };
    }
}
