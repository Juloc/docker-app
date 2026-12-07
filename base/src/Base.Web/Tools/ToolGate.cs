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
/// What the way in says about a call besides who the person is: the <see cref="ToolMode"/> and, for <see cref="ToolMode.Approved"/>, the fingerprint of the values that were approved (null otherwise), and, for <see cref="ToolMode.Approved"/>, whether the hub says the approval used a fresh second factor (<see cref="StepUp"/>, the claim <c>stp</c>; false for every other mode), and the id of the client the hub names
/// (<see cref="ClientId"/>, <c>cli.id</c>, for the history only), and, for <see cref="ToolMode.Chat"/>, the chat (<see cref="Chat"/>, for the history) and the end of the chat's yes (<see cref="ChatEnds"/>; both checked by the reader), and the <c>jti</c> with the time the statement can no longer pass, which a write stores in its own transaction (<see cref="UsedStatementStore"/>). The hub's statement fills it (<see cref="HubStatement"/>); a token has none.
/// </summary>
internal readonly record struct ToolStatement(ToolMode Mode, string? Fingerprint = null, string? ClientId = null, string? Jti = null, DateTimeOffset? UsableUntil = null, bool StepUp = false, string? Chat = null, DateTimeOffset? ChatEnds = null);

/// <summary>The gate's answer: the call runs (and under which mode the history says so), or it is refused with a stable code and an English text.</summary>
internal readonly record struct GateOutcome(bool Run, string Mode, string Code = "", string Message = "")
{
    /// <summary>The refusal says what the tool would do, when the tool names a preview (<c>approval_needed</c>, and <c>step_up_needed</c> so the asking app can propose the call again as a dangerous one).</summary>
    public bool WantsPreview => Code is ToolGate.ApprovalNeeded or ToolGate.StepUpNeeded;

    public static GateOutcome Allow(string mode) => new(true, mode);
    public static GateOutcome Refuse(string code, string message) => new(false, "", code, message);
}

/// <summary>
/// TOOL-03, the one decision before a tool runs through the tool door: from the caller, the tool (its operation, its danger, whether it names an undo), the <see cref="ToolMode"/> the way in claims, the fingerprint of the approved values and of the arguments
/// really given, and what the app's list of freed tools says for this person. Pure: no database, no clock, so every cell of the table is a test. The table:
/// <code>
/// a read (danger none)                        runs, whatever the mode
/// a token that only reads                     never writes (read_only)
/// a critical tool                             never runs through the door (critical_tool)
/// mode Read on a write                        approval_needed
/// mode Approved, Routine                      runs when the caller is the hub's and approved and the fingerprints are equal, else approval_mismatch (approval_needed without a hub caller)
/// mode Approved, Dangerous                    as Routine, but first step_up_needed unless the statement says stp (a fresh second factor); the app enforces this, the hub is not trusted to know which tool is dangerous
/// mode Chat, Routine                          runs when the caller is the hub's (the chat's yes is the right; the person's list is not asked), else approval_needed
/// mode Chat, Dangerous                        approval_needed (with the preview): a chat's yes never covers a dangerous tool, whatever stp says
/// mode Freed, Routine, list says free         runs
/// mode Freed, Routine, list says do_and_tell  runs when the tool names its undo, else approval_needed
/// anything else (not freed, Dangerous freed)  approval_needed
/// </code>
/// </summary>
internal static class ToolGate
{
    public const string ApprovalNeeded = "approval_needed", ApprovalMismatch = "approval_mismatch", StepUpNeeded = "step_up_needed", ReadOnly = "read_only", CriticalTool = "critical_tool";

    public const string NeedsApproval = "This tool changes data. A change through the tool door needs the approval of the person for these exact values, or the person must have freed this tool in the app (Settings, AI tools), so nothing was done.";

    public const string NeedsStepUp = "This tool is dangerous: its approval needs a fresh second factor of the person. Nothing was done; ask again as a dangerous tool.";

    public static GateOutcome Decide(Caller caller, ToolEntry tool, ToolMode mode, string? approvedFingerprint, string? actualFingerprint, FreedMode? freed, bool stepUp = false)
    {
        if (tool.Op == Op.Read) return GateOutcome.Allow("read");
        if (caller.ReadOnly) return GateOutcome.Refuse(ReadOnly, "This access token only reads: it cannot call a tool that changes anything.");
        if (tool.Danger == Danger.Critical) return GateOutcome.Refuse(CriticalTool, "This tool is critical: it never runs through the tool door. The person does it themself in the app.");
        switch (mode)
        {
            case ToolMode.Approved:
                if (caller.Via != Via.Hub || !caller.Approved || tool.Danger is not (Danger.Routine or Danger.Dangerous)) break;
                if (tool.Danger == Danger.Dangerous && !stepUp) return GateOutcome.Refuse(StepUpNeeded, NeedsStepUp);           // before the fingerprints: the app, not the hub, knows which tool is dangerous
                return approvedFingerprint is not null && actualFingerprint is not null && Same(approvedFingerprint, actualFingerprint)
                    ? GateOutcome.Allow("approved")
                    : GateOutcome.Refuse(ApprovalMismatch, "The person approved other values than these. Nothing was done; ask again with the values that are to be approved.");
            case ToolMode.Chat:
                if (caller.Via == Via.Hub && tool.Danger == Danger.Routine) return GateOutcome.Allow("chat");           // the reader checked the chat, the app and the end; a dangerous tool always asks
                break;
            case ToolMode.Freed:
                if (tool.Danger != Danger.Routine) break;                                            // a dangerous tool is never freed, whatever a list says
                if (freed == FreedMode.Free) return GateOutcome.Allow("freed");
                if (freed == FreedMode.DoAndTell && tool.UndoTool is not null) return GateOutcome.Allow("do_and_tell");
                break;
        }
        return GateOutcome.Refuse(ApprovalNeeded, NeedsApproval);
    }

    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
