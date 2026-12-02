using System.Reflection;
using System.Text;

namespace Base.Service;

/// <summary>
/// Allows a service of the areas User and Admin to be called as a tool by the owner's AI (TOOL-01). An allow-list in the code: nothing is a tool by accident.
/// Never on a service of the areas Public, Door or System, one with a step-up, one marked <see cref="ServiceInfo.Secret"/>, or one of the accounts (TOOL-04): the start stops.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ToolAttribute : Attribute
{
    /// <summary>One of the about ten main tools of the app (only those are listed to the model, the others are found by search). More than 15 is warned by check-app.sh.</summary>
    public bool Main { get; init; }
}

/// <summary>Says that a service is deliberately no tool, with the reason (TOOL-01). A service of the areas User and Admin carries exactly one of <see cref="ToolAttribute"/> and this.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class NoToolAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}

/// <summary>The marks of the services: what stops the start (the never-list of TOOL-04, the name of a tool) and what is only reported (a service with no mark, or two).</summary>
public static class ToolMarks
{
    /// <summary>The longest name a client takes (64) less the room JulOS keeps for the app in front (16).</summary>
    public const int MaxNameLength = 64 - 16;

    /// <summary>The assembly whose services are never tools (TOOL-04: every service of the accounts).</summary>
    private const string AccountsAssembly = "Base.Accounts";

    public static bool IsTool(Type t) => t.GetCustomAttribute<ToolAttribute>(false) is not null;

    /// <summary>The name of a tool: the class name in snake case, <c>SaveItem</c> gives <c>save_item</c> (a run of capitals is one word: <c>ReadURLs</c> gives <c>read_urls</c>).</summary>
    public static string Name(Type t)
    {
        var n = t.Name;
        var tick = n.IndexOf('`');
        if (tick >= 0) n = n[..tick];
        var b = new StringBuilder();
        for (var i = 0; i < n.Length; i++)
        {
            var c = n[i];
            if (char.IsUpper(c) && i > 0 && (!char.IsUpper(n[i - 1]) || (i + 1 < n.Length && char.IsLower(n[i + 1])))) b.Append('_');
            b.Append(char.ToLowerInvariant(c));
        }
        return b.ToString();
    }

    /// <summary>Why a service may never be a tool (TOOL-04), or null when it may.</summary>
    public static string? NeverBecause(Type t, ServiceInfo info)
    {
        if (info.Area is Area.Public or Area.Door or Area.System) return $"its area is {info.Area}";
        if (info.StepUp is not null) return "it has a step-up";
        if (info.Secret) return "it is marked secret";
        if (t.Assembly.GetName().Name == AccountsAssembly) return "it is a service of the accounts";
        return null;
    }

    /// <summary>The services of areas User and Admin with no mark, or with both (TOOL-01): reported, not stopping the start (yet).</summary>
    public static IReadOnlyList<string> Unmarked(IEnumerable<IService> services)
    {
        var list = new List<string>();
        foreach (var s in services)
        {
            var t = s.GetType();
            if (s.Info.Area is not (Area.User or Area.Admin)) continue;
            var tool = t.GetCustomAttribute<ToolAttribute>(false) is not null;
            var no = t.GetCustomAttribute<NoToolAttribute>(false) is not null;
            if (tool == no) list.Add($"{t.Name} carries {(tool ? "both [Tool] and [NoTool]" : "neither [Tool] nor [NoTool]")}");
        }
        return list;
    }

    /// <summary>Stops the start for what protects: a never-tool with <c>[Tool]</c>, a danger that does not fit the service (SVC-02), a tool name over the limit or used twice. Called by <c>VerifyServices</c>.</summary>
    public static void Verify(IEnumerable<IService> services)
    {
        var names = new Dictionary<string, string>();
        foreach (var s in services)
        {
            var t = s.GetType();
            var info = s.Info;
            if (info.Declared is { } d)
            {
                if (info.Op == Op.Read && d != Danger.None) throw new InvalidOperationException($"The service {t.Name} is a read and declares the danger {d}: a read is None (mark one that shows secrets Secret = true).");
                if (info.Op != Op.Read && d == Danger.None) throw new InvalidOperationException($"The service {t.Name} changes or runs something and declares the danger None: that is for a read.");
                if (info.StepUp is not null && d != Danger.Critical) throw new InvalidOperationException($"The service {t.Name} has a step-up, which is Critical, and declares {d}.");
            }
            if (!IsTool(t)) continue;
            if (NeverBecause(t, info) is { } why) throw new InvalidOperationException($"The service {t.Name} carries [Tool] but may never be a tool: {why} (TOOL-04).");
            var name = Name(t);
            if (name.Length > MaxNameLength) throw new InvalidOperationException($"The tool name {name} of {t.Name} has {name.Length} characters; at most {MaxNameLength} (a client takes 64, 16 stay for the app in front).");
            if (names.TryGetValue(name, out var other)) throw new InvalidOperationException($"The services {other} and {t.Name} would both be the tool {name}: rename one.");
            names[name] = t.Name;
        }
    }
}
