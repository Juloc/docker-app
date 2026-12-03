namespace Base.Web;

/// <summary>
/// The limits of the tool door (<c>POST /api/mcp/v1</c>, TOOL-02, TOOL-05); every one has a default that suits an app, and <see cref="BaseAppOptions.Tools"/> sets them. A value out of range stops the start.
/// </summary>
/// <param name="CallsPerMinute">How many requests one token may make in a minute (every request counts, a call or a list): the one after that is answered 429 with the seconds to wait.</param>
/// <param name="MaxAnswerChars">The longest text of an answer to a call; a longer one is cut and says so, so a model is never handed a whole table.</param>
/// <param name="MaxBodyBytes">The largest request.</param>
/// <param name="ListPage">How many tools one page of <c>tools/list</c> holds (a cursor leads to the next).</param>
public sealed record ToolDoorOptions(int CallsPerMinute = 60, int MaxAnswerChars = 32_000, int MaxBodyBytes = 64 * 1024, int ListPage = 50)
{
    public void Check()
    {
        if (CallsPerMinute is < 1 or > 6000) throw new InvalidOperationException("ToolDoorOptions.CallsPerMinute is 1 to 6000.");
        if (MaxAnswerChars is < 200 or > 1_000_000) throw new InvalidOperationException("ToolDoorOptions.MaxAnswerChars is 200 to 1000000.");
        if (MaxBodyBytes is < 1024 or > 4 * 1024 * 1024) throw new InvalidOperationException("ToolDoorOptions.MaxBodyBytes is 1024 to 4194304.");
        if (ListPage is < 1 or > 500) throw new InvalidOperationException("ToolDoorOptions.ListPage is 1 to 500.");
    }
}
