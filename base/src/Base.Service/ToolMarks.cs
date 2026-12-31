using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;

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

/// <summary>
/// A member of a tool's answer that looks like a key and is none: a digest the next call needs (<c>[property: NotSecret] string Digest</c>), hex or base 64 of at most 128 characters. The filter of the tool door (TOOL-05) lets exactly that member through;
/// a text of another form or a longer one in it is removed, and the same text anywhere else is removed as before. Only on a <c>string</c> whose name is not one of a secret: anything else stops the start. Never a way to answer a key.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class NotSecretAttribute : Attribute;

/// <summary>Says that a service is deliberately no tool, with the reason (TOOL-01). A service of the areas User and Admin carries exactly one of <see cref="ToolAttribute"/> and this.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class NoToolAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}

/// <summary>
/// One file as the argument of a tool (a property of the input record, at most one per tool): the tool door reads it from <c>{"name": "...", "data": "&lt;base64&gt;"}</c>, at most <c>ToolDoorOptions.MaxFileBytes</c> (10 MB) and not empty. The type of the file is what its first bytes say
/// (FILE-02), never the name: a service that keeps it passes it through the file road (<c>FileKinds.Sniff</c>).
/// </summary>
public sealed record ToolFile(string Name, byte[] Data);

/// <summary>
/// The answer of a tool that is a file (the output type of a read service): the door tells the model the name, the sniffed type and the size, and sends the bytes as MCP <c>image</c> content (png, jpeg, gif, webp) or as an embedded <c>resource</c> with a <c>blob</c>;
/// the bytes are never part of the text. An answer over <c>ToolDoorOptions.MaxFileBytes</c> is the error <c>file_too_large</c>.
/// </summary>
public sealed record ToolFileAnswer(string Name, byte[] Data);

/// <summary>The marks of the services: what stops the start (the never-list of TOOL-04, the name of a tool) and what is only reported (a service with no mark, or two).</summary>
public static class ToolMarks
{
    /// <summary>The longest name a client takes (64) less the room JulOS keeps for the app in front (16).</summary>
    public const int MaxNameLength = 64 - 16;

    /// <summary>The assembly whose services are never tools (TOOL-04: every service of the accounts).</summary>
    private const string AccountsAssembly = "Base.Accounts";

    public static bool IsTool(Type t) => t.GetCustomAttribute<ToolAttribute>(false) is not null;

    /// <summary>Whether a tool is one of the main ones of its app (<c>[Tool(Main = true)]</c>): the only ones the tool door lists by default.</summary>
    public static bool Main(Type t) => t.GetCustomAttribute<ToolAttribute>(false)?.Main == true;

    /// <summary>The name of a tool: the class name in snake case, <c>SaveItem</c> gives <c>save_item</c> (a run of capitals is one word: <c>ReadURLs</c> gives <c>read_urls</c>).</summary>
    public static string Name(Type t)
    {
        var n = t.Name;
        var tick = n.IndexOf('`');
        if (tick >= 0) n = n[..tick];
        return Snake(n);
    }

    private static string Snake(string n)
    {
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
        if (info.Danger == Danger.Critical) return "its danger is critical (TOOL-03: a critical service never runs through the tool door)";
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

    /// <summary>The input and the output type of a service (the arguments of <c>Service&lt;TIn, TOut&gt;</c>).</summary>
    public static (Type In, Type Out) Types(Type service)
    {
        for (var b = service.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Service<,>)) return (b.GenericTypeArguments[0], b.GenericTypeArguments[1]);
        throw new ArgumentException($"{service.Name} is no service.", nameof(service));
    }

