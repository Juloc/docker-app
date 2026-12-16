using Base.Core;

namespace Base.Service;

/// <summary>
/// The rule of a critical step (AUTH-15) in one place: the error of a step that was not confirmed, and the field that confirms it. Since decision 762 (the owner, 15 December 2026) a critical step never asks the person to sign in again:
/// it asks "Really?" in a dialog on the same page, and the press of its button runs the step at once. The accounts' logic and the service framework both read this, so the two cannot disagree.
/// </summary>
public static class StepUpRule
{
    /// <summary>The code of the error of a step that was not confirmed by a press; the page pipeline answers it with the "Really?" step on the same page.</summary>
    public const string NeededCode = "stepup.needed";

    /// <summary>The name of the field that carries the purpose in <see cref="Needed"/>.</summary>
    public const string PurposeField = "purpose";

    /// <summary>
    /// The hidden field of a form whose button is the confirmation of a step (decision 465, AUTH-15): it names the purpose of the step the form posts to. It counts only in a post of a page with the session's form token from the own origin
    /// (the header of a script is not enough), for a person's browser session, and only for a service that declares that same purpose.
    /// </summary>
    public const string ButtonField = "_confirms";

    /// <summary>The refusal of a call whose service declares <see cref="ServiceInfo.StepUp"/> and that no press confirmed. The purpose travels in a field so the page can show what the "Really?" is for.</summary>
    public static Error Needed(string purpose) =>
        new(ErrorKind.Forbidden, NeededCode, "This step needs a confirmation first.", new Dictionary<string, string> { [PurposeField] = purpose });
}
