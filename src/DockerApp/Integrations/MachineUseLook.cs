using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Networks;
using DockerApp.Stacks;

namespace DockerApp;

/// <summary>
/// Looks on the machine for the volumes and networks a Compose file names (decision 209): the project label of each one that exists, the stacks whose containers use it, on a network who else is there and under which names, and what
/// the stack's own containers have already. Containers and networks are read at most once, so one object serves a list of projects. Read only.
/// </summary>
public sealed class MachineUseLook(DockerAccess docker)
{
    private IReadOnlyList<ContainerFacts>? _containers;
    private IReadOnlyList<NetworkFacts>? _networks;

    /// <summary>What exists of <paramref name="named"/>, seen from <paramref name="stack"/>; <paramref name="kept"/> are the stacks the app keeps (also one that is down has a name). Null when Docker cannot say.</summary>
    public async Task<MachineUse?> ReadAsync(string stack, NamedResources named, IEnumerable<string> kept, CancellationToken ct)
    {
        var volumes = new Dictionary<string, ResourceUse>(StringComparer.Ordinal);
        var networks = new Dictionary<string, ResourceUse>(StringComparer.Ordinal);
        var stacks = new HashSet<string>(kept, StringComparer.OrdinalIgnoreCase);
        var before = new Declared();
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
            if (await ContainersAsync(ct) is not { } all) return null;
            foreach (var net in _networks.Where(n => named.Networks.Contains(n.Name)))
            {
                var members = net.Members.Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
                var on = all.Where(c => members.Contains(c.Name) || c.Networks?.ContainsKey(net.Name) == true).ToList();
                // a member the app does not show (made by hand) has its container name
                var neighbors = on.Where(c => c.Stack != stack).Select(c => NeighborOf(c, net.Name))
                    .Concat(members.Where(m => all.All(c => c.Name != m)).Select(m => new Neighbor(null, Set([m]), Set([m])))).ToList();
                networks[net.Name] = new ResourceUse(net.Stack, on.Where(c => c.Stack is not null).Select(c => c.Stack!).ToHashSet(StringComparer.Ordinal), null, neighbors);
            }
        }
        foreach (var c in _containers ?? [])
        {
            if (c.Stack is null) continue;
            if (c.Stack != stack) { stacks.Add(c.Stack); continue; }
            foreach (var volume in c.VolumeNames ?? []) before.Volume(volume);
            if (c.Service is not { } service) continue;
            before.ContainerName(service, c.Name);
            foreach (var (net, words) in c.Networks ?? new Dictionary<string, IReadOnlyList<string>>())
            {
                before.Network(net);
                foreach (var word in words.Append(service)) before.Word(service, net, word);
            }
        }
        stacks.Remove(stack);
        return new MachineUse(volumes, networks, stacks) { Before = before };
    }

    private static HashSet<string> Set(IEnumerable<string> names) => new(names, StringComparer.OrdinalIgnoreCase);

    private static Neighbor NeighborOf(ContainerFacts c, string network)
    {
        var words = c.Networks?.GetValueOrDefault(network) ?? [];
        // its own names: all but the service name (many stacks share `app` or `db`) and Docker's short id; the container's name counts always
        var own = words.Where(w => !w.Equals(c.Service, StringComparison.OrdinalIgnoreCase) && !(w.Length >= 12 && c.FullId.StartsWith(w, StringComparison.OrdinalIgnoreCase))).Append(c.Name);
        return new Neighbor(c.Stack, Set(words.Append(c.Name).Concat(c.Service is null ? [] : [c.Service])), Set(own));
    }

    private async Task<IReadOnlyList<ContainerFacts>?> ContainersAsync(CancellationToken ct)
    {
        if (_containers is not null) return _containers;
        var read = await docker.ContainersAsync(ct);
        return read.Ok ? _containers = read.Value! : null;
    }
}