    /// <summary>Whether a tool gives an id the history can name (TOOL-03): it answers with a <see cref="Guid"/> or with a record that has a <see cref="Guid"/> <c>Id</c>, or it takes a <see cref="Guid"/> or a record with a <see cref="Guid"/> <c>Id</c>.</summary>
    public static bool NamesAnId(Type service)
    {
        var (tin, tout) = Types(service);
        return IsId(tin) || IsId(tout);

        static bool IsId(Type t) => t == typeof(Guid) || t.GetProperties().Any(p => p.PropertyType == typeof(Guid) && string.Equals(p.Name, "Id", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Stops the start for what protects: a never-tool with <c>[Tool]</c>, a danger that does not fit the service (SVC-02), a tool name over the limit or used twice. Called by <c>VerifyServices</c>.</summary>
    public static void Verify(IEnumerable<IService> services)
    {
        var all = services as IReadOnlyCollection<IService> ?? services.ToList();
        var names = new Dictionary<string, string>();
        foreach (var s in all)
        {
            var t = s.GetType();
            var info = s.Info;
            if (info.ReadsOnly)
            {
                if (info.Op != Op.Execute) throw new InvalidOperationException($"The service {t.Name} says ReadsOnly but is {info.Op}: ReadsOnly is only for an Execute service that changes nothing.");
                if (info.Declared is { } declared && declared != Danger.None) throw new InvalidOperationException($"The service {t.Name} says ReadsOnly and declares the danger {declared}: a service that only reads is None.");
                if (info.StepUp is not null) throw new InvalidOperationException($"The service {t.Name} says ReadsOnly and has a step-up: a step-up is Critical, a read is None.");
                if (info.Undo is not null || info.Preview is not null || info.Restore is not null || info.NoUndo) throw new InvalidOperationException($"The service {t.Name} says ReadsOnly and names an Undo, Preview, Restore or NoUndo: a service that changes nothing has none of them.");
            }
            if (info.Declared is { } d)
            {
                if (info.Op == Op.Read && d != Danger.None) throw new InvalidOperationException($"The service {t.Name} is a read and declares the danger {d}: a read is None (mark one that shows secrets Secret = true).");
                if (!info.IsRead && d == Danger.None) throw new InvalidOperationException($"The service {t.Name} changes or runs something and declares the danger None: that is for a read.");
                if (info.StepUp is not null && d != Danger.Critical) throw new InvalidOperationException($"The service {t.Name} has a step-up, which is Critical, and declares {d}.");
            }
            VerifyUndoAndPreview(t, info, all);
            CheckNoUndo(t, info);
            CheckOutsideAndForeign(t, info);
            if (!IsTool(t)) continue;
            if (NeverBecause(t, info) is { } why) throw new InvalidOperationException($"The service {t.Name} carries [Tool] but may never be a tool: {why} (TOOL-04).");
            var name = Name(t);
            if (name.Length > MaxNameLength) throw new InvalidOperationException($"The tool name {name} of {t.Name} has {name.Length} characters; at most {MaxNameLength} (a client takes 64, 16 stay for the app in front).");
            if (names.TryGetValue(name, out var other)) throw new InvalidOperationException($"The services {other} and {t.Name} ({t.Assembly.GetName().Name}) would both be the tool {name}: rename one.");
            names[name] = $"{t.Name} ({t.Assembly.GetName().Name})";
        }
    }

    /// <summary>A write that cannot be undone (<see cref="ServiceInfo.NoUndo"/>, decision 556) is always dangerous, so it is never freed (TOOL-03, TOOL-06): any other danger, a read, or a service that also names an undo stops the start.</summary>
    public static void CheckNoUndo(Type t, ServiceInfo info)
    {
        if (!info.NoUndo) return;
        if (info.IsRead || info.Danger != Danger.Dangerous) throw new InvalidOperationException($"The service {t.Name} says NoUndo, which is only for a write that declares Danger = Danger.Dangerous (it has {info.Danger}; TOOL-06).");
        if (info.Undo is not null) throw new InvalidOperationException($"The service {t.Name} says NoUndo and names an undo: it cannot be both.");
    }

    /// <summary>
    /// A service that reads never says <see cref="ServiceInfo.GoesOut"/> = true (decision 904): a read runs without any yes, and an address the caller chooses can carry data out in itself. A service that answers <see cref="None"/> holds no <see cref="ServiceInfo.ForeignText"/>.
    /// </summary>
    public static void CheckOutsideAndForeign(Type t, ServiceInfo info)
    {
        if (info.GoesOut == true && info.IsRead) throw new InvalidOperationException($"The service {t.Name} is a read and says GoesOut: a read runs without any yes, and an address the caller chooses can carry data out. Make it a write (Op.Write, or Op.Execute without ReadsOnly), which asks the person.");
        if (info.ForeignText && Types(t).Out == typeof(None)) throw new InvalidOperationException($"The service {t.Name} says ForeignText but answers nothing: the mark is for an answer that holds text of strangers or programs.");
    }

    /// <summary>
    /// The tools that say nothing about <see cref="ServiceInfo.GoesOut"/> although their name or their input says they may give something to the outside (decision 904): their names, sorted. Reads too: a forgotten mark is the most dangerous there, because a read runs
    /// without any yes and an address the caller chooses carries data out. The start warns once with them (it does not stop); an app's test asserts that the list is empty, as for <see cref="Unmarked"/>. The answer is <c>GoesOut = true</c> (a read then becomes a write)
    /// or, after looking, <c>GoesOut = false</c> (the address is not the caller's choice, or nothing leaves). A reminder, not a proof: a tool it does not name may still go out.
    /// </summary>
    public static IReadOnlyList<string> UnsaidOut(IEnumerable<IService> services)
    {
        var list = new List<string>();
        foreach (var s in services)
        {
            var t = s.GetType();
            var info = s.Info;
            if (!IsTool(t) || info.GoesOut is not null) continue;
            var name = Name(t);
            var words = name.Split('_');
            // of a read only the verbs that fetch; "open" only as the verb, so that "read_open_items" is no hit
            var named = info.IsRead ? words.Any(ReadOutWords.Contains) || words[0] == "open" : words.Any(OutWords.Contains);
            if (named || NamesAnOutside(Types(t).In, info.IsRead, [])) list.Add(name);
        }
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    /// <summary>The words of a write's name that say it may go out.</summary>
    private static readonly HashSet<string> OutWords = ["publish", "share", "send", "invite", "install", "reinstall", "pull", "upload", "export", "import", "webhook", "source", "image", "reach", "address", "connect", "open", "fetch", "link", "feed",
        "download", "post", "subscribe", "deploy", "expose"];

    /// <summary>The words of a read's name that say it may fetch from an address.</summary>
    private static readonly HashSet<string> ReadOutWords = ["fetch", "download", "pull"];

    /// <summary>A word of an input's name that says it names somewhere outside (of a read and of a write).</summary>
    private static readonly HashSet<string> PlaceWords = ["url", "urls", "uri", "uris", "address", "addresses", "host", "hosts", "endpoint", "endpoints", "domain", "domains", "server", "servers", "repo", "repos", "repository", "repositories",
        "remote", "remotes", "image", "images", "webhook", "webhooks"];

    /// <summary>A word of a write's input that says it names somebody (a read only searches by them). <c>to</c> counts as the last word only (<c>SendTo</c>, not <c>ToFolder</c>).</summary>
    private static readonly HashSet<string> SomebodyWords = ["recipient", "recipients", "email", "emails", "compose"];

    /// <summary>Whether the input, or anything inside it (also the items of a list or the values of a dictionary), is a <see cref="Uri"/> or has a property that holds text or a record and is named for somewhere outside or somebody.</summary>
    private static bool NamesAnOutside(Type type, bool read, HashSet<Type> seen)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(Uri)) return true;
        if (type.IsArray) return NamesAnOutside(type.GetElementType()!, read, seen);
        if (type.IsGenericType && type.GetGenericArguments().Any(a => NamesAnOutside(a, read, seen))) return true;
        if (type.IsPrimitive || type.IsEnum || type.Namespace is { } ns && (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal)) || !seen.Add(type)) return false;
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always }) continue;
            string[] written = [property.Name, property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name];
            // a number, a yes or no, an id or a date holds no address, whatever it is called
            var holdsText = !(Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType).IsValueType;
            if (holdsText && written.Any(n => IsOutField(n, read))) return true;
            if (NamesAnOutside(property.PropertyType, read, seen)) return true;
        }
        return false;
    }

    private static bool IsOutField(string name, bool read)
    {
        var words = Snake(name.Replace("URL", "Url", StringComparison.Ordinal).Replace("URI", "Uri", StringComparison.Ordinal)).Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words[^1] is "id" or "ids") return false;          // an id names a stored thing, not an address
        return words.Any(PlaceWords.Contains) || !read && (words.Any(SomebodyWords.Contains) || words[^1] == "to");
    }

    /// <summary>The names of <see cref="ServiceInfo.Undo"/> and <see cref="ServiceInfo.Preview"/> are checked at start (F4, TOOL-03): the named service exists, and it fits the contract each of them documents.</summary>
    private static void VerifyUndoAndPreview(Type t, ServiceInfo info, IReadOnlyCollection<IService> all)
    {
        if (info.Undo is { } undo)
        {
            if (!IsTool(t)) throw new InvalidOperationException($"The service {t.Name} names an undo but is not a [Tool]: only a tool can be run in the mode \"do it, tell, let me undo\".");
            if (info.IsRead) throw new InvalidOperationException($"The service {t.Name} is a read and names an undo: a read changes nothing.");
            if (info.Danger != Danger.Routine) throw new InvalidOperationException($"The service {t.Name} names an undo but its danger is {info.Danger}: only a routine tool is ever done without the approval of the person.");
            var found = all.FirstOrDefault(s => s.GetType() == undo) ?? throw new InvalidOperationException($"The undo {undo.Name} of {t.Name} is no service of this app.");
            if (!IsTool(undo)) throw new InvalidOperationException($"The undo {undo.Name} of {t.Name} is not a [Tool].");
            if (found.Info.IsRead) throw new InvalidOperationException($"The undo {undo.Name} of {t.Name} is a read: an undo changes something.");
            if (Types(undo).In != typeof(Guid)) throw new InvalidOperationException($"The undo {undo.Name} of {t.Name} must take one Guid, the id the call of {t.Name} is recorded with.");
            if (!NamesAnId(t)) throw new InvalidOperationException($"The service {t.Name} names an undo but gives no id: it must answer with a Guid (or a record with a Guid Id) or take a Guid (or a record with a Guid Id), so the history can name what was done.");
        }
        if (info.Restore is { } restore)
        {
            if (!IsTool(t)) throw new InvalidOperationException($"The service {t.Name} names a restore but is not a [Tool]: only a tool is archived by the tool door.");
            if (info.Op != Op.Write) throw new InvalidOperationException($"The service {t.Name} names a restore but is no write: it must archive what it deletes inside its own transaction.");
            var found = all.FirstOrDefault(s => s.GetType() == restore) ?? throw new InvalidOperationException($"The restore {restore.Name} of {t.Name} is no service of this app.");
            if (found.Info.Op != Op.Write || found.Info.Area is not (Area.User or Area.Admin)) throw new InvalidOperationException($"The restore {restore.Name} of {t.Name} must be a write service of the area User or Admin (the person runs it from the page, with their own permission).");
            if (restore.GetCustomAttribute<NoToolAttribute>(false) is null || IsTool(restore)) throw new InvalidOperationException($"The restore {restore.Name} of {t.Name} must be [NoTool]: an AI never restores for itself (TOOL-06).");
            if (Types(restore) != (typeof(AiArchived), typeof(None))) throw new InvalidOperationException($"The restore {restore.Name} of {t.Name} must be a Service<AiArchived, None>: it takes the archived row and puts it back.");
        }
        if (info.Preview is { } preview)
        {
            if (info.IsRead) throw new InvalidOperationException($"The service {t.Name} is a read and names a preview: a read changes nothing.");
            var found = all.FirstOrDefault(s => s.GetType() == preview) ?? throw new InvalidOperationException($"The preview {preview.Name} of {t.Name} is no service of this app.");
            if (!found.Info.IsRead) throw new InvalidOperationException($"The preview {preview.Name} of {t.Name} must be a read: it changes nothing.");
            // a preview runs before any yes, with the caller's values: an Execute service that only reads is the kind that calls another server, so it could open the address the tool itself may only open when approved (decision 904)
            if (info.GoesOut == true && found.Info.Op == Op.Execute) throw new InvalidOperationException($"The preview {preview.Name} of {t.Name} is an Execute service (ReadsOnly) and {t.Name} says GoesOut: a preview runs before any yes and could open the address. Use an Op.Read preview, or none.");
            // a preview is shown to the model on every refusal that asks for an approval, so it is held to the never-list of a tool (TOOL-04, decision 352): a secret read, a service of the accounts or of the areas Public, Door or System must not be one by mistake
            if (NeverBecause(preview, found.Info) is { } why) throw new InvalidOperationException($"The preview {preview.Name} of {t.Name} may never be shown to a model: {why} (TOOL-04: a preview is held to the never-list of a tool).");
            if (Types(preview).In != Types(t).In) throw new InvalidOperationException($"The preview {preview.Name} of {t.Name} must take the same input ({Types(t).In.Name}) as the service it previews.");
        }
    }
}
