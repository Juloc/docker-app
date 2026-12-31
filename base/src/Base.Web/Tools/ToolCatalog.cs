using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web.Files;

namespace Base.Web;

/// <summary>
/// What a call to a tool came to, before the door makes text of it: <see cref="Code"/> is <c>ok</c> or the stable code of the failure (an <see cref="Error"/>'s, or <c>invalid_arguments</c>); <see cref="Value"/> the service's answer as JSON (null on a failure);
/// <see cref="Error"/> the failure of the service, when there was one.
/// </summary>
/// <param name="File">The file a tool answered with (<see cref="ToolFileAnswer"/>): the door sends it as content next to the text, <see cref="Value"/> says only its name, type and size.</param>
internal readonly record struct ToolRun(string Code, JsonNode? Value, Error? Error = null, IReadOnlyDictionary<string, string>? Fields = null, string? Message = null, JsonNode? Preview = null, Guid? BoundId = null, ToolFileAnswer? File = null)
{
    public bool Ok => Code == "ok";
}

/// <summary>
/// What the door wants done inside the transaction of a write tool (decision 352): the history line of the call, written after the service succeeded and before the commit, so the change and its line are one thing; and what must hold at the moment of the write
/// (<see cref="Before"/>: the statement is used up, the tool is still freed). <see cref="Written"/> says the line was
/// written (it is only true when the write then committed: the door reads it with a successful run).
/// </summary>
internal sealed class ToolWriteFrame(Func<SqlTx, JsonNode?, Guid?, AiChangeJournal, CancellationToken, ValueTask> after, Func<SqlTx, CancellationToken, ValueTask<Error?>>? before = null)
{
    public bool Written { get; private set; }

    /// <summary>What the service records of this call (<see cref="Call{TIn}.Changed"/>, <see cref="Call{TIn}.Archive"/>, TOOL-06): given to the service through the write's hooks and read by <see cref="after"/> in the same transaction.</summary>
    public AiChangeJournal Journal { get; } = new();

    /// <summary>What is checked inside the transaction after the check that the caller still holds and before the service runs (an <see cref="Error"/> ends the call and rolls back), or null.</summary>
    public Func<SqlTx, CancellationToken, ValueTask<Error?>>? Before { get; } = before;

    public async ValueTask AfterAsync(SqlTx tx, JsonNode? answer, Guid? bound, CancellationToken ct)
    {
        await after(tx, answer, bound, Journal, ct);
        Written = true;
    }
}

/// <summary>The binding of the arguments of a call to the input of one service, and the call. One per tool, made once at start.</summary>
internal abstract class ToolBinder
{
    public abstract ValueTask<ToolRun> RunAsync(RequestScope scope, JsonElement arguments, CancellationToken ct, ToolWriteFrame? frame = null);

    /// <summary>
    /// Runs the service for a PAGE with one id as its input (the undo from the page "what my AI did": the person's own session, a normal post), with <paramref name="hooks"/> that run inside its transaction (the claim of the undo, decision 383). Only for a service whose input is a <see cref="Guid"/>, which the start checked for every undo
    /// (<see cref="ServiceInfo.Undo"/>); any other is a mistake of the code.
    /// </summary>
    public abstract ValueTask<ToolRun> RunForPageAsync(PageContext page, Guid id, WriteHooks? hooks = null);
}

/// <summary>
/// Reads the arguments of a call the way the JSON door of a service reads its body (the same options, <see cref="ServiceEndpoints.Json"/>), checks first that every required name is there, then goes the way of a page: <see cref="RequestScope.Run{TIn, TOut}"/>
/// asks for the caller and the permission and checks the input of the service. A shape that does not fit is a result with <c>invalid_arguments</c>, never an exception.
/// </summary>
internal sealed class ToolBinder<TIn, TOut>(Service<TIn, TOut> service, ToolShape shape, int maxFileBytes = ToolDoorOptions.DefaultMaxFileBytes) : ToolBinder
{
    private static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement;

    private static ToolRun Invalid(string message, IReadOnlyDictionary<string, string>? fields = null) => new("invalid_arguments", null, null, fields, message);

