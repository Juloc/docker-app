using DockerApp.Machine;

namespace DockerApp.History;

/// <summary>What the history says of an action, pure: the filters and which results are failures. A result is the fixed word an action ended with (the words of <see cref="DockerApp.Actions.ActionPlan.Word"/> and of the copies); a detail written by a take-over is free text and counts as done.</summary>
public static class HistoryRules
{
    public static readonly string[] Filters = ["all", "actions", "errors"];

    /// <summary>The result of an action that is still running (its line is written before the work).</summary>
    public const string Running = "running";

    /// <summary>A line that says "running" for longer than this is one whose app stopped: it counts as a failure ("interrupted").</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(2);

    public static readonly string[] Failures =
    [
        "failed", "unhealthy", "protected", "not_found", "busy", "unreachable", "timeout", "cancelled", "refused", "bad_answer", "api_too_old", "self_unknown", "self_stop", "confirm_core", "confirm_down", "confirm_forget", "has_containers", "file_unreachable", "audit", "conflict",
        "in_use", "unsafe_compose", "not_confirmed", "db_exists", "db_not_configured", "not_running", "no_version", "install_busy", "container_running", "disk_full", "no_backup_dir", "copy_failed", "restore_failed", "exists", "expired", "no_tag", "interrupted", "other",
        "crashed", "oom", "restart_loop", "rolled_back", "rollback_failed", "guard_error", "stop_failed", "text_only", "needs_dump", "not_healthy", "julos_in_use", "no_request_folder", "failed_way_back",
    ];

    public static string ParseFilter(string? text) => text is "actions" or "errors" ? text : "all";

    /// <summary>The state of a line as a tag: <c>ok</c>, <c>danger</c> or <c>warn</c> (still running).</summary>
    public static string State(string result, DateTimeOffset at, DateTimeOffset now)
    {
        if (result == Running) return now - at > StaleAfter ? "danger" : "warn";
        return IsFailure(result) ? "danger" : "ok";
    }

    /// <summary>The word of the result as it is shown: a stale "running" is "interrupted".</summary>
    public static string Word(string result, DateTimeOffset at, DateTimeOffset now) =>
        result == Running ? (now - at > StaleAfter ? "interrupted" : Running) : result == "" ? "ok" : Failures.Contains(result) ? result : IsFailure(result) ? "failed" : "ok";

    /// <summary>A failure by its word, or a result the deploy wrote as <c>failed:code</c> (the code behind the colon is for the people who read the security history).</summary>
    public static bool IsFailure(string result) => Failures.Contains(result) || result.StartsWith("failed:", StringComparison.Ordinal);

    /// <summary>The words of an action's name that have a text; anything else is shown as the code itself.</summary>
    public static readonly string[] KnownActions =
    [
        "container.start", "container.stop", "container.restart", "container.remove", "stack.start", "stack.stop", "stack.restart", "stack.adopt", "volume.delete", "volume.restore", "volume.copy", "image.pull", "image.remove", "cleanup.run",
        "stack.update", "stack.pull", "stack.down", "stack.forget", "stack.rollback", "stack.env", "stack.exception_grant", "stack.exception_remove", "update.run", "update.copy", "update.version", "update.core_request", "updates.check",
        "terminal.open", "terminal.close", "event.crash", "event.oom", "event.unhealthy", "event.restart_loop", "app.install", "app.reinstall", "app.uninstall", "install.step.catalog", "install.step.database", "install.step.stack", "install.step.check", "install.step.link", "install.step.start", "install.step.address", "install.step.stop", "install.step.forget",
        "app.take_over", "install.step.keep", "install.step.copy", "stack.take_over_up",
    ];

    public static bool HasText(string action) => KnownActions.Contains(action);
}
