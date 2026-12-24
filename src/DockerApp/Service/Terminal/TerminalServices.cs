using System.Text;
using Base.Core;
using Base.Service;
using Base.Web.Settings;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Terminal;

// Slice 9 (decision 77): the terminal of a container. The five services that a browser's script and an AI both call (open, send, read, resize, close) are one class each and carry [ServiceEndpoint] for the script; the first, the second,
// the third and the last are tools too. Opening one is DANGEROUS (decision 179): a shell runs anything, so the person is asked for every terminal an AI opens (JulOS offers "only this time" and "for this chat"); the other three act only on a
// terminal the same client opened. What stays visible besides is the recording, the history and the message to the owner.
// Who an owner is: a person in the browser, or an AI (Actor.Of: the person's name and the client of the token). An AI reaches only the sessions its own client opened; a person in the browser may also watch and close an AI's.
// What an AI reads from a terminal has the secrets hidden (SecretMask); the person's page and recordings show what is there.

internal static class TerminalAnswers
{
    /// <summary>The error a code of the hub or of the engine becomes (every one has a text <c>err.&lt;code&gt;</c> in both languages, I18N-02).</summary>
    public static Error Of(string? code) => code switch
    {
        "protected" or "self_unknown" => Error.Forbidden("terminal_protected", "This container is protected: it has no terminal."),
        "not_running" => Error.Conflict("terminal_not_running", "This container does not run."),
        "not_found" => Error.NotFound(),
        "limit" => Error.Conflict("terminal_limit", "Too many terminals are open."),
        "audit" => Error.Conflict("terminal_audit", "The note of this terminal could not be written, so it did not open."),
        "ended" => Error.Conflict("terminal_ended", "This terminal has ended."),
        "too_long" => Error.Invalid("terminal_too_long", "That is too much to send at once."),
        _ => Error.Conflict("terminal_failed", "The terminal could not be opened."),
    };

    public static Error? CheckId(string? id) => TerminalRules.IsId(id) ? null : Error.NotFound();
}

/// <summary>The container to open a terminal in, by its name.</summary>
public sealed record TerminalTarget(string Name);

/// <summary>A session that is open: its id (for the other calls), the container, and whether it was open already (the same owner has one session for each container).</summary>
public sealed record TerminalOpened(string Id, string Container, bool Resumed);

/// <summary>A session by its id.</summary>
public sealed record TerminalRef(string Id);

/// <summary>Keys for a session. <c>Data</c> is the text to type: a line needs its <c>\r</c> at the end; a control key is its character (<c>\u0003</c> for Ctrl+C, <c>\u001b</c> for Escape).</summary>
public sealed record TerminalSendIn(string Id, string Data);

/// <summary>What to read: from which offset on (0 for the start), how many seconds to wait for something new (0 to 10), and the <c>Format</c>: <c>text</c> (a model: without the escape sequences, at most 32 KiB) or <c>raw</c> (the browser's script: the bytes as they are, base64).</summary>
public sealed record TerminalReadIn(string Id, long From = 0, int Wait = 0, string Format = "text");

/// <summary>What a read gives: the text (or, raw, the base64 bytes), the offset to ask next, whether the oldest part was already dropped, and whether and how the session ended.</summary>
public sealed record TerminalOutputView(string? Text, string? Data, long Next, bool Lost, bool Ended, string? Reason, int? Exit, int? Masked = null);

/// <summary>The size of the screen: rows (1 to 500) and columns (1 to 1000).</summary>
public sealed record TerminalSizeIn(string Id, int Rows, int Cols);

