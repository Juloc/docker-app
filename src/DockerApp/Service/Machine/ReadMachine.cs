using Base.Core;
using Base.Service;

namespace DockerApp.Machine;

/// <summary>
/// What runs on this machine: every stack and container that is shown, with state, health and the image's fingerprint, and what the catalog says about it. Reads the last look from memory (a worker makes it);
/// nothing here opens a connection, writes anything or asks Docker. The records carry no environment, no mounts and no command line, so nothing secret can be in the answer.
/// </summary>
[Tool(Main = true)]
public sealed class ReadMachine(MachineSnapshot snapshot) : Service<None, MachineView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override ValueTask<Result<MachineView>> Run(Call<None> c) => ValueTask.FromResult<Result<MachineView>>(snapshot.Current);
}
