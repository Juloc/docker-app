using System.Text.Json;
using DockerApp.Machine;
using DockerApp.Networks;

namespace DockerApp.Docker;

// Networks (decision 87): the list with one look at each, a new bridge network, a removal. Names are plain names and escaped like every other call; the answers are read by EngineParse field by field.
public sealed partial class DockerEngine
{
    /// <summary>One network by its id: with the containers on it (the list does not carry them).</summary>
    public Task<EngineReply<NetworkFacts>> InspectNetworkAsync(string id, CancellationToken ct) =>
        EngineParse.ContainerId().IsMatch(id) ? GetAsync("/networks/" + id, "", ReadLimit, EngineParse.Network, ct) : Task.FromResult(EngineReply<NetworkFacts>.Failed("bad_value"));

    /// <summary>The ids of every network of the machine.</summary>
    public Task<EngineReply<IReadOnlyList<string>>> ListNetworkIdsAsync(CancellationToken ct) =>
        GetAsync<IReadOnlyList<string>>("/networks", "", ReadLimit, j => j.ValueKind == JsonValueKind.Array ? EngineParse.NetworkIds(j) : null, ct);

    /// <summary>Makes a network of the bridge driver; <paramref name="isInternal"/> gives it no way out. Docker says 409 for a name that is taken (<c>name_taken</c>).</summary>
    public async Task<EngineReply<bool>> CreateNetworkAsync(string name, bool isInternal, CancellationToken ct)
    {
        if (!EngineNames.IsPlain(name)) return EngineReply<bool>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Post, "/networks/create", "", WriteLimit, 64 * 1024, ct, json: JsonSerializer.Serialize(new { Name = name, Driver = "bridge", Internal = isInternal, CheckDuplicate = true }));
        if (raw.Code != "ok") return EngineReply<bool>.Failed(raw.Code);
        return raw.Status switch { 200 or 201 => EngineReply<bool>.Done(true), 409 => EngineReply<bool>.Failed("name_taken"), _ => EngineReply<bool>.Failed("refused") };
    }

    /// <summary>Removes a network by its id. Docker says <c>conflict</c> for one a container is on.</summary>
    public Task<EngineReply<bool>> RemoveNetworkAsync(string id, CancellationToken ct) =>
        EngineParse.ContainerId().IsMatch(id) ? DeleteAsync("/networks/" + id, "", ct) : Task.FromResult(EngineReply<bool>.Failed("bad_value"));
}
