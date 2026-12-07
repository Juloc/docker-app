using DockerApp.Stacks;

namespace DockerApp.Terminal;

/// <summary>One frame of a recording as it is written: its second, which way (<c>i</c> input, <c>o</c> output) and its bytes; an input frame keeps only its size (<c>Data</c> is null), see migration 007.</summary>
public sealed record TerminalFrame(DateTimeOffset At, char Dir, int Bytes, byte[]? Data);

/// <summary>A session as the recording shows it: who, where, when, how it ended, the sizes and whether the cap cut the output.</summary>
public sealed record TerminalRecord(Guid Id, string Container, string? Stack, string WhoKind, string WhoId, string? Chat, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, string? EndReason, int? ExitCode,
    long InputBytes, long OutputBytes, bool Truncated, DateTimeOffset ExpiresAt);

/// <summary>A session that is open now, as the page and the tools see it (nothing of its output).</summary>
public sealed record TerminalInfo(string Id, string Container, string? Stack, Actor Owner, DateTimeOffset Started, bool Ended, string? Reason, bool Resumed = false);

/// <summary>What a read of a session's output gives: the bytes from an offset (cut at the oldest part that is gone: <c>Lost</c>), the offset to ask next, and how it ended once it has.</summary>
public sealed record TerminalOutput(byte[] Bytes, long From, long Next, bool Lost, bool Ended, string? Reason, int? Exit);
