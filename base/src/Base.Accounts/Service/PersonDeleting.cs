using Base.Core;
using Base.Service;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>
/// One thing an app may ask the administrator when a person is deleted: <see cref="Key"/> is what the app gets back (<c>keep</c>, <c>delete</c>), <see cref="TextKey"/> the text key of the words on the choice, <see cref="IsDefault"/> the one that is set when nothing was chosen
/// (the first when none says so).
/// </summary>
public readonly record struct PersonDeleteChoice(string Key, string TextKey, bool IsDefault = false);

/// <summary>
/// What an app does when a person is deleted (decision 548, Files decision 66): an app that holds a person's data in tables of its own (mail, receipts) asks the administrator in the delete dialog what becomes of it, and acts after the delete committed.
/// Register it with <c>services.AddSingleton&lt;IPersonDeleting, MyHook&gt;()</c>. <see cref="Choices"/> are two to four options for this person (a hook with none for a person is neither asked nor called); the dialog shows each hook's choices as a group of tiles, in
/// the order the hooks were registered. A key the hook did not offer is refused before anything is deleted.
/// </summary>
public interface IPersonDeleting
{
    /// <summary>What the administrator may choose for this person: two to four options with distinct keys, or none.</summary>
    IReadOnlyList<PersonDeleteChoice> Choices(Guid personId);

    /// <summary>
    /// A veto (decision 588): called BEFORE the person is deleted, for every hook that is registered (also one with no choices), with the administrator who deletes, once the cheap refusals are past (not yourself, the person exists) and outside the lock that serialises
    /// changes of people, so a hook may call a change of a person itself. Returns null to let it go on, or the KEY OF A TEXT of the app that tells the administrator why not (for example a teacher who still has pupils): the delete is then refused with a conflict (409,
    /// code <c>person.delete_vetoed</c>) and nothing is deleted or changed. An exception refuses too (fail closed: the hook could not say yes), with the same code and no reason of the app. The default is no veto.
    /// <para>
    /// A veto is the app's answer at that moment, NOT a lock on its data: between the answer and the delete the app's own rows may change (a pupil is added to the teacher a moment after the hook said "no pupils"). An app whose rule must hold for ever also protects it
    /// where it keeps the data (a foreign key, a check when it writes).
    /// </para>
    /// </summary>
    ValueTask<string?> VetoAsync(Guid personId, Caller admin, CancellationToken ct) => ValueTask.FromResult<string?>(null);

    /// <summary>
    /// Called ONCE after the person's delete committed, with the key that was chosen. The person is gone, so this cannot be undone or rolled back: an exception is logged and does not undo the delete, and the hook must be able to run again for the same person.
    /// It is not called when the delete failed or was refused.
    /// </summary>
    Task OnDeletedAsync(Guid personId, string chosenKey, CancellationToken ct);
}

/// <summary>The hooks of an app asked about one person, and the choice made for each: one rule for the dialog and the service.</summary>
public static class PersonDeleteHooks
{
    /// <summary>The hooks that have choices for this person, in the order of their registration, each with its choices. A faulty list (not two to four options, an empty or doubled key) is a mistake of the app and stops the call.</summary>
    public static IReadOnlyList<(IPersonDeleting Hook, IReadOnlyList<PersonDeleteChoice> Choices)> Asked(IEnumerable<IPersonDeleting> hooks, Guid person)
    {
        var asked = new List<(IPersonDeleting, IReadOnlyList<PersonDeleteChoice>)>();
        foreach (var hook in hooks)
        {
            var choices = hook.Choices(person);
            if (choices.Count == 0) continue;
            if (choices.Count > 4 || choices.Any(c => c.Key.Length == 0 || c.TextKey.Length == 0) || choices.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() != choices.Count)
                throw new InvalidOperationException($"{hook.GetType().Name} offers {choices.Count} choices for a person: one to four, each with its own key and a text key.");
            asked.Add((hook, choices));
        }
        return asked;
    }

