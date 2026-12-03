using Base.Accounts;
using Base.Core;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;

namespace Base.Web;

// The services behind the two pages of a person about the tool door (1.3, TOOL-03): "AI tools" (which write tools may run without asking) and "what my AI did" (the calls, and the undo of one). Every one is for the person's OWN rows only (the id of the person is the
// caller's, never an input, DATA-03) and for any signed-in person (Permissions.Session). None is a tool (TOOL-04: an AI never frees a tool for itself or undoes for itself). The catalogue of tools is asked at the call through the service provider, because the catalogue
// is built FROM the services and a service that took it in its constructor would wait for itself.

/// <summary>One write tool as the page of the person shows it: its name, how careful one must be with it, whether it names an undo and its state (<see cref="AiToolState"/>).</summary>
internal sealed record AiToolRow(string Name, Danger Danger, bool HasUndo, bool HasPreview, string State)
{
    /// <summary>Only a routine tool can be freed; a dangerous one always asks.</summary>
    public bool CanBeFreed => Danger == Danger.Routine;
}

/// <summary>The states of a write tool for a person.</summary>
internal static class AiToolState
{
    /// <summary>The default: an AI that calls it gets "approval needed" and the person approves each call.</summary>
    public const string Ask = "ask";
    /// <summary>The tool runs when an AI calls it.</summary>
    public const string Free = "free";
    /// <summary>The tool runs, the history says "an AI did this" and the person may undo it (only a tool that names its undo).</summary>
    public const string DoAndTell = "do_and_tell";
}

internal sealed record AiToolList(IReadOnlyList<AiToolRow> Tools);

/// <summary>What the person chose for one tool: its name and a mode, <c>free</c> or <c>do_and_tell</c> (to go back to "ask" is <see cref="UnfreeTool"/>).</summary>
internal sealed record FreeToolInput(string Tool, string Mode);

/// <summary>The write tools the person's role may use (never a read, a critical one, or the undo of another tool, which only ever runs after the person asked) and what the person decided for each. A read.</summary>
[NoTool("what an AI may do without asking is the person's own decision (TOOL-03)")]
internal sealed class ReadFreedTools(IServiceProvider services, Permissions permissions) : Service<None, AiToolList>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<AiToolList>> Run(Call<None> c)
    {
        var catalog = services.GetRequiredService<ToolCatalog>();
        var freed = (await c.Sql.QueryAsync(FreedToolStore.ListSql, FreedToolStore.ReadRow, c.Ct, c.UserId)).ToDictionary(f => f.Tool, StringComparer.Ordinal);
        var rows = new List<AiToolRow>();
        foreach (var t in catalog.Listed(permissions, c.Caller.Role))
        {
            var mode = freed.TryGetValue(t.Name, out var f) ? f.Mode : (FreedMode?)null;
            var state = t.Danger != Danger.Routine ? AiToolState.Ask
                : mode == FreedMode.Free ? AiToolState.Free
                : mode == FreedMode.DoAndTell && t.UndoTool is not null ? AiToolState.DoAndTell : AiToolState.Ask;
            rows.Add(new AiToolRow(t.Name, t.Danger, t.UndoTool is not null, t.Preview is not null, state));
        }
        return new AiToolList(rows);
    }
}

/// <summary>
/// Frees a write tool for the person, or changes how it is freed (TOOL-03). A step with a step-up whose proof is USED UP (AUTH-15): to let an AI act without asking is a decision that needs a fresh proof of who the person is, and the next one asks again. Only a routine
/// tool the person's role may use can be freed (a dangerous or critical one never, an unknown or a read one is "not found"); <c>do_and_tell</c> needs a tool that names its undo. The history gets <c>tool.free</c> with the tool and the mode.
/// </summary>
[NoTool("an AI never frees a tool for itself (TOOL-03, TOOL-04)")]
internal sealed class FreeTool(IServiceProvider services, Permissions permissions, AuditStore audit, TimeProvider clock) : Service<FreeToolInput, None>
{
    public const string Purpose = "tool.free";

    public override ServiceInfo Info => new(Op.Write, Permissions.Session) { StepUp = Purpose, SpendsProof = true };

    protected override Error? Validate(FreeToolInput input)
    {
        var v = new Validator();
        v.Text("tool", input.Tool, 64);
        if (FreedToolStore.Parse(input.Mode) is null) v.Fail("mode", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<FreeToolInput> c)
    {
        var tool = services.GetRequiredService<ToolCatalog>().Listed(permissions, c.Caller.Role).FirstOrDefault(t => t.Name == c.In.Tool);
        if (tool is null) return Error.NotFound("tool.unknown", "No such tool.");
        if (tool.Danger != Danger.Routine) return Error.Forbidden("tool.not_freeable", "A dangerous tool is never freed: it always asks.");
        var mode = FreedToolStore.Parse(c.In.Mode)!.Value;
        if (mode == FreedMode.DoAndTell && tool.UndoTool is null) return Error.Invalid("tool.no_undo", "This tool names no undo, so it cannot run in the mode \"do it, tell me, let me undo\".");
        await FreedToolStore.SetAsync(c.Tx, c.UserId, tool.Name, mode, clock.GetUtcNow(), c.Ct);
        await audit.AddAsync(c.Tx, c.Caller.Name, "tool.free", c.Client.Address, $"{tool.Name} ({FreedToolStore.Word(mode)})", c.Ct);
        return new None();
    }
}

/// <summary>Takes a tool back to "asks first" (TOOL-03). Asks for no proof: to make an AI ask again is never a risk. A tool that was not freed is no error.</summary>
[NoTool("an AI never takes a limit back for itself (TOOL-03, TOOL-04)")]
internal sealed class UnfreeTool(AuditStore audit) : Service<string, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override Error? Validate(string input)
    {
        var v = new Validator();
        v.Text("tool", input, 64);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<string> c)
    {
        if (await FreedToolStore.RemoveAsync(c.Tx, c.UserId, c.In, c.Ct)) await audit.AddAsync(c.Tx, c.Caller.Name, "tool.unfree", c.Client.Address, c.In, c.Ct);
        return new None();
    }
}