/// <summary>
/// Opens a terminal (a shell: bash, else sh) in one running container, or gives back the one the caller has there already. Refused for a protected container (the core, the app itself) and for one that does not run. The session is recorded; when
/// an AI opens it the history says so and the owner gets a message (decision 64). Answers the id the other terminal tools take.
/// </summary>
[Tool(Main = true)]
[ServiceEndpoint("POST", "/api/terminal/open")]
public sealed class OpenTerminal(TerminalHub hub, SettingsStore settings) : Service<TerminalTarget, TerminalOpened>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(TerminalTarget input) => EngineNames.IsPlain(input.Name) ? null : Error.NotFound();

    protected override async ValueTask<Result<TerminalOpened>> Run(Call<TerminalTarget> c)
    {
        var limits = TerminalRules.Read(await settings.GetInstanceAsync(c.Ct));
        var (info, code) = await hub.OpenAsync(Actor.Of(c.Caller), c.In.Name, limits, c.Ct);
        return info is null ? TerminalAnswers.Of(code) : new TerminalOpened(info.Id, info.Container, info.Resumed);
    }
}

/// <summary>Types into a terminal that the caller opened (at most 16 KiB at once). Answers nothing; read the screen with terminal_read.</summary>
[Tool(Main = true)]
[ServiceEndpoint("POST", "/api/terminal/{id}/input", MaxBody = 40 * 1024)]
public sealed class TerminalSend(TerminalHub hub) : Service<TerminalSendIn, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override Error? Validate(TerminalSendIn input) => TerminalAnswers.CheckId(input.Id) ?? (input.Data is null ? Error.Invalid("invalid", "Nothing to send.") : null);

    protected override async ValueTask<Result<None>> Run(Call<TerminalSendIn> c) =>
        await hub.SendAsync(c.In.Id, Actor.Of(c.Caller), c.In.Data, c.Ct) is { } code ? TerminalAnswers.Of(code) : default(None);
}

/// <summary>
/// Reads what a terminal wrote since an offset: as text without escape sequences (at most 32 KiB at a time; ask again with the offset it gives), optionally after waiting up to 10 seconds for something new. A terminal the caller did not open is
/// not found, except for a person in the browser (who may watch an AI's).
/// </summary>
[Tool(Main = true)]
[ServiceEndpoint("GET", "/api/terminal/{id}/output")]
public sealed class TerminalRead(TerminalHub hub, StackStore stacks) : Service<TerminalReadIn, TerminalOutputView>
{
    public const int TextMax = 32 * 1024;

    public override ServiceInfo Info => new(Op.Read, "docker.write") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(TerminalReadIn input) =>
        TerminalAnswers.CheckId(input.Id) ?? (input.From < 0 || input.Wait is < 0 or > 10 || input.Format is not ("text" or "raw") ? Error.Invalid("invalid", "That offset, wait or format is not valid.") : null);

    protected override async ValueTask<Result<TerminalOutputView>> Run(Call<TerminalReadIn> c)
    {
        if (c.In.Format == "raw" && c.Caller.Via != Via.Browser) return Error.Invalid("invalid", "The bytes as they are are for the browser; ask for text.");   // an AI reads text, which has its secrets hidden
        var read = await hub.ReadAsync(c.In.Id, Actor.Of(c.Caller), c.Caller.Via == Via.Browser, c.In.From, TimeSpan.FromSeconds(c.In.Wait), c.In.Format == "raw" ? int.MaxValue : TextMax, c.Ct);
        if (read is null) return Error.NotFound();
        if (c.In.Format == "raw") return new TerminalOutputView(null, Convert.ToBase64String(read.Bytes), read.Next, read.Lost, read.Ended, read.Reason, read.Exit);
        var text = TerminalRules.Plain(Encoding.UTF8.GetString(read.Bytes));
        if (c.Caller.Via == Via.Browser) return new TerminalOutputView(text, null, read.Next, read.Lost, read.Ended, read.Reason, read.Exit);
        var mask = await MaskSources.ForStackAsync(stacks, c.Sql, hub.StackOf(c.In.Id), c.Ct);       // an AI's read: the stack's secrets are hidden (decision 179)
        var shown = mask.Apply(text);
        return new TerminalOutputView(shown.Text, null, read.Next, read.Lost, read.Ended, read.Reason, read.Exit, shown.Count);
    }
}