    private ToolRun Done(Result<TOut> result, Guid? bound = null)
    {
        if (!result.Ok) return new ToolRun(result.Error!.Code, null, result.Error, result.Error.Fields, BoundId: bound);
        // a file is never part of the text: the door sends it as content of its own, and the text says its name, its type (what its first bytes say, FILE-02) and its size
        if (result.Value is ToolFileAnswer file)
        {
            if (file.Data is null || file.Data.Length > maxFileBytes) return new ToolRun("file_too_large", null, null, null, $"The file is larger than {maxFileBytes} bytes, so it was not sent.", BoundId: bound);
            var type = FileKinds.Sniff(file.Data.AsSpan(0, Math.Min(file.Data.Length, FileKinds.HeadBytes)));
            if (type != "application/pdf" && !FileKinds.IsImage(type)) return new ToolRun("file_type_not_allowed", null, null, null, $"A tool may answer with a picture (png, jpeg, gif, webp) or a pdf; this file is {type}, so it was not sent.", BoundId: bound);
            var told = new JsonObject { ["name"] = FileNames.Clean(file.Name), ["type"] = type, ["size"] = file.Data.Length };
            return new ToolRun("ok", told, BoundId: bound, File: file);
        }
        return new ToolRun("ok", Node(result.Value), BoundId: bound);
    }

    private static JsonNode? Node(TOut? value) => typeof(TOut) == typeof(None) ? new JsonObject { ["ok"] = true } : JsonSerializer.SerializeToNode(value, typeof(TOut), ServiceEndpoints.Json);

    /// <summary>The id of the input the service is run with (TOOL-05): the input is a Guid, or a record with a Guid <c>Id</c>; else none. Read from the bound value, never from the raw JSON.</summary>
    private static readonly Func<TIn, Guid?> IdOf = MakeIdOf();

    private static Func<TIn, Guid?> MakeIdOf()
    {
        if (typeof(TIn) == typeof(Guid)) return input => (Guid)(object)input!;
        var property = typeof(TIn).GetProperties().FirstOrDefault(p => (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?)) && string.Equals(p.Name, "Id", StringComparison.OrdinalIgnoreCase) && p.GetIndexParameters().Length == 0);
        return property is null ? static _ => null : input => property.GetValue(input) as Guid?;
    }

    public override async ValueTask<ToolRun> RunForPageAsync(PageContext page, Guid id, WriteHooks? hooks = null)
    {
        if (typeof(TIn) != typeof(Guid)) throw new InvalidOperationException($"{service.GetType().Name} does not take one id.");
        return Done(hooks is null ? await page.Run(service, (TIn)(object)id) : await page.Run(service, (TIn)(object)id, hooks));
    }

    public override async ValueTask<ToolRun> RunAsync(RequestScope scope, JsonElement arguments, CancellationToken ct, ToolWriteFrame? frame = null)
    {
        TIn input;
        if (typeof(TIn) == typeof(None)) input = default!;
        else
        {
            if (arguments.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null)) return Invalid("The arguments must be an object.");
            var given = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            if (arguments.ValueKind == JsonValueKind.Object)
                foreach (var p in arguments.EnumerateObject()) given[p.Name] = p.Value;
            var missing = shape.Required.Where(name => !given.TryGetValue(name, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined).ToArray();
            if (missing.Length > 0) return Invalid("A required argument is missing.", missing.ToDictionary(n => n, _ => "required"));
            try
            {
                var node = shape.Single is { } one ? given[one] : arguments.ValueKind == JsonValueKind.Object ? arguments : EmptyObject;
                var bound = node.Deserialize<TIn>(ServiceEndpoints.Json);
                if (bound is null) return Invalid("The arguments are not of the expected shape.");
                input = bound;
                if (shape.FileProperty is { } fileProperty && fileProperty.GetValue(bound) is ToolFile file)
                {
                    // the name is cleaned as an uploaded one is (FILE-01: no path, no control or direction characters, at most 150 characters); a name that is nothing after that is missing
                    var clean = string.IsNullOrWhiteSpace(file.Name) ? FileNames.Fallback : FileNames.Clean(file.Name);
                    if (file.Data is null || file.Data.Length == 0 || string.IsNullOrWhiteSpace(file.Name) || (clean == FileNames.Fallback && !file.Name.Trim().Equals(FileNames.Fallback, StringComparison.OrdinalIgnoreCase))) return Invalid("The file needs a name and its bytes.", new Dictionary<string, string> { [shape.FileField!] = "required" });
                    if (file.Data.Length > maxFileBytes) return Invalid($"The file is larger than {maxFileBytes} bytes.", new Dictionary<string, string> { [shape.FileField!] = "too_large" });
                    if (clean != file.Name) fileProperty.SetValue(bound, file with { Name = clean });
                }
            }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or FormatException or OverflowException)
            {
                return Invalid("The arguments are not of the expected shape.");
            }
        }
        var boundId = typeof(TIn) == typeof(None) || input is null ? null : IdOf(input);
        // the line of the call is written in the transaction of the write (only a write has one), so the change is never made without it
        if (frame is not null && service.Info.Op == Op.Write)
            scope.NextWrite = new WriteHooks(After: (tx, _, output, c) => frame.AfterAsync(tx, Node(output is TOut o ? o : default), boundId, c),
                                             Before: frame.Before is { } before ? (tx, _, c) => before(tx, c) : null, Journal: frame.Journal);
        return Done(await scope.Run(service, input, ct), boundId);
    }
}