/// <summary>One call of an AI as the person sees it: the line of the history (its number), when, the client, the tool, the result, how it came to run and the id of what it made or changed; <see cref="CanUndo"/> says the undo button is offered, <see cref="Undone"/> that it was used.</summary>
internal sealed record ToolActivityRow(long Line, DateTimeOffset At, string Client, string Tool, string Result, string? Mode, Guid? Id, bool CanUndo, bool Undone);

internal sealed record ToolActivity(IReadOnlyList<ToolActivityRow> Rows);

/// <summary>The newest calls of the person's own AI (TOOL-05, from the history by the person's name, never another's) with the undo state of each. A read.</summary>
[NoTool("what an AI did is for the person to see (TOOL-05)")]
internal sealed class ReadToolActivity(IServiceProvider services) : Service<None, ToolActivity>
{
    /// <summary>How many of the person's newest calls that ran, and of those that did not, the page shows (the two kinds are asked for apart, so a flood of refused calls never hides a call that was done and its undo button).</summary>
    public const int Limit = 100, RefusedLimit = 50;

    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<ToolActivity>> Run(Call<None> c)
    {
        var catalog = services.GetRequiredService<ToolCatalog>();
        var lines = await c.Sql.QueryAsync(AuditStore.ToolActivitySql, AuditStore.Read, c.Ct, c.Caller.Name, Limit, RefusedLimit, Limit * 2);
        var undone = lines.Where(l => l.Event == AuditStore.ToolUndoEvent).Select(l => AuditStore.Details(l.Detail ?? "").GetValueOrDefault("of")).Where(o => o is not null).ToHashSet();
        var rows = new List<ToolActivityRow>();
        foreach (var l in lines.Where(l => l.Event is AuditStore.ToolCallEvent or AuditStore.ToolCallRefusedEvent))
        {
            var d = AuditStore.Details(l.Detail ?? "");
            var tool = d.GetValueOrDefault("tool") ?? "";
            var mode = d.GetValueOrDefault("mode");
            Guid? id = Guid.TryParse(d.GetValueOrDefault("id"), out var made) ? made : null;
            var isUndone = undone.Contains(l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var canUndo = mode == AiToolState.DoAndTell && d.GetValueOrDefault("result") == "ok" && id is not null && !isUndone && catalog.ByName.TryGetValue(tool, out var entry) && entry.UndoTool is not null;
            rows.Add(new ToolActivityRow(l.Id, l.At, d.GetValueOrDefault("client") ?? "", tool, d.GetValueOrDefault("result") ?? "", mode, id, canUndo, isUndone));
        }
        return new ToolActivity(rows);
    }
}

/// <summary>What <see cref="ClaimToolUndo"/> found: the tool that undoes the call and the id to undo.</summary>
internal sealed record ToolUndoClaim(string UndoTool, Guid Id);

/// <summary>
/// The first step of undoing a call of an AI from the page (TOOL-03): marks the person's OWN line as undone, before the undo runs, so a second press, or two at once, finds it claimed and does nothing (an undo must never run twice: it works from an id alone). The
/// line must be the person's, a <c>do_and_tell</c> call that went well, with an id and a tool that still names its undo; otherwise "not found" and nothing is marked. When the undo then fails, <see cref="ReleaseToolUndo"/> takes the mark back.
/// </summary>
[NoTool("an AI never undoes its own work (TOOL-03, TOOL-04)")]
internal sealed class ClaimToolUndo(IServiceProvider services, AuditStore audit) : Service<long, ToolUndoClaim>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<ToolUndoClaim>> Run(Call<long> c)
    {
        var claimed = await audit.ClaimUndoAsync(c.Tx, c.Caller.Name, c.In, c.Client.Address, c.Ct);
        if (claimed is not { } line) return Error.NotFound("tool.undo_unavailable", "This call cannot be undone (anymore).");
        if (!services.GetRequiredService<ToolCatalog>().ByName.TryGetValue(line.Tool, out var entry) || entry.UndoTool is null) return Error.NotFound("tool.undo_unavailable", "This call cannot be undone (anymore).");       // the mark is rolled back with the error
        return new ToolUndoClaim(entry.UndoTool, line.Id);
    }
}

/// <summary>Takes the mark of a claimed undo back when the undo itself failed, so the person may press again.</summary>
[NoTool("an AI never undoes its own work (TOOL-03, TOOL-04)")]
internal sealed class ReleaseToolUndo(AuditStore audit) : Service<long, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<long> c)
    {
        await audit.ReleaseUndoAsync(c.Tx, c.Caller.Name, c.In, c.Ct);
        return new None();
    }
}
