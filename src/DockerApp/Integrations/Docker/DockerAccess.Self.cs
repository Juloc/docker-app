using DockerApp.Machine;

namespace DockerApp.Docker;

public sealed partial class DockerAccess
{
    /// <summary>
    /// The names and the project of the app's own container among the containers of a look (no call to Docker); null when they cannot be told. The pages use it to show the app's own stack apart from the core: it can be restarted, never stopped or taken down.
    /// // stopgap: the branch all-stacks has <c>OwnOf</c> with the same meaning; the chief keeps one of the two when merging (C-14).
    /// </summary>
    public IReadOnlySet<string>? SelfNames(MachineView view) =>
        Protection.OwnNames(view.Stacks.SelectMany(s => s.Containers.Select(c => (c.Id, c.Name, c.Stack))), _selfId.Value);
}
