using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Service;

namespace Base.Web;

/// <summary>
/// How a call came to claim its right to run (TOOL-03). <see cref="Read"/>: it only reads. <see cref="Approved"/>: the person approved THIS call with THESE values (the hub's signed statement names a fingerprint, see <see cref="ToolArgs"/>).
/// <see cref="Freed"/>: the person freed the tool; the app's own list decides, whatever a statement claims. <see cref="Chat"/>: the person said yes for this chat, for all routine tools of this app until the chat ends, at most 24 hours (decision 394); the hub's statement says which chat, for which app and until when, and the reader has checked that before the gate looks.
/// A caller that came with an access token claims nothing: the door gives it <see cref="Read"/> for a read and <see cref="Freed"/> for a write.
/// </summary>
internal enum ToolMode { Read, Approved, Freed, Chat }

/// <summary>
/// What the way in says about a call besides who the person is: the <see cref="ToolMode"/> and, for <see cref="ToolMode.Approved"/>, the fingerprint of the values that were approved (null otherwise), and the id of the client the hub names
/// (<see cref="ClientId"/>, <c>cli.id</c>, for the history only), and, for <see cref="ToolMode.Chat"/>, the chat (<see cref="Chat"/>, for the history) and the end of the chat's yes (<see cref="ChatEnds"/>; both checked by the reader), and the <c>jti</c> with the time the statement can no longer pass, which a write stores in its own transaction (<see cref="UsedStatementStore"/>). The hub's statement fills it (<see cref="HubStatement"/>); a token has none.
/// </summary>
internal readonly record struct ToolStatement(ToolMode Mode, string? Fingerprint = null, string? ClientId = null, string? Jti = null, DateTimeOffset? UsableUntil = null, bool Card = false, string? Chat = null, DateTimeOffset? ChatEnds = null);

/// <summary>The gate's answer: the call runs (and under which mode the history says so), or it is refused with a stable code and an English text.</summary>
internal readonly record struct GateOutcome(bool Run, string Mode, string Code = "", string Message = "")
{
    /// <summary>The refusal says what the tool would do, when the tool names a preview (<c>approval_needed</c>).</summary>
    public bool WantsPreview => Code is ToolGate.ApprovalNeeded;

    public static GateOutcome Allow(string mode) => new(true, mode);
    public static GateOutcome Refuse(string code, string message) => new(false, "", code, message);
}

/// <summary>
/// TOOL-03, the one decision before a tool runs through the tool door: from the caller, the tool (its operation, its danger, whether it goes out, whether it names an undo), the <see cref="ToolMode"/> the way in claims, the fingerprint of the approved values and of the arguments
/// really given, and what the app's list of freed tools says for this person. Pure: no database, no clock, so every cell of the table is a test. The table:
/// <code>
/// a read (danger none)                        runs, whatever the mode
/// a token that only reads                     never writes (read_only)
/// a critical tool                             never runs through the door (critical_tool)
/// mode Read on a write                        approval_needed
/// mode Approved, Routine                      runs when the caller is the hub's and approved and the fingerprints are equal, else approval_mismatch (approval_needed without a hub caller)
/// mode Approved, always asks                  approval_needed when the yes came from a card (via card, decision 612); else as Routine: the person's press on the card is the confirmation, no second factor is asked (the owner, 13 Dec 2026, decision 610)
/// mode Chat, Routine                          runs when the caller is the hub's (the chat's yes is the right; the person's list is not asked), else approval_needed
/// mode Chat, always asks                      approval_needed (with the preview): a chat's yes never covers such a tool, whatever stp says
/// mode Freed, Routine, list says free         runs
/// mode Freed, Routine, list says do_and_tell  runs when the tool names its undo, else approval_needed
/// anything else (not freed, always asks)      approval_needed
/// </code>
/// "Always asks" (<see cref="ToolEntry.AlwaysAsks"/>): a Dangerous tool, or one that goes out (<see cref="ServiceInfo.GoesOut"/>, decision 904), whatever its danger.
/// </summary>
internal static class ToolGate
{
    public const string ApprovalNeeded = "approval_needed", ApprovalMismatch = "approval_mismatch", ReadOnly = "read_only", CriticalTool = "critical_tool";

    public const string NeedsApproval = "This tool changes data. A change through the tool door needs the approval of the person for these exact values, or the person must have freed this tool in the app (Settings, AI tools), so nothing was done.";

    /// <summary>The same for a tool that nobody can free (dangerous, or it goes out): freeing is not offered as a way.</summary>
    public const string NeedsApprovalAlways = "This tool always asks: it runs only when the person approved these exact values, so nothing was done.";


    public static GateOutcome Decide(Caller caller, ToolEntry tool, ToolMode mode, string? approvedFingerprint, string? actualFingerprint, FreedMode? freed, bool card = false)
    {
        if (tool.IsRead) return GateOutcome.Allow("read");
        if (caller.ReadOnly) return GateOutcome.Refuse(ReadOnly, "This access token only reads: it cannot call a tool that changes anything.");
        if (tool.Danger == Danger.Critical) return GateOutcome.Refuse(CriticalTool, "This tool is critical: it never runs through the tool door. The person does it themself in the app.");
        switch (mode)
        {
            case ToolMode.Approved:
                if (caller.Via != Via.Hub || !caller.Approved || tool.Danger is not (Danger.Routine or Danger.Dangerous)) break;
                if (tool.AlwaysAsks && card) break;                          // decisions 612, 904: a press on a card in another app never approves such a tool; the hub's own sheet must show it (the danger mark the card's app sends is not trusted)
                return approvedFingerprint is not null && actualFingerprint is not null && Same(approvedFingerprint, actualFingerprint)
                    ? GateOutcome.Allow("approved")
                    : GateOutcome.Refuse(ApprovalMismatch, "The person approved other values than these. Nothing was done; ask again with the values that are to be approved.");
            case ToolMode.Chat:
                if (caller.Via == Via.Hub && tool.MayBeFreed) return GateOutcome.Allow("chat");           // the reader checked the chat, the app and the end; a tool that always asks is never covered
                break;
            case ToolMode.Freed:
                if (!tool.MayBeFreed) break;                                                         // a tool that always asks is never freed, whatever a list says (also a row from before it got the mark)
                if (freed == FreedMode.Free) return GateOutcome.Allow("freed");
                if (freed == FreedMode.DoAndTell && tool.UndoTool is not null) return GateOutcome.Allow("do_and_tell");
                break;
        }
        return GateOutcome.Refuse(ApprovalNeeded, tool.MayBeFreed ? NeedsApproval : NeedsApprovalAlways);
    }

    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
