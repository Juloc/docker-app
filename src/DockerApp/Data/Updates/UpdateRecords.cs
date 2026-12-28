using DockerApp.Actions;
using DockerApp.Copies;

namespace DockerApp.Updates;

/// <summary>
/// One image of one stack that has something newer (slice 6, decision 74). <c>From</c> and <c>To</c> are what a person reads (a version, a tag, or the first characters of a fingerprint for a tag that moved); <c>NewRef</c> is the reference the Compose file gets
/// (it is never shown as a command and never typed by a person). <c>Source</c> is <c>catalog</c> (a family app by its fingerprint), <c>registry</c> (a newer tag) or <c>moved</c> (the same tag with a new fingerprint). <c>Change</c> is <c>patch</c>, <c>minor</c>,
/// <c>major</c>, <c>moved</c> or <c>change</c>. <c>Notes</c> are the catalog's text for a family app; <c>NotesUrl</c> the release page when it can be told.
/// </summary>
public sealed record UpdateCandidate(string Stack, string StackKind, string Service, string Image, string NewRef, string From, string To, string Source, string Change, string? Notes, string? NotesUrl, DateTimeOffset? MayRunFrom, bool Major, bool Rewritable, bool Core, bool AutoUpdate)
{
    /// <summary>The stack's kind for the page: <c>core</c> beats the table's kind.</summary>
    public string Kind => Core ? "core" : StackKind;

    /// <summary>The app of the catalog whose images move together: the candidates of one stack with the same app are written all or none (decision 219). Null: the image stands for itself.</summary>
    public string? App { get; init; }

    /// <summary>For a candidate a tool pinned by a fingerprint (decision 235): the reference the list offered, which is what a mark of a failed update names. Null for every other candidate.</summary>
    public string? Listed { get; init; }

    /// <summary>The running image of a <c>runs_other</c> row, else null.</summary>
    public string? Runs { get; init; }

    /// <summary>False for a row that only says why there is no update (nothing to write).</summary>
    public bool IsUpdate => NewRef.Length > 0;
}

/// <summary>A problem of the last check that a person should know of: an image whose registry could not be asked, with the fixed code.</summary>
public sealed record UpdateProblem(string Stack, string Image, string Code);

/// <summary>What the last check found: when it was made, the candidates, and the problems.</summary>
public sealed record UpdateScan(DateTimeOffset At, IReadOnlyList<UpdateCandidate> Candidates, IReadOnlyList<UpdateProblem> Problems, int Images)
{
    public static readonly UpdateScan Never = new(DateTimeOffset.MinValue, [], [], 0);
    public bool Made => At != DateTimeOffset.MinValue;

    /// <summary>The stacks no update is rolled out for, by name (decisions 246, 248): their candidates show this instead of being ready.</summary>
    public IReadOnlyDictionary<string, UpdateHold> Held { get; init; } = new Dictionary<string, UpdateHold>();

    /// <summary>Why no update may be offered for a stack: it is held, or a service of it runs another version than stored (then that service and what runs); null when it may.</summary>
    public UpdateHold? Blocked(string stack) =>
        Held.TryGetValue(stack, out var held) ? held
        : Others.FirstOrDefault(r => r.State == "runs_other" && r.Candidate.Stack == stack) is { } other ? new UpdateHold("runs_other", other.Candidate.Service + ": " + other.Candidate.Runs)
        : null;

    public bool Stopped(string stack) => Blocked(stack) is not null;

    /// <summary>Everything offered to the stack was skipped: no list says it has an update.</summary>
    public bool OnlySkipped(string stack) => Skipped.Any(c => c.Stack == stack) && Candidates.All(c => c.Stack != stack);

    /// <summary>The candidates a person skipped (decision 260): offered by nothing, counted nowhere, run by nothing, until a newer one appears or the person shows them again.</summary>
    public IReadOnlyList<UpdateCandidate> Skipped { get; init; } = [];

    /// <summary>Rows that are no update (decision 219): never counted, never part of "Update all", never run by the window.</summary>
    public IReadOnlyList<UpdateRow> Others { get; init; } = [];
}

/// <summary>An update a person skipped, as the table holds it (decision 260).</summary>
public sealed record UpdateSkip(string Stack, string Target, string Version);

/// <summary>An update that failed, as the table holds it.</summary>
public sealed record UpdateFailure(string Stack, string Target, string Result, DateTimeOffset FailedAt);

/// <summary>What a row of the page says: the state tag (<c>ready</c>, <c>waiting</c>, <c>major</c>, <c>manual</c>, <c>core</c>, <c>failed</c>, <c>held</c> when auto-update is off) and the code of a failure.</summary>
/// <summary>Why a stack gets no update: the fixed word (<c>side_file_missing</c>, <c>runs_unlike_stored</c>) and what it is about, by name.</summary>
public sealed record UpdateHold(string State, string Detail);

public sealed record UpdateRow(UpdateCandidate Candidate, string State, string? Code, CoreAsk? Core);

/// <summary>The state of a core update's request to the machine's core program: what was asked, and what the program said back (null: nothing yet).</summary>
public sealed record CoreAsk(DateTimeOffset AskedAt, string? State, DateTimeOffset? AnsweredAt);

