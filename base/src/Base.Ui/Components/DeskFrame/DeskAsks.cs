namespace Base.Ui;

/// <summary>The words a window's program may be given (decision 966, <see cref="DeskFrame.Asks"/>): the microphone, reading the clipboard, sound without a press, and the keys a browser keeps for itself. Anything else is left out, here and again in the browser (DeskOpenFilter.js).</summary>
public static class DeskAsks
{
    public const string Microphone = "microphone", ClipboardRead = "clipboard-read", Autoplay = "autoplay";

    /// <summary>All keys, also Ctrl+W, Alt+Tab, the Windows key and Esc, may go to the program while it is in front and in full screen (a remote computer), when it says that it wants them (<c>baseDesk.keys</c>, decision 967). Not a right of the frame: the desk holds the keys for it, and only then.</summary>
    public const string Keys = "keys";

    private static readonly string[] Known = [Microphone, ClipboardRead, Autoplay, Keys];

    internal static IReadOnlyList<string> Clean(string? words) => [.. (words ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(Known.Contains).Distinct(StringComparer.Ordinal)];
}
