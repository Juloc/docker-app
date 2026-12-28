using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The live cells of the stacks list (base decision 446): the words of one cell, made ONLY here. The list writes them into its rows and the watcher (<see cref="DockerApp.CellWatcher"/>) publishes the same value, so the first paint and the update
/// are the same words by construction. <c>state</c> is the word of a stack's head, <c>status</c> the one badge of the list ("Läuft 2/2", "Problem", "Aus").
/// </summary>
public static class StackCells
{
    public static readonly string[] ListKeys = ["status", "cpu", "ram"];

    /// <summary>The id of a row in the live stream: what the list writes as <c>data-id</c>.</summary>
    public static string LiveId(StackLine s) => RowIds.Of(ListPanels.StackPath(s.Name)).ToString();

    // a cell with nothing to say stays empty (no dash), in the first paint and in the stream
    private static readonly LiveText Empty = new("");

    public static LiveText Cell(ref Html h, string key, StackLine s) => key switch
    {
        "state" => LiveText.Tag(ref h, s.Tag),
        "status" => Status(ref h, s),
        "cpu" => s.Running == 0 ? Empty : new(Fmt.Percent(ref h, s.Cpu)),
        "ram" => s.Running == 0 ? Empty : new(Fmt.Bytes(ref h, s.Mem)),
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "not a live column"),
    };

    private static LiveText Status(ref Html h, StackLine s)
    {
        if (StackRules.IsRunning(s)) return new(LiveText.Words(ref h, "stk.state.running") + " " + StackRules.Ready(s), "ok", "check-circle");
        if (StackRules.IsStopped(s)) return new(LiveText.Words(ref h, "stk.state.off"), "hidden", Ic.Minus);
        return new(LiveText.Words(ref h, "stk.state.problem"), s.Tag.Kind == "danger" ? "blocked" : "warn", "alert");
    }
}