/// <summary>One update done lately, for the list under the table: from the history.</summary>
public sealed record UpdateDone(DateTimeOffset At, string Stack, string? Target, string Result, string WhoKind);

/// <summary>What the page "Updates" shows: the last check, its rows with their states, what was done lately, the window and when it opens next, and whether JulOS is in use (for the core).</summary>
public sealed record UpdatesView(DateTimeOffset? CheckedAt, IReadOnlyList<UpdateRow> Rows, IReadOnlyList<UpdateProblem> Problems, IReadOnlyList<UpdateDone> Done, WindowSettings Window, DateTime? NextStart, TimeZoneInfo Zone, bool JulosKnown, bool JulosInUse, UpdateRunLink? Running)
{
    /// <summary>The run that goes, or one that ended within the last minute: the rows' keys say where it is.</summary>
    public UpdateRunView? Run { get; init; }

    /// <summary>What a person skipped (decision 260), for the block under the list.</summary>
    public IReadOnlyList<UpdateCandidate> Skipped { get; init; } = [];

    /// <summary>The picture of an app by the name of its stack, a path of this server; none: the sign.</summary>
    public IReadOnlyDictionary<string, string> Pictures { get; init; } = new Dictionary<string, string>();

    /// <summary>The catalog's sign of an app, by the name of its stack.</summary>
    public IReadOnlyDictionary<string, string> Symbols { get; init; } = new Dictionary<string, string>();


    public static readonly UpdatesView NotRead = new(null, [], [], [], WindowSettings.Off, null, TimeZoneInfo.Utc, false, true, null);
}

/// <summary>A run of updates that goes on now: where to look at it.</summary>
public sealed record UpdateRunLink(string Id, bool Window);

/// <summary>The stacks to update now: at most 50, each a stack name.</summary>
public sealed record UpdateNow(IReadOnlyList<string> Stacks);

/// <summary>The question before the run: each stack with what changes, its volumes and sizes, and the room for the copies.</summary>
public sealed record UpdateAskItem(string Stack, string Kind, IReadOnlyList<UpdateCandidate> Candidates, IReadOnlyList<string> Volumes, long Size, string? Refusal);

public sealed record UpdateAsk(IReadOnlyList<UpdateAskItem> Items, BackupSpace Space, int KeepDays, bool Stopped)
{
    public IReadOnlyList<UpdateAskItem> Allowed => [.. Items.Where(i => i.Refusal is null)];
    public long AllowedBytes => Allowed.Where(i => i.Size > 0).Sum(i => i.Size);
}

/// <summary>One stack of a run: how far it has come, the fixed code it ended with (null while it runs and when it worked), what changed, and its steps (copy, update, check, way back).</summary>
public sealed record UpdateItem(string Stack, string Label, StepState State, string? Code, IReadOnlyList<StepView> Steps);

/// <summary>A run as its page shows it (from memory).</summary>
public sealed record UpdateRunView(string Id, string Person, bool Window, IReadOnlyList<UpdateItem> Items, DateTimeOffset Started, DateTimeOffset? Finished)
{
    public bool Done => Finished is not null;
    public int Ended => Items.Count(i => i.State is StepState.Done or StepState.Failed);
    public int Worked => Items.Count(i => i.State == StepState.Done);
    public int Failed => Items.Count(i => i.State == StepState.Failed);
    public int Percent => Items.Count == 0 ? 100 : (int)Math.Clamp(100.0 * Ended / Items.Count, 0, 100);
}

/// <summary>The id of a run.</summary>
public sealed record RunId(string Id);

// ---- what the tools of an AI take and answer (decisions 235 and 236). No notes, no registry error, no free text: versions in the fixed form of <see cref="UpdateJudge.VersionForm"/>, states and steps as fixed words

/// <summary><c>update_apps</c>: the named apps, or all of them. Nothing else: there is no version to choose.</summary>
public sealed record UpdateAppsInput(IReadOnlyList<string>? Apps = null, bool? All = null);

/// <summary><c>update_unproven</c>: one app.</summary>
public sealed record UpdateUnprovenInput(string App);

/// <summary>What became of one app: <c>started</c>, or why not. <see cref="Unknown"/> says what could not be told, in fixed words.</summary>
public sealed record UpdateAppResult(string App, string Result, IReadOnlyList<string>? Unknown = null);

public sealed record UpdateAppsAnswer(string? Job, IReadOnlyList<UpdateAppResult> Apps);

public sealed record UpdateListRow(string App, string? Running, string? New, string State);

public sealed record UpdateListView(DateTimeOffset? CheckedAt, IReadOnlyList<UpdateListRow> Apps);

public sealed record UpdateStatusRow(string App, string State, string? Step, string? Result);

public sealed record UpdateStatusView(string? Job, bool Running, IReadOnlyList<UpdateStatusRow> Apps);

/// <summary>How far a search for updates is: the stacks looked at, of how many (0 of 0 at its start).</summary>
public sealed record SearchProgress(int Done, int Of);
