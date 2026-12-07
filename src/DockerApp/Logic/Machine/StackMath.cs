namespace DockerApp.Machine;

/// <summary>The few rules the pages use to find things in what runs (pure: no clock, no socket). What a stack or a container says of its state is in <see cref="Attention"/>.</summary>
public static class StackMath
{
    /// <summary>The name of the stack that holds what the family made itself (no Compose project).</summary>
    public const string Apps = "apps";

    /// <summary>The stack called <paramref name="name"/>, or null.</summary>
    public static StackView? Find(MachineView view, string name) => view.Stacks.FirstOrDefault(s => s.Name == name);

    /// <summary>The container called <paramref name="name"/> and the stack it is in, or null.</summary>
    public static (StackView Stack, ContainerRow Row)? FindContainer(MachineView view, string name)
    {
        foreach (var s in view.Stacks)
            foreach (var c in s.Containers)
                if (c.Name == name) return (s, c);
        return null;
    }

    /// <summary>The share of the machine's CPU a container takes (its load in per cent of one core over the machine's cores).</summary>
    public static double CpuShare(ContainerLoad load, HostLoad? host) => host is { Cpus: > 0 } h ? Math.Min(100, load.Cpu / h.Cpus) : Math.Min(100, load.Cpu);
}