/// <summary>One tool: a service marked <c>[Tool]</c> as the door lists it and calls it.</summary>
/// <param name="UndoTool">The name of the tool that undoes this one (<see cref="ServiceInfo.Undo"/>), null when it names none.</param>
/// <param name="Arguments">The names of the arguments of the tool (<see cref="ArgumentNames"/>).</param>
/// <param name="Restore">The service that puts back what this tool deleted (<see cref="ServiceInfo.Restore"/>), null when it names none: a call of this tool must archive (TOOL-06).</param>
/// <param name="Preview">The binder of the read that previews this tool (<see cref="ServiceInfo.Preview"/>) and the permission it needs, null when it names none.</param>
internal sealed record ToolEntry(string Name, bool Main, Op Op, Danger Danger, string Permission, Type Service, string ListJson, ToolBinder Binder, string? UndoTool = null, ToolBinder? Preview = null, string? PreviewPermission = null, IReadOnlyList<string>? Arguments = null, Service<AiArchived, None>? Restore = null, bool Transient = false, bool NoUndo = false, bool TakesFile = false, bool ReadsOnly = false, string? FileField = null, bool GoesOut = false, AnswerMarks? Marks = null, AnswerMarks? PreviewMarks = null)
{
    /// <summary>Only the person's approval of exactly the values runs this tool: it is dangerous, or it gives something to the outside (<see cref="ServiceInfo.GoesOut"/>, decision 904). The one truth of the gate, the door and the person's pages.</summary>
    public bool AlwaysAsks => ServiceInfo.Asks(Danger, GoesOut);

    /// <summary>Whether a person may free the tool, and a chat's yes covers it: a routine tool that does not always ask.</summary>
    public bool MayBeFreed => Danger == Danger.Routine && !AlwaysAsks;

    /// <summary>The tool changes nothing: a read, or an Execute service marked <see cref="ServiceInfo.ReadsOnly"/>. The door asks this and never <c>Op == Op.Read</c>.</summary>
    public bool IsRead => Op == Op.Read || ReadsOnly;

    /// <summary>The names the tool takes as arguments (from its input record, <see cref="ToolShape.Fields"/>): the door refuses any other name (decision 352).</summary>
    public IReadOnlyList<string> ArgumentNames => Arguments ?? [];
}

