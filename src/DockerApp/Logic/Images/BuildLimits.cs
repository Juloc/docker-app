namespace DockerApp.Images;

/// <summary>
/// The limits of a build on this machine (decision 208): one at a time, the classic builder's memory limit (a quarter of the machine, 512 MB to 2 GB, no swap), a quarter of the normal CPU weight, a time limit, and caps of the files a build may bring.
/// A test registers its own.
/// </summary>
public sealed record BuildLimits(TimeSpan Time, int CpuShares, long ContextBytes, int ContextFiles, int QueueLength)
{
    public const long MinMemory = 512L << 20, MaxMemory = 2L << 30;

    public static readonly BuildLimits Default = new(TimeSpan.FromMinutes(30), 256, 50L << 20, 2000, 10);

    public static long Memory(long machine) => Math.Clamp(machine / 4, MinMemory, MaxMemory);
}
