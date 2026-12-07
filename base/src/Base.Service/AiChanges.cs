using System.Text.Json.Nodes;

namespace Base.Service;

/// <summary>
/// What a write tool changed, told to the base by the service itself (decision 375, TOOL-06): the kind of change (<c>create</c>, <c>update</c>, <c>delete</c> or a short word of the app), the thing (<see cref="Entity"/>, a short name such as <c>item</c>, and its <see cref="Id"/>),
/// and the thing as it was before and as it is after (null before a create, null after a delete). The base stores it inside the write's own transaction, beside the history line of the call; the person sees it on "what my AI did". Secrets are taken out of both sides as the
/// answer of a tool is cleaned, and a side that is too large is replaced by a note that says so.
/// </summary>
public sealed record AiChange(string Kind, string Entity, string Id, JsonNode? Before, JsonNode? After);

/// <summary>
/// A row a tool deleted, as the base keeps it in the archive (TOOL-06): what <see cref="Call{TIn}.Archive"/> stored, and the input of the restore service the delete tool names (<see cref="ServiceInfo.Restore"/>). <see cref="Json"/> is the row exactly as the delete
/// service gave it (never filtered, or the restore would put back a changed row). The restore service reads it, puts the row back for the caller (the person's own session, the same checks as any write of theirs) and answers with an error when it cannot (a row with that id
/// exists again, a parent is gone).
/// </summary>
public sealed record AiArchived(string Entity, string Id, string Json);

/// <summary>
/// What one call of a write tool recorded while it ran: the changes and the archived rows. Made by the tool door for ONE call and given to the service through <see cref="Call{TIn}.Changed"/> and <see cref="Call{TIn}.Archive"/>; a call of a page has none, so a page's own
/// writes are never recorded and never archived. The limits are checked when the service records, so a service that records too much fails at its first test.
/// </summary>
public sealed class AiChangeJournal
{
    /// <summary>How many changes and how many archived rows one call may record (a tool that changes more than this is too large for one call).</summary>
    public const int MaxEntries = 50;
    public const int MaxKind = 20, MaxEntity = 40, MaxId = 100;

    private readonly List<AiChange> _changes = [];
    private readonly List<AiArchived> _archives = [];

    public IReadOnlyList<AiChange> Changes => _changes;

    /// <summary>The archived rows, with the row itself.</summary>
    public IReadOnlyList<AiArchived> Archives => _archives;

    /// <summary>Records a change. Throws <see cref="ArgumentException"/> for a name that is empty or too long (a mistake of the service) and <see cref="InvalidOperationException"/> above <see cref="MaxEntries"/>.</summary>
    public void Changed(string kind, string entity, string id, JsonNode? before, JsonNode? after)
    {
        Check(kind, MaxKind, nameof(kind)); Check(entity, MaxEntity, nameof(entity)); Check(id, MaxId, nameof(id));
        if (_changes.Count + _archives.Count >= MaxEntries) throw new InvalidOperationException($"A tool call may record at most {MaxEntries} changes.");
        _changes.Add(new AiChange(kind, entity, id, before?.DeepClone(), after?.DeepClone()));
    }

    /// <summary>Records a deleted row for the archive; the change <c>delete</c> is made from it by the base.</summary>
    public void Archived(string entity, string id, JsonNode row)
    {
        Check(entity, MaxEntity, nameof(entity)); Check(id, MaxId, nameof(id));
        if (_changes.Count + _archives.Count >= MaxEntries) throw new InvalidOperationException($"A tool call may record at most {MaxEntries} changes.");
        _archives.Add(new AiArchived(entity, id, row.ToJsonString()));
    }

    private static void Check(string value, int max, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max) throw new ArgumentException($"The {name} of a recorded change is 1 to {max} characters.", name);
    }
}
