namespace Base.Web;

/// <summary>
/// The limits of the tool door (<c>POST /api/mcp/v1</c>, TOOL-02, TOOL-05); every one has a default that suits an app, and <see cref="BaseAppOptions.Tools"/> sets them. A value out of range stops the start.
/// </summary>
/// <param name="CallsPerMinute">How many requests one token may make in a minute (every request counts, a call or a list): the one after that is answered 429 with the seconds to wait.</param>
/// <param name="MaxAnswerChars">The longest text of an answer to a call; a longer one is cut and says so, so a model is never handed a whole table.</param>
/// <param name="MaxBodyBytes">The largest request.</param>
/// <param name="MaxFileBytes">The largest file a tool takes as an argument (<see cref="Base.Service.ToolFile"/>) or answers with (<see cref="Base.Service.ToolFileAnswer"/>). An app with a tool that takes a file lets such a call (and only such a call) be this much larger than <see cref="MaxBodyBytes"/> (base 64 is a third bigger).</param>
/// <param name="ListPage">How many tools one page of <c>tools/list</c> holds (a cursor leads to the next).</param>
public sealed record ToolDoorOptions(int CallsPerMinute = 60, int MaxAnswerChars = 32_000, int MaxBodyBytes = 64 * 1024, int ListPage = 50, int MaxFileBytes = ToolDoorOptions.DefaultMaxFileBytes)
{
    public const int DefaultMaxFileBytes = 10 * 1024 * 1024;

    /// <summary>How large the request of a call of a file tool may be: the usual limit, the file in base 64 and some room for the JSON around it.</summary>
    public long MaxFileBodyBytes => MaxBodyBytes + (MaxFileBytes + 2L) / 3 * 4 + 8 * 1024;

    public void Check()
    {
        if (CallsPerMinute is < 1 or > 6000) throw new InvalidOperationException("ToolDoorOptions.CallsPerMinute is 1 to 6000.");
        if (MaxAnswerChars is < 200 or > 1_000_000) throw new InvalidOperationException("ToolDoorOptions.MaxAnswerChars is 200 to 1000000.");
        if (MaxBodyBytes is < 1024 or > 4 * 1024 * 1024) throw new InvalidOperationException("ToolDoorOptions.MaxBodyBytes is 1024 to 4194304.");
        if (MaxFileBytes is < 1024 or > 25 * 1024 * 1024) throw new InvalidOperationException("ToolDoorOptions.MaxFileBytes is 1024 to 26214400.");
        if (ListPage is < 1 or > 500) throw new InvalidOperationException("ToolDoorOptions.ListPage is 1 to 500.");
    }
}
