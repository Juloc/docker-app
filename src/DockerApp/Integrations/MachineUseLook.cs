using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Networks;
using DockerApp.Stacks;

namespace DockerApp;

/// <summary>
/// Looks on the machine for the volumes and networks a Compose file names (decision 209): the project label of each one that exists, the stacks whose containers use it and, for a network, the names other stacks answer to on it.
/// Containers and networks are read at most once, so one object serves a list of projects. Read only.
/// </summary>
public sealed class MachineUseLook(DockerAccess docker)
{
    private IReadOnlyList<ContainerFacts>? _containers;
    private IReadOnlyList<NetworkFacts>? _networks;

    /// <summary>What exists of <paramref name="named"/>, seen from <paramref name="stack"/>; null when Docker cannot say.</summary>
    public async Task<MachineUse?> ReadAsync(string stack, NamedResources named, CancellationToken ct)
    {
        var volumes = new Dictionary<string, ResourceUse>(StringComparer.Ordinal);
        var networks = new Dictionary<string, ResourceUse>(StringComparer.Ordinal);
        foreach (var name in named.Volumes.Where(EngineNames.IsPlain))
        {
            var one = await docker.InspectVolumeAsync(name, ct);
            if (one.Code == "not_found") continue;
            if (!one.Ok || await ContainersAsync(ct) is not { } all) return null;
            volumes[name] = new ResourceUse(one.Value!.Stack, all.Where(c => c.Stack is not null && c.VolumeNames?.Contains(name) == true).Select(c => c.Stack!).ToHashSet(StringComparer.Ordinal), one.Value.Mountpoint);
        }
        if (named.Networks.Count > 0)
        {
            if (_networks is null)
            {
                var read = await docker.NetworksAsync(ct);
                if (!read.Ok) return null;
                _networks = read.Value!;
            }
            foreach (var net in _networks.Where(n => named.Networks.Contains(n.Name)))
            {
                if (await ContainersAsync(ct) is not { } all) return null;
                var members = net.Members.Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
                var on = all.Where(c => members.Contains(c.Name) || c.NetworkNames?.Contains(net.Name) == true).ToList();
                var others = on.Where(c => c.Stack != stack).ToList();
                // a member the app does not show (made by hand) has its container name
                var names = others.SelectMany(c => new[] { c.Name, c.Service }.OfType<string>().Concat(c.Aliases ?? []))
                    .Concat(members.Where(m => all.All(c => c.Name != m))).ToHashSet(StringComparer.OrdinalIgnoreCase);
                networks[net.Name] = new ResourceUse(net.Stack, on.Where(c => c.Stack is not null).Select(c => c.Stack!).ToHashSet(StringComparer.Ordinal), null, names);
            }
        }
        return new MachineUse(volumes, networks);
    }

    private async Task<IReadOnlyList<ContainerFacts>?> ContainersAsync(CancellationToken ct)
    {
        if (_containers is not null) return _containers;
        var read = await docker.ContainersAsync(ct);
        return read.Ok ? _containers = read.Value! : null;
    }
}
