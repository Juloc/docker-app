using System.Text.RegularExpressions;
using DockerApp.Machine;

namespace DockerApp.Databases;

/// <summary>Whether an app still runs, as far as the machine look shows (a database is never removed under a running app).</summary>
public static class RemoveGuard
{
    /// <summary>The oldest look at the machine that still counts. The service refreshes the look right before it asks, so this only catches a refresh that did not happen.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(60);

    /// <summary>
    /// A container belongs to the app when it carries the app's id in the family's label, when its Compose project is named like the app, or when it is named exactly like a generation of the app
    /// (<c>app-todo-g1</c>, with Compose's own suffix: <c>app-todo-g1-1</c>, <c>app-todo-g1-web-api-1</c>; a service name may hold dashes and dots, so a name can also be read as another app's: refusing too often is the safe direction). The name <c>app-todo-x-g1</c> belongs to the app <c>todo-x</c>, not to <c>todo</c>. It runs when it is
    /// running, restarting or paused. The answer is "cannot tell", which refuses as well, whenever the last look failed (the stacks kept after a failed look are old), or there was none, or it is older than <see cref="MaxAge"/>:
    /// better a refusal than a database dropped under a running app.
    /// </summary>
    public static bool MayRemove(MachineView machine, string app, DateTimeOffset now, out string reason)
    {
        if (machine.Error is not null || machine.At is not { } at || now - at > MaxAge) { reason = "unknown"; return false; }
        var generation = new Regex("^app-" + Regex.Escape(app) + @"-g[0-9]+(-[0-9]+|-[a-z0-9_.-]+-[0-9]+)?$", RegexOptions.CultureInvariant);
        foreach (var c in machine.Stacks.SelectMany(s => s.Containers))
        {
            var mine = c.App == app || c.Stack == app || generation.IsMatch(c.Name.TrimStart('/'));
            if (mine && c.State is "running" or "restarting" or "paused") { reason = "running"; return false; }
        }
        reason = "";
        return true;
    }
}