/// <summary>Tells the terminal how big the screen is. Only the browser's screen has a size.</summary>
[NoTool("only the screen of the browser has a size")]
[ServiceEndpoint("POST", "/api/terminal/{id}/size")]
public sealed class ResizeTerminal(TerminalHub hub) : Service<TerminalSizeIn, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(TerminalSizeIn input) => TerminalAnswers.CheckId(input.Id) ?? (input.Rows is < 1 or > 500 || input.Cols is < 1 or > 1000 ? Error.Invalid("invalid", "That size is not valid.") : null);

    protected override async ValueTask<Result<None>> Run(Call<TerminalSizeIn> c) =>
        await hub.ResizeAsync(c.In.Id, Actor.Of(c.Caller), c.In.Rows, c.In.Cols, c.Ct) is { } code ? TerminalAnswers.Of(code) : default(None);
}

/// <summary>Closes a terminal and ends its shell. The caller's own, or (a person in the browser) any. The recording is kept for the days of the setting.</summary>
[Tool(Main = true)]
[ServiceEndpoint("POST", "/api/terminal/{id}/close")]
public sealed class CloseTerminal(TerminalHub hub) : Service<TerminalRef, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override Error? Validate(TerminalRef input) => TerminalAnswers.CheckId(input.Id);

    protected override async ValueTask<Result<None>> Run(Call<TerminalRef> c) =>
        await hub.CloseAsync(c.In.Id, Actor.Of(c.Caller), c.Caller.Via == Via.Browser, c.Ct) ? default(None) : Error.NotFound();
}

/// <summary>What the terminal page shows: whether the container may have a terminal (a code when not), the sessions open on it now (an AI's are told to the person), and the limits.</summary>
public sealed record TerminalPageView(string Name, string? Refusal, IReadOnlyList<TerminalInfo> Sessions);

/// <summary>The input of the terminal page: the container's name.</summary>
public sealed record TerminalPageIn(string Name);

/// <summary>Reads the terminal page: from the last look at the machine (no call to Docker) and from memory.</summary>
[NoTool("it only feeds the terminal page")]
public sealed class ReadTerminalPage(MachineSnapshot machine, DockerAccess docker, TerminalHub hub) : Service<TerminalPageIn, TerminalPageView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write");

    protected override Error? Validate(TerminalPageIn input) => EngineNames.IsPlain(input.Name) ? null : Error.NotFound();

    protected override ValueTask<Result<TerminalPageView>> Run(Call<TerminalPageIn> c)
    {
        var refusal = docker.TerminalRefusal(machine.Current, c.In.Name, c.Caller.Via == Via.Browser);
        return ValueTask.FromResult<Result<TerminalPageView>>(refusal == "not_found" ? Error.NotFound() : new TerminalPageView(c.In.Name, refusal, hub.Sessions(c.In.Name)));
    }
}

/// <summary>A recording for its page: the session's facts and its output as text (the first 256 KiB of what was kept, without the escape sequences) and the number of frames.</summary>
public sealed record RecordingView(TerminalRecord Record, string Text, bool Open, bool Cut);

/// <summary>Reads one recording. Docker is not asked. The output is what the screen showed; the input is not in it (only its size).</summary>
[NoTool("a recording is for the owner's eyes; a screen can hold what a program printed")]
public sealed class ReadRecording(TerminalStore store) : Service<TerminalRef, RecordingView>
{
    public const int ShownBytes = 256 * 1024;

    public override ServiceInfo Info => new(Op.Read, "docker.write");

    protected override Error? Validate(TerminalRef input) => TerminalAnswers.CheckId(input.Id);

    protected override async ValueTask<Result<RecordingView>> Run(Call<TerminalRef> c)
    {
        var id = Guid.ParseExact(c.In.Id, "N");
        if (await store.FindAsync(c.Sql, id, c.Ct) is not { } record) return Error.NotFound();
        var bytes = await store.OutputAsync(c.Sql, id, ShownBytes, c.Ct);
        return new RecordingView(record, TerminalRules.Plain(Encoding.UTF8.GetString(bytes)), record.EndedAt is null, record.Truncated || bytes.Length >= ShownBytes);
    }
}
