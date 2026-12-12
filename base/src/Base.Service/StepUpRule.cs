using Base.Core;

namespace Base.Service;

/// <summary>
/// The rule of "confirm it is you" (AUTH-15) in one place: how long a proof stands, how much the clocks of the hub and the app may differ, and the error of a step that asks for a proof that is not there.
/// The accounts' logic and the service framework both read it, so the two cannot disagree.
/// </summary>
public static class StepUpRule
{
    /// <summary>So long a proof stands for the session it was given in.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>The clocks of the hub and the app may differ by this much (the same allowance as for the hub's tokens).</summary>
    public static readonly TimeSpan Skew = TimeSpan.FromMinutes(1);

    /// <summary>The code of the error of a step that needs a fresh proof; the page pipeline answers it by leading to the confirm page.</summary>
    public const string NeededCode = "stepup.needed";

    /// <summary>Where a step that needs a proof leads the person: the page of the base that asks for it (with <c>purpose</c> and <c>next</c> in the query).</summary>
    public const string ConfirmPath = "/confirm";

    /// <summary>The name of the field that carries the purpose in <see cref="Needed"/>.</summary>
    public const string PurposeField = "purpose";

    /// <summary>
    /// The hidden field of a form whose button is the confirmation of a step (decision 465, AUTH-15): it names the purpose of the step the form posts to. It counts only in a post of a page with the session's form token from the own origin
    /// (the header of a script is not enough), for a person's browser session, and only for a service that declares that same purpose.
    /// </summary>
    public const string ButtonField = "_confirms";

    public static bool IsFresh(DateTimeOffset? at, DateTimeOffset now) => at is { } t && t <= now + Skew && now - t <= Window;

    /// <summary>The refusal of a call whose service declares <see cref="ServiceInfo.StepUp"/> and whose session has no fresh proof. The purpose travels in a field so the confirm page can record what it was for.</summary>
    public static Error Needed(string purpose) =>
        new(ErrorKind.Forbidden, NeededCode, "Confirm it is you first.", new Dictionary<string, string> { [PurposeField] = purpose });
}
