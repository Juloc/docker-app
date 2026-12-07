using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;

namespace Base.Web;

/// <summary>
/// Writes what a write tool recorded, inside the transaction of the write (TOOL-06, decision 375): the changes with before and after, and the rows a delete archived. Called by the tool door after the service succeeded and after the history line of the call (whose
/// number the changes carry), before the commit; an exception rolls the whole call back, so a change is never made without its record and a delete never without its copy.
/// <list type="bullet">
/// <item>A side (before or after) is cleaned the way the answer of a tool is (<see cref="ToolAnswer.Filter"/>: anything shaped like a key, a token or a password becomes <c>[removed]</c>) and, above <see cref="AiChangeStore.MaxSideChars"/>, replaced by a note that says it was cut.</item>
/// <item>An archived row is stored exactly as the service gave it (a filtered row could not be restored). It is never cut: above <see cref="AiChangeStore.MaxRowChars"/>, or when the person's archive is full, the call fails and nothing is deleted. The change <c>delete</c> that goes with it shows the row filtered.</item>
/// <item>A tool that names a restore service must archive, and a tool that archives must name one: either way is a mistake of the app, found at its first test, and the call is refused and rolled back (a delete that cannot be restored is never done).</item>
/// <item>A tool that records nothing gets one plain row (kind <c>write</c>), so the page and the notice miss no write.</item>
/// </list>
/// </summary>
internal static class AiChangeWriter
{
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async ValueTask WriteAsync(SqlTx tx, TimeProvider clock, Caller caller, ToolEntry tool, long callLine, AiChangeJournal journal, Guid? made, CancellationToken ct)
    {
        if (tool.Restore is not null && journal.Archives.Count == 0)
            throw new InvalidOperationException($"The tool {tool.Name} names a restore service but archived nothing (call c.Archive before the delete): a delete through the tool door is never final.");
        if (tool.Restore is null && journal.Archives.Count > 0)
            throw new InvalidOperationException($"The tool {tool.Name} archived a row but names no restore service (ServiceInfo.Restore): nothing could put it back.");
        var now = clock.GetUtcNow();
        var entries = new List<AiChangeEntry>();
        foreach (var archived in journal.Archives)
        {
            if (archived.Json.Length > AiChangeStore.MaxRowChars) throw new InvalidOperationException($"The row {tool.Name} deletes is larger than {AiChangeStore.MaxRowChars} characters: it cannot be archived, so it is not deleted.");
            var archive = Ids.New();
            if (!await AiChangeStore.AddArchiveAsync(tx, caller.UserId, archive, now, tool.Name, archived.Entity, archived.Id, archived.Json, ct))
                throw new InvalidOperationException($"The archive holds {AiChangeStore.MaxArchive} rows of this person: {tool.Name} deletes nothing until some are restored or purged.");
            entries.Add(new AiChangeEntry("delete", archived.Entity, archived.Id, Side(JsonNode.Parse(archived.Json)), null, archive));
        }
        foreach (var change in journal.Changes)
            entries.Add(new AiChangeEntry(change.Kind, change.Entity, change.Id, Side(change.Before), Side(change.After), null));
        if (entries.Count == 0) entries.Add(new AiChangeEntry("write", tool.Name, made?.ToString("D") ?? "", null, null, null));
        await AiChangeStore.AddChangesAsync(tx, caller.UserId, callLine, now, tool.Name, entries, ct);
    }

    /// <summary>One side of a change as stored: JSON text without secrets, or a note that it was too large.</summary>
    internal static string? Side(JsonNode? node)
    {
        if (node is null) return null;
        var clean = ToolAnswer.Filter(node.DeepClone(), out _);
        var text = clean is null ? "null" : clean.ToJsonString(Plain);
        return text.Length <= AiChangeStore.MaxSideChars ? text : new JsonObject { ["_cut"] = true, ["chars"] = text.Length }.ToJsonString(Plain);
    }
}