    /// <summary>The refusal of a delete that a hook vetoed (<see cref="IPersonDeleting.VetoAsync"/>): a conflict that names the app's reason text for the page.</summary>
    public const string VetoedCode = "person.delete_vetoed";

    /// <summary>
    /// Asks every hook, in the order of registration, whether the person may be deleted (decision 588): the first veto wins and is the error (409 <see cref="VetoedCode"/>, with the hook's text key); a hook that throws refuses too and the fault is logged
    /// (fail closed: the delete is the one thing that cannot be taken back). A cancelled request stays a cancelled request.
    /// </summary>
    public static async Task<Result> VetoAsync(IEnumerable<IPersonDeleting> hooks, Guid person, Caller admin, ILogger log, CancellationToken ct)
    {
        foreach (var hook in hooks)
        {
            string? reason;
            try { reason = await hook.VetoAsync(person, admin, ct); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "A hook of a person's deletion failed while it was asked for a veto ({Hook}); the person is not deleted.", hook.GetType().Name);
                return new Error(ErrorKind.Conflict, VetoedCode, "The deletion was refused because the app could not be asked.");
            }
            if (reason is null) continue;
            log.LogWarning("A hook vetoed the deletion of a person ({Hook}): {Reason}", hook.GetType().Name, reason);
            return new Error(ErrorKind.Conflict, VetoedCode, "The app refused to delete this person (" + reason + ").", TextKey: reason.Length > 0 ? reason : null);
        }
        return Result.Success;
    }

    /// <summary>The key that stands when nothing was chosen: the one marked as the default, else the first.</summary>
    public static string DefaultOf(IReadOnlyList<PersonDeleteChoice> choices) => (choices.FirstOrDefault(c => c.IsDefault) is { Key.Length: > 0 } d ? d : choices[0]).Key;

    /// <summary>The name of the field of the dialog that holds the choice of the <paramref name="index"/>th asked hook.</summary>
    public static string FieldOf(int index) => "choice" + index;

    /// <summary>
    /// The key chosen for each asked hook, or the error that refuses the whole call: <paramref name="chosen"/> holds one key per asked hook (empty or missing: the default); a key the hook did not offer, or more keys than hooks, is "invalid" (400)
    /// with the field of the choice named, and nothing is deleted.
    /// </summary>
    public static Result<string[]> Resolve(IReadOnlyList<(IPersonDeleting Hook, IReadOnlyList<PersonDeleteChoice> Choices)> asked, IReadOnlyList<string>? chosen)
    {
        if ((chosen?.Count ?? 0) > asked.Count) return Wrong(Math.Min(asked.Count, chosen!.Count - 1));
        var keys = new string[asked.Count];
        for (var i = 0; i < asked.Count; i++)
        {
            var key = chosen is not null && i < chosen.Count ? chosen[i] : "";
            if (key.Length == 0) key = DefaultOf(asked[i].Choices);
            else if (!asked[i].Choices.Any(c => string.Equals(c.Key, key, StringComparison.Ordinal))) return Wrong(i);
            keys[i] = key;
        }
        return keys;
    }

    private static Error Wrong(int index) => new(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { [FieldOf(index)] = Validator.NotValid });

    /// <summary>Tells each asked hook that the person is gone, once, with its key. A fault of a hook is logged and does not stop the others (the delete has committed and cannot be taken back).</summary>
    public static async Task NotifyAsync(IReadOnlyList<(IPersonDeleting Hook, IReadOnlyList<PersonDeleteChoice> Choices)> asked, string[] keys, Guid person, ILogger log, CancellationToken ct)
    {
        for (var i = 0; i < asked.Count; i++)
        {
            try { await asked[i].Hook.OnDeletedAsync(person, keys[i], ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "A hook of a deleted person failed ({Hook}); the person stays deleted.", asked[i].Hook.GetType().Name); }
        }
    }
}
