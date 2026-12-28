using Base.Ui;

namespace DockerApp;

/// <summary>One sign for one thing, on every page: a key, a menu entry and a button of the same act draw the same sign. Update and restart are the pair of the updates page.</summary>
public static class Signs
{
    public const string Start = "play", Stop = Ic.Stop, Restart = Ic.Restart, Update = Ic.Refresh, Logs = "book", Terminal = "terminal", Remove = Ic.Trash, Pause = "pause", Resume = "play", Pull = "download", Copy = "copy", CleanUp = "eraser";
}
