using DockerApp.Machine;
using DockerApp.Networks;

namespace DockerApp.Docker;

/// <summary>
/// The networks (decision 87): what is there and who is on it, a new one, and the removal of an unused one. The removal is refused for Docker's own (<c>predefined</c>), for one a container is on (<c>in_use</c>) and for one of a protected
/// project (<c>protected</c>), under the same one-write-at-a-time lock as start and stop.
/// </summary>
public sealed partial class DockerAccess
{
    /// <summary>Every network with its containers: the list, then one look at each (at most <see cref="MaxNetworks"/>). A network that goes away between the two is left out.</summary>
    public async Task<EngineReply<IReadOnlyList<NetworkFacts>>> NetworksAsync(CancellationToken ct)
    {
        var ids = await _engine.ListNetworkIdsAsync(ct);
        if (!ids.Ok) return ids.Carry<IReadOnlyList<NetworkFacts>>();
        var rows = new List<NetworkFacts>();
        foreach (var id in ids.Value!.Take(MaxNetworks))
        {
            var one = await _engine.InspectNetworkAsync(id, ct);
            if (!one.Ok) { if (LeftOut(one.Code)) continue; return one.Carry<IReadOnlyList<NetworkFacts>>(); }
            rows.Add(one.Value!);
        }
        return EngineReply<IReadOnlyList<NetworkFacts>>.Done([.. rows.OrderBy(n => n.Name, StringComparer.Ordinal)]);
    }

    public const int MaxNetworks = 200;

    /// <summary>Makes a network. <c>name_taken</c> when the name is taken, <c>predefined</c> for one of Docker's own names.</summary>
    public async Task<EngineReply<bool>> CreateNetworkAsync(string name, bool isInternal, CancellationToken ct)
    {
        if (!NetworkRules.ValidName(name)) return EngineReply<bool>.Failed(NetworkRules.IsPredefined(name) ? "predefined" : "bad_value");
        if (!await _write.WaitAsync(0, CancellationToken.None)) return EngineReply<bool>.Failed("busy");
        try { return await _engine.CreateNetworkAsync(name, isInternal, ct); }
        finally { _write.Release(); }
    }

    /// <summary>Removes a network that nothing is on. The checks are made against Docker's answer now, not against the last look.</summary>
    public async Task<EngineReply<bool>> RemoveNetworkAsync(string name, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name)) return EngineReply<bool>.Failed("bad_value");
        if (NetworkRules.IsPredefined(name)) return EngineReply<bool>.Failed("predefined");
        if (!await _write.WaitAsync(0, CancellationToken.None)) return EngineReply<bool>.Failed("busy");
        try
        {
            var all = await NetworksAsync(ct);
            if (!all.Ok) return all.Carry<bool>();
            if (all.Value!.FirstOrDefault(n => n.Name == name) is not { } network) return EngineReply<bool>.Failed("not_found");
            if (await OwnAsync(ct) is not { } own) return EngineReply<bool>.Failed("self_unknown");
            if (Protection.Covers(Protected, network.Name, network.Stack) || Protection.Covers(own, network.Name, network.Stack)) return EngineReply<bool>.Failed("protected");
            if (network.Members.Count > 0) return EngineReply<bool>.Failed("in_use");
            var reply = await _engine.RemoveNetworkAsync(network.Id, ct);
            return reply.Code == "conflict" ? EngineReply<bool>.Failed("in_use") : reply;
        }
        finally { _write.Release(); }
    }
}
