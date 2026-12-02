using DockerApp.Machine;

namespace DockerApp.Databases;

/// <summary>Whether an app still runs, as far as the filter shows (a database is never removed under a running app).</summary>
public static class RemoveGuard
{
    /// <summary>
    /// A container belongs to the app when it carries the app's id in the family's label, when it is named like a generation of the app (<c>app-todo-g1</c>), or when its Compose project is named like the app. It runs when it is
    /// running, restarting or paused. If the last look at the machine failed and there is nothing known, the answer is "cannot tell", which refuses as well: better a refusal than a database dropped under a running app.
    /// </summary>
    public static bool MayRemove(MachineView machine, string app, out string reason)
    {
        if (machine.Error is not null && machine.Stacks.Count == 0) { reason = "unknown"; return false; }
        foreach (var c in machine.Stacks.SelectMany(s => s.Containers))
        {
            var mine = c.App == app || c.Stack == app || c.Name.StartsWith("app-" + app + "-g", StringComparison.Ordinal);
            if (mine && c.State is "running" or "restarting" or "paused") { reason = "running"; return false; }
        }
        reason = "";
        return true;
    }
}
