using System.Runtime;
using System.Runtime.InteropServices;

namespace Base.Core;

/// <summary>
/// Gives memory back to the system after a burst of work (0.4.7): one blocking, compacting collection in the mode <see cref="GCCollectionMode.Aggressive"/>,
/// which also decommits the regions the collector freed (a forced collection alone keeps them committed for the next allocations, and an idle app makes
/// none: measured on a probe, 22 MB of own memory before a sign-in, 90 MB after it and still 82 MB three minutes later), then asks glibc to return free pages.
/// Costs a few milliseconds; call it when work is done and the app is likely to go quiet, never in a loop.
/// </summary>
public static class Memory
{
    public static void GiveBack()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        if (OperatingSystem.IsLinux()) try { MallocTrim(0); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    [DllImport("libc", EntryPoint = "malloc_trim")] private static extern int MallocTrim(nint pad);
}
