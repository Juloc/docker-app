using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// What the log pages share (the time of day of a line). The container's bodies are in <see cref="ContainerBodies"/>, the overview's and the stack's in <see cref="OverviewBodies"/>.
/// </summary>
public static class MachineBodies
{
    /// <summary>The time of day of a log line ("12:31:44"), cut from Docker's time stamp; a stamp that is not one shows nothing.</summary>
    public static string Clock(string stamp) => stamp.Length >= 19 && stamp[10] == 'T' ? stamp.Substring(11, 8) : "";
}
