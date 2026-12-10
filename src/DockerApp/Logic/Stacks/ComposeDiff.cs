using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>
/// Which services differ between two versions of a stack (decision 92), PURE. The way back makes only these again, so a service that did not change (a shared database in a core stack) is never restarted by it.
/// A service differs when its block of the file differs (as <see cref="ComposeModel.ServiceBlock"/> reads it: no comments, no empty lines), when a variable it names (<c>${NAME}</c>, <c>$NAME</c>) has another value in the settings file,
/// or when it exists in one version only.
/// </summary>
public static partial class ComposeDiff
{
    [GeneratedRegex(@"(?<!\$)\$(?:\{([A-Za-z_][A-Za-z0-9_]*)|([A-Za-z_][A-Za-z0-9_]*))")] private static partial Regex Reference();

    /// <summary>The names of the changed services, sorted; empty when nothing differs. Null when a file or a settings file cannot be read: the caller then treats every service as changed (the way back as it was before this decision: make all again).</summary>
    public static IReadOnlyList<string>? ChangedServices(string oldCompose, string oldEnv, string newCompose, string newEnv)
    {
        var a = ComposeModel.Parse(oldCompose);
        var b = ComposeModel.Parse(newCompose);
        var ea = EnvFile.Parse(oldEnv);
        var eb = EnvFile.Parse(newEnv);
        if (a.Model is null || b.Model is null || ea.Why is not null || eb.Why is not null) return null;
        var va = Values(ea);
        var vb = Values(eb);
        var names = a.Model.Services.Select(s => s.Name).Union(b.Model.Services.Select(s => s.Name)).Order(StringComparer.Ordinal);
        List<string> changed = [];
        foreach (var name in names)
        {
            var x = a.Model.ServiceBlock(name);
            var y = b.Model.ServiceBlock(name);
            if (x is null || y is null || x != y || References(x).Concat(References(y)).Distinct().Any(n => va.GetValueOrDefault(n) != vb.GetValueOrDefault(n))) changed.Add(name);
        }
        return changed;
    }

    /// <summary>What the way back from <c>old</c> (running) to <c>new</c> makes again: the changed services that the new file has (one only in the old file is no service of the new one; compose does not know it).</summary>
    public static IReadOnlyList<string>? ToRecreate(string oldCompose, string oldEnv, string newCompose, string newEnv)
    {
        if (ChangedServices(oldCompose, oldEnv, newCompose, newEnv) is not { } changed) return null;
        var model = ComposeModel.Parse(newCompose).Model!;
        return [.. changed.Where(n => model.ServiceBlock(n) is not null)];
    }

    private static Dictionary<string, string> Values(EnvParsed parsed)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        foreach (var v in parsed.Vars) map[v.Name] = v.Value;
        return map;
    }

    private static IEnumerable<string> References(string block) => Reference().Matches(block).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
}
