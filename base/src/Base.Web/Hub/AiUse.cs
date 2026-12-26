using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Base.Web;

/// <summary>
/// Whether this app has functions that use the AI at all (decision 1064), read from the compiled code instead of a switch an app could forget: true when an assembly of the app names one of the base's ways to ask the AI
/// (<see cref="HubAi"/>, <see cref="AskAi"/>, <see cref="AiOrders"/>). The assemblies are the app's own, its part assemblies and what they reference apart from the base and the platform. Looked at once, when first asked.
/// </summary>
internal sealed class AiUse(BaseAppOptions options)
{
    private static readonly string[] Ways = [nameof(HubAi), nameof(AskAi), nameof(AiOrders)];

    private bool? _uses;

    public bool Uses => _uses ??= In([options.Assembly, .. options.PartAssemblies]);

    internal static bool In(IEnumerable<Assembly> app)
    {
        var next = new Queue<Assembly>(app);
        var seen = next.Select(a => a.GetName().Name!).ToHashSet(StringComparer.Ordinal);
        while (next.TryDequeue(out var assembly))
        {
            if (Names(assembly)) return true;
            foreach (var name in assembly.GetReferencedAssemblies())
            {
                if (Foreign(name.Name!) || !seen.Add(name.Name!)) continue;
                try { next.Enqueue(Assembly.Load(name)); }
                catch (Exception e) when (e is IOException or BadImageFormatException) { /* a reference that is not shipped holds no code that runs */ }
            }
        }
        return false;
    }

    private static bool Foreign(string name) =>
        name is "netstandard" or "mscorlib" || name == "Base" || new[] { "Base.Accounts", "Base.Core", "Base.Data", "Base.Ocr", "Base.Paperless", "Base.Service", "Base.Ui", "Base.Web", "System", "Microsoft", "Npgsql" }
            .Any(p => name == p || name.StartsWith(p + ".", StringComparison.Ordinal));

    private static bool Names(Assembly assembly)
    {
        if (assembly.IsDynamic || assembly.Location.Length == 0) return false;
        using var file = new PEReader(File.OpenRead(assembly.Location));
        var metadata = file.GetMetadataReader();
        foreach (var handle in metadata.TypeReferences)
        {
            var type = metadata.GetTypeReference(handle);
            if (metadata.GetString(type.Namespace) == "Base.Web" && Ways.Contains(metadata.GetString(type.Name))) return true;
        }
        return false;
    }
}
