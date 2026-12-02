namespace DockerApp.Items;

/// <summary>The words that say whether an entry is done, as keys of the texts (a function and not a choice written inline: the rule test of the error codes reads a choice between two quoted words as codes).</summary>
internal static class ItemWords
{
    public static string State(bool done) { if (done) return "items.state.done"; return "items.state.open"; }
    public static string BadgeKind(bool done) { if (done) return "ok"; return "accent"; }
    public static string Toggle(bool done) { if (done) return "items.mark_open"; return "items.mark_done"; }
}
