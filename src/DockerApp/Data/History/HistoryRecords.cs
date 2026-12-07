namespace DockerApp.History;

/// <summary>What the page of the history asks: a filter (<c>all</c>, <c>actions</c>, <c>errors</c>), a stack (the tab of a stack), the cursor of the next rows and how many.</summary>
public sealed record HistoryIn(string? Filter = null, string? Stack = null, string? Cursor = null, int Limit = 50);

/// <summary>One line of the history and what the copy of it says: its size, and whether it can still be used to undo it.</summary>
public sealed record HistoryLine(long Id, DateTimeOffset At, string WhoKind, string WhoId, string? Chat, string Action, string? Stack, string? Target, string Result, Guid? CopyId, string? UndoState, long CopySize, bool CopyUsable, int Times = 1, Guid? TerminalId = null)
{
    /// <summary>Whether the button "Undo" is shown: the line named a copy of what was lost, nothing was restored yet and the copy is still there.</summary>
    public bool CanUndo => CopyId is not null && UndoState == "available" && CopyUsable;
}

/// <summary>A page of the history, the newest first, and the cursor of the page after it (null at the end).</summary>
public sealed record HistoryPageView(IReadOnlyList<HistoryLine> Lines, string? Next, string Filter, string? Stack);
