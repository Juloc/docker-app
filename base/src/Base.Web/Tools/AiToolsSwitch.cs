namespace Base.Web;

/// <summary>
/// The person's switch "The AI may use my tools in {app}" (TOOL-02, decision 557): the person setting <c>ai.tools</c>, <c>on</c> or <c>off</c>. Without a stored value the app's default counts (<see cref="BaseAppOptions.AiToolsOffByDefault"/>). The tool door asks it for
/// every call that came through a token or the hub, never for a browser page.
/// </summary>
public static class AiToolsSwitch
{
    public const string Key = "ai.tools", On = "on", Off = "off";

    /// <summary>Whether the tools are on for the stored word (<c>on</c> or <c>off</c>; null or anything else: none stored, the app's default).</summary>
    public static bool IsOn(string? word, bool offByDefault) => word switch { On => true, Off => false, _ => !offByDefault };
}