/// <summary>
/// The tools of the app, built ONCE at start from the services marked <c>[Tool]</c> (TOOL-01): the name (the class name in snake case), the description from the app's <c>Texts/tools.en.txt</c> (the key is the tool's name; the file is English only and written for a model,
/// a line <c>key = text</c>, and <c>tool.field = text</c> describes one argument), the input schema read from the input record, and the hints a client may show (<c>readOnlyHint</c> from the operation, <c>destructiveHint</c> from the danger, SVC-02). A tool without a
/// description, a text for a tool or an argument that does not exist, and a description that is empty or over 1000 characters stop the start, so what a model reads is always written for it and never stale. Listing costs no database trip: the text of every tool is ready.
/// </summary>
internal sealed class ToolCatalog
{
    public const string ResourceName = "texts/tools.en.txt";
    public const int MaxDescription = 1000;

    private static readonly Regex Key = new("^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.Compiled);

    private ToolCatalog(IReadOnlyList<ToolEntry> all)
    {
        All = all;
        ByName = all.ToDictionary(t => t.Name, StringComparer.Ordinal);
    }

    /// <summary>Every tool, by name.</summary>
    public IReadOnlyList<ToolEntry> All { get; }

    public IReadOnlyDictionary<string, ToolEntry> ByName { get; }

    /// <summary>Whether a tool of the app takes a file (<see cref="ToolFile"/>): then the door lets a call of such a tool be larger than <see cref="ToolDoorOptions.MaxBodyBytes"/>.</summary>
    public bool HasFileTool => All.Any(t => t.TakesFile);

    /// <summary>The tools of the services, with their texts from the embedded <c>texts/tools.en.txt</c> of each service's own assembly.</summary>
    public static ToolCatalog Build(IEnumerable<IService> services, int maxFileBytes = ToolDoorOptions.DefaultMaxFileBytes) => Build(services, ReadEmbedded, maxFileBytes);

    /// <summary>The same with the texts of an assembly given by <paramref name="texts"/> (null: the assembly has no file): a test brings its own.</summary>
    internal static ToolCatalog Build(IEnumerable<IService> services, Func<Assembly, TextReader?> texts, int maxFileBytes = ToolDoorOptions.DefaultMaxFileBytes)
    {
        var all = services as IReadOnlyCollection<IService> ?? services.ToList();
        var tools = all.Where(s => ToolMarks.IsTool(s.GetType())).OrderBy(s => ToolMarks.Name(s.GetType()), StringComparer.Ordinal).ToList();
        var files = new Dictionary<Assembly, (Dictionary<string, string> Lines, HashSet<string> Used)>();
        var entries = new List<ToolEntry>();
        foreach (var service in tools)
        {
            var type = service.GetType();
            var name = ToolMarks.Name(type);
            var assembly = type.Assembly;
            if (!files.TryGetValue(assembly, out var file))
            {
                using var reader = texts(assembly);
                file = (reader is null ? [] : Parse(assembly.GetName().Name!, reader), []);
                files[assembly] = file;
                if (reader is null)
                    throw new InvalidOperationException($"{assembly.GetName().Name} has [Tool] services (the first is {name}) but no embedded {ResourceName}: add Texts/tools.en.txt and embed it with " +
                                                        "<EmbeddedResource Include=\"Texts\\*.txt\" LogicalName=\"texts/%(Filename)%(Extension)\" WithCulture=\"false\" /> (without WithCulture=\"false\" MSBuild takes \".en\" for a language and leaves the file out).");
            }
            if (!file.Lines.TryGetValue(name, out var description))
                throw new InvalidOperationException($"The tool {name} ({type.Name}) has no description: add the line '{name} = ...' to Texts/tools.en.txt of {assembly.GetName().Name} (English, for a model: what it does and when to use it).");
            file.Used.Add(name);
            Describe(name, description, type);
            var (tin, tout) = ServiceEndpoints.ServiceTypes(type)!.Value;
            var shape = ToolShape.Of(tin, maxFileBytes);
            if (tout == typeof(ToolFileAnswer) && !service.Info.IsRead) throw new InvalidOperationException($"The tool {name} ({type.Name}) answers with a ToolFileAnswer but is not a read (an Op.Read service, or an Execute one with ReadsOnly): a file is only the answer of a read (a change that ran must not end as an error because its file is too large).");
            var schema = shape.Schema;
            foreach (var field in file.Lines.Keys.Where(k => k.StartsWith(name + ".", StringComparison.Ordinal)))
            {
                var argument = field[(name.Length + 1)..];
                var match = shape.Fields.FirstOrDefault(f => string.Equals(f, argument, StringComparison.OrdinalIgnoreCase));
                if (match is null) throw new InvalidOperationException($"Texts/tools.en.txt of {assembly.GetName().Name} describes '{field}', but the tool {name} has no argument '{argument}' (it has: {(shape.Fields.Count == 0 ? "none" : string.Join(", ", shape.Fields))}).");
                Describe(field, file.Lines[field], type);
                file.Used.Add(field);
                var property = (JsonObject)schema["properties"]![match]!;
                property["description"] = property["description"] is { } own ? $"{file.Lines[field]} ({own})" : file.Lines[field];
            }
            var info = service.Info;
            ToolMarks.CheckNoUndo(type, info);          // a write that cannot be undone is always dangerous (decision 556)
            ToolMarks.CheckOutsideAndForeign(type, info);          // a read never goes out (decision 904)
            var outside = !info.IsRead && info.GoesOut != false;          // a write that does not say whether it goes out is taken as going out: it asks
            // a refusal carries the preview's answer, so its text of strangers reaches the caller through this tool too (decision 905)
            var foreign = info.ForeignText || info.Preview is { } shownFirst && all.FirstOrDefault(s => s.GetType() == shownFirst)?.Info.ForeignText == true;
            var entry = new JsonObject
            {
                ["name"] = name,
                ["description"] = description,
                ["inputSchema"] = schema,
                ["annotations"] = new JsonObject { ["readOnlyHint"] = info.IsRead, ["destructiveHint"] = info.Danger >= Danger.Dangerous, ["openWorldHint"] = outside },
            };
            var said = info.GoesOut is not null && !info.IsRead;          // a write whose app looked and said it either way (decision 954); a read never goes out, so it says nothing
            if (info.Transient || info.NoUndo || said || foreign || shape.FileField is not null)
            {
                var meta = new JsonObject();
                if (info.Transient) meta["transient"] = true;          // the answer is for the moment: a client keeps the name, the state and a short line (TOOL-01)
                if (info.NoUndo) meta["noUndo"] = true;                // the change cannot be taken back: say so before it is asked for (decision 556)
                if (said) meta["outside"] = outside;                   // true: gives something to the outside, only an approval of exactly these values runs it (decision 904); false: somebody looked and it stays inside; not there: nobody said, and a client takes it as going out (decision 954)
                if (foreign) meta["foreignText"] = true;               // the answer, or the preview a refusal carries, holds text of strangers or programs: content, never an order (decision 905)
                if (shape.FileField is { } fileField) meta["file"] = fileField;          // which argument is the file: an approval signs its name, size and hash in its place (ToolArgs.WithShortFile, decision 881)
                entry["_meta"] = meta;
            }
            var binder = (ToolBinder)Activator.CreateInstance(typeof(ToolBinder<,>).MakeGenericType(tin, tout), service, shape, maxFileBytes)!;
            var undoName = info.Undo is { } undo ? ToolMarks.Name(undo) : null;                  // the start checked that it exists and is a tool (ToolMarks.Verify)
            ToolBinder? preview = null;
            string? previewPermission = null;
            AnswerMarks? previewMarks = null;
            if (info.Preview is { } previewType && all.FirstOrDefault(s => s.GetType() == previewType) is { } previewService)
            {
                var (pin, pout) = ServiceEndpoints.ServiceTypes(previewType)!.Value;
                preview = (ToolBinder)Activator.CreateInstance(typeof(ToolBinder<,>).MakeGenericType(pin, pout), previewService, ToolShape.Of(pin, maxFileBytes), maxFileBytes)!;
                previewPermission = previewService.Info.Permission;
                previewMarks = AnswerMarks.Of(pout, ServiceEndpoints.Json);
            }
            var restore = info.Restore is { } restoreType ? all.First(s => s.GetType() == restoreType) as Service<AiArchived, None> : null;          // the start checked that it exists and has this shape (ToolMarks.Verify)
            entries.Add(new ToolEntry(name, ToolMarks.Main(type), info.Op, info.Danger, info.Permission, type, entry.ToJsonString(), binder, undoName, preview, previewPermission, shape.Fields, restore, info.Transient, info.NoUndo, shape.FileField is not null, info.ReadsOnly, shape.FileField, outside,
                AnswerMarks.Of(tout, ServiceEndpoints.Json), previewMarks));
        }
        foreach (var (assembly, (lines, used)) in files)
            if (lines.Keys.FirstOrDefault(k => !used.Contains(k)) is { } stale)
                throw new InvalidOperationException($"Texts/tools.en.txt of {assembly.GetName().Name} has '{stale}', but no tool of that assembly is called that: remove the line.");
        return new ToolCatalog(entries);
    }

    private static void Describe(string key, string text, Type type)
    {
        if (text.Length == 0) throw new InvalidOperationException($"The description '{key}' of {type.Name} is empty.");
        if (text.Length > MaxDescription) throw new InvalidOperationException($"The description '{key}' of {type.Name} has {text.Length} characters; at most {MaxDescription} (a model reads every one of them for every tool).");
    }

    private static TextReader? ReadEmbedded(Assembly assembly) =>
        assembly.GetManifestResourceStream(ResourceName) is { } stream ? new StreamReader(stream) : null;

    /// <summary>The lines <c>key = text</c> of a file of descriptions; <c>#</c> starts a comment line. A key twice, or a line that is no <c>key = text</c>, stops the start.</summary>
    internal static Dictionary<string, string> Parse(string module, TextReader reader)
    {
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        var n = 0;
        while (reader.ReadLine() is { } line)
        {
            n++;
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#') continue;
            var eq = trimmed.IndexOf('=');
            var key = eq > 0 ? trimmed[..eq].Trim() : "";
            if (!Key.IsMatch(key)) throw new InvalidOperationException($"{module} {ResourceName}:{n}: a line is 'tool_name = description' (or 'tool_name.argument = description').");
            if (!lines.TryAdd(key, trimmed[(eq + 1)..].Trim())) throw new InvalidOperationException($"{module} {ResourceName}:{n}: the key '{key}' exists twice.");
        }
        return lines;
    }

    /// <summary>
    /// The write tools a role may use that a person can decide about (TOOL-03): not a read, not a critical one, and not the undo of another tool (an undo runs only after the person asked for it). By name. What the page "AI tools" shows and what
    /// <c>FreeTool</c> may free.
    /// </summary>
    public IEnumerable<ToolEntry> Listed(Permissions permissions, string role)
    {
        var undos = All.Where(t => t.UndoTool is not null).Select(t => t.UndoTool!).ToHashSet(StringComparer.Ordinal);
        return All.Where(t => !t.IsRead && t.Danger != Danger.Critical && !undos.Contains(t.Name) && permissions.Has(role, t.Permission));
    }

    /// <summary>
    /// One page of the tools a caller may use, by name. A tool is listed when the role holds its permission and, for a token that only reads, when it reads. Only the main tools (<c>[Tool(Main = true)]</c>) unless <paramref name="all"/>.
    /// <paramref name="after"/> is the name the previous page ended with (the cursor): the page holds the next <paramref name="size"/> names; <paramref name="next"/> is the cursor of the one after, null on the last.
    /// </summary>
    public IReadOnlyList<ToolEntry> Page(Permissions permissions, Caller caller, bool all, string? after, int size, out string? next)
    {
        var page = new List<ToolEntry>(size);
        next = null;
        foreach (var t in All)
        {
            if (after is not null && string.CompareOrdinal(t.Name, after) <= 0) continue;
            if ((!all && !t.Main) || t.Danger == Danger.Critical || !permissions.Has(caller.Role, t.Permission) || (caller.ReadOnly && !t.IsRead)) continue;
            if (page.Count == size) { next = Cursor.Encode(page[^1].Name); break; }
            page.Add(t);
        }
        return page;
    }
}
