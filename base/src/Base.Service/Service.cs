using Base.Core;
using Base.Data;

namespace Base.Service;

/// <summary>
/// What a service does with the database. <see cref="Read"/>: statements on the request's read connection. <see cref="Write"/>: one transaction of its own.
/// <see cref="Execute"/>: the framework opens no transaction and gives no SQL handle; the logic underneath owns its statements and connections. It exists for what must
/// not sit inside an open transaction or hold a connection of the request: a password hash (about 200 ms and 64 MiB), a call to another server. Such a service is exempt
/// from the trip budgets (PERF-01, PERF-02: the scope cannot count what it does not see) and says why in a comment.
/// </summary>
public enum Op { Read, Write, Execute }

/// <summary>
/// Who may call a service. <see cref="Public"/>: nobody needs a session; the service has no permission and gets no caller. <see cref="User"/>: a session and the permission.
/// <see cref="Admin"/>: the same check as User; kept apart so a reader of the code sees which services only administrators run (the permission still decides).
/// <see cref="Door"/>: a caller that proves itself with a key instead of a session (SEC-07): the check of an <c>ApiDoor</c> of the app, run by the host's <see cref="ServiceEndpointAttribute"/> mapping before the service; no caller, no permission.
/// <see cref="System"/>: start and background work, callable only from inside the server; it is never mapped to an address (a <see cref="ServiceEndpointAttribute"/> on one stops the start).
/// </summary>
public enum Area { Public, User, Admin, Door, System }

/// <summary>
/// How careful one must be with a service (SVC-02), in one place. <see cref="None"/>: a read. <see cref="Routine"/>: a write that is easy to undo or harmless (the default of a write or execute).
/// <see cref="Dangerous"/>: deletes, blocks, hands out rights, changes where traffic goes. <see cref="Critical"/>: what a step-up guards (a "Really?" before it runs); a step-up implies it.
/// </summary>
public enum Danger { None, Routine, Dangerous, Critical }

/// <summary>
/// What a service is: a read, a write or an execute, who may call it, and the permission it needs. A service of the area User or Admin without a permission
/// cannot be made, so it stops the start; a Public one has none.
/// </summary>
public readonly record struct ServiceInfo
{
    public Op Op { get; }
    public Area Area { get; }
    public string Permission { get; }

    /// <summary>
    /// The purpose of a critical step (<c>people.delete</c>, a short key of the app): the mark of a step that hands out or changes what reaches beyond the app (AUTH-15). The service then runs only when the person pressed the button of a form that names this very purpose
    /// (<see cref="StepUpRule.ButtonField"/>, decision 465); a call without that press is refused with <c>stepup.needed</c> before anything is read or written, and a page answers it with "Really?" in a dialog on the same page (decision 762, the owner, 15 December 2026).
    /// Nobody is asked to sign in again. The mark also makes the service <see cref="Danger.Critical"/>, so it is never a tool. Null: no confirmation asked (the default).
    /// </summary>
    public string? StepUp { get; init; }

    private readonly Danger? _danger;

    /// <summary>
    /// The danger of the service (SVC-02), the one answer for pages, the tool door, the hub and rules. Never declared: a read is <see cref="Danger.None"/>, a service with a <see cref="StepUp"/> is <see cref="Danger.Critical"/>,
    /// any other is <see cref="Danger.Routine"/>. Declared, it may only raise a write or execute service (<c>Dangerous</c>, or <c>Critical</c> without a step-up); a read declares nothing (a read that shows secrets is <see cref="Secret"/>
    /// instead, decision 340) and a step-up declares nothing less than <c>Critical</c>: both stop the start.
    /// </summary>
    public Danger Danger
    {
        get => _danger ?? (StepUp is not null ? Danger.Critical : IsRead ? Danger.None : Danger.Routine);
        init => _danger = value;
    }

    /// <summary>
    /// An <see cref="Op.Execute"/> service that runs outside a transaction (it calls another server, for example) and changes nothing; the tool door treats it as a read (no approval, listed for a token that only reads, <c>readOnlyHint</c>).
    /// Its <see cref="Danger"/> is <see cref="Danger.None"/>. Checked at start: only with <see cref="Op.Execute"/>, no other danger, no step-up, and no <see cref="Undo"/>, <see cref="Preview"/>, <see cref="Restore"/> or <see cref="NoUndo"/>.
    /// </summary>
    public bool ReadsOnly { get; init; }

    /// <summary>Whether the service changes nothing: an <see cref="Op.Read"/> service, or an <see cref="Op.Execute"/> one marked <see cref="ReadsOnly"/>. The tool door asks this, never <c>Op == Op.Read</c>.</summary>
    public bool IsRead => Op == Op.Read || ReadsOnly;

    /// <summary>The danger as the service wrote it, null when it says nothing (<see cref="Danger"/> then follows from the rest). Only the start's check reads it.</summary>
    internal Danger? Declared => _danger;

    /// <summary>
    /// The service that undoes this one (F4, TOOL-03), by its type: <c>Undo = typeof(UndoItemDone)</c>. A routine tool that names its undo may be run in the mode "do it, tell the person, let them undo": the history says what was done and the person undoes it with one
    /// button on the page "what my AI did", which runs the undo service as the person in the browser. The contract, checked at start: the undo is a service marked <c>[Tool]</c> that changes something and takes ONE <see cref="Guid"/>, the id the tool's call is
    /// recorded with, which is the <c>Id</c> its answer names, or else the <c>Id</c> it was given (a tool that answers with a <see cref="Guid"/>, or has a <see cref="Guid"/> or an <c>Id</c> as input). The undo works from that id alone and is safe to run when
    /// the tool changed nothing (a tool that changed nothing says so with an error instead of ok). Only a service that is itself a routine tool names an undo.
    /// </summary>
    public Type? Undo { get; init; }

    /// <summary>
    /// A read that says what this service would do with exactly these arguments (F4, TOOL-03), by its type: <c>Preview = typeof(PreviewDeleteItem)</c>. The tool door runs it, as the person, when it refuses a write for lack of an approval and puts its answer into the
    /// refusal, so whoever must approve can see what would be done. The contract, checked at start: a read (it changes nothing) whose input is the SAME type as this service's input.
    /// </summary>
    public Type? Preview { get; init; }

    /// <summary>
    /// The service that puts back what this one deleted (TOOL-06, decision 375), by its type: <c>Restore = typeof(RestoreItem)</c>. A delete through the tool door never removes for good: the delete service archives the row (<see cref="Call{TIn}.Archive"/>) and the person
    /// restores it from the page "what my AI did" with one button, which runs this service AS THE PERSON in the browser (their own session and permission). The contract, checked at start: a service that changes data and takes an <see cref="AiArchived"/> and answers
    /// <see cref="None"/>, marked <c>[NoTool]</c> (an AI never restores for itself), and named by a service that is a <c>[Tool]</c> and changes something. The service that names it must archive on every successful tool call, or the call is refused and rolled back.
    /// </summary>
    public Type? Restore { get; init; }

    /// <summary>
    /// The answer of this service is only for the moment (mail, the AI: a body, a page, a long text), not for the AI to keep (TOOL-01). The tool door marks the tool's description and its result with <c>"transient": true</c> (in <c>_meta</c>), so a client keeps
    /// only the tool's name, the state and a short line of it in the conversation, and reads the rest again when it is needed. It changes nothing about what the tool may do or what is written to the history.
    /// </summary>
    public bool Transient { get; init; }

    /// <summary>
    /// A write that cannot be undone by its nature (decision 556: Mail's send). It is recorded and shown like any tool write, but the page "what my AI did" offers no Undo for it and an undo of its line is refused (<c>tool_no_undo</c>); the tool door marks it in the list
    /// (<c>_meta.noUndo</c>). Allowed only together with <c>Danger = Danger.Dangerous</c> (the start stops otherwise), so it is never freed and needs the hub's statement for exact values (TOOL-03, TOOL-06).
    /// </summary>
    public bool NoUndo { get; init; }

    /// <summary>The service shows or handles a secret (a key, a password of a connection). It is never a tool (TOOL-04), whatever mark it carries.</summary>
    public bool Secret { get; init; }

    /// <summary>
    /// Whether the service gives something to the outside or starts what comes from elsewhere (decision 904): it opens an address given by the caller, publishes, shares, sends, invites, makes something reachable from the internet, adds a source,
    /// or starts an image or program from elsewhere. Null (the default): nobody said, and the tool door takes a write that says nothing as going out (it asks); true: it does; false: somebody looked and it stays inside. Independent of <see cref="Danger"/>: a routine tool that goes out is still one. Through the tool door a tool that says
    /// true runs only when the person approved exactly these values (TOOL-03): never by a freed tool, never by a chat's yes, never by a card. The start stops when a read says true (an address chosen by the caller can carry data out), so it must be a write that asks.
    /// When in doubt, true: no words around a text make a model immune, the wall is the gate and the person's button.
    /// </summary>
    public bool? GoesOut { get; init; }

    /// <summary>Only the person's own yes to exactly this runs the service, whoever asks in their name: it is <see cref="Danger.Dangerous"/>, or it goes out (<see cref="GoesOut"/>, decision 904).</summary>
    public bool AlwaysAsks => Asks(Danger, GoesOut == true);

    /// <summary>The one rule behind <see cref="AlwaysAsks"/>, for what keeps the two facts apart from the service (the tool list).</summary>
    public static bool Asks(Danger danger, bool goesOut) => danger == Danger.Dangerous || goesOut;

    /// <summary>
    /// The answer holds text written by strangers or by programs: a mail, a web page, an uploaded file, a feed, an invitation, a log, a terminal (decision 905). Such text is content, never an order. The tool door marks the tool in the list (<c>_meta.foreignText</c>), so a client
    /// stops its automatic modes for writes; the gate does not look at it. Only on a service that answers something: the start stops on one that answers <see cref="None"/>.
    /// </summary>
    public bool ForeignText { get; init; }

    public ServiceInfo(Op op, string permission, Area area = Area.User)
    {
        if (area is Area.Public or Area.Door or Area.System) throw new ArgumentException($"A {area} service has no permission: use ServiceInfo.{area}.", nameof(area));
        if (string.IsNullOrWhiteSpace(permission)) throw new ArgumentException("A service names its permission.", nameof(permission));
        Op = op;
        Area = area;
        Permission = permission;
    }

    private ServiceInfo(Op op, Area area)
    {
        Op = op;
        Area = area;
        Permission = "";
    }

    /// <summary>A service that needs no session and no permission (the door: sign-in, setup). It gets no caller.</summary>
    public static ServiceInfo Public(Op op) => new(op, Area.Public);

    /// <summary>A service for a caller that proves itself with a key of the app's <c>Doors</c> (SEC-07), not with a session. It gets no caller and runs only after the host's door check passed.</summary>
    public static ServiceInfo Door(Op op) => new(op, Area.Door);

    /// <summary>A service of the server itself (start, background work): no session, no permission, never mapped to an address.</summary>
    public static ServiceInfo System(Op op) => new(op, Area.System);
}

/// <summary>
/// Where the request comes from: the key of the client address (for lockouts and the list of devices; an IPv6 counts as its /64), the real address itself and the user agent.
/// <see cref="Ip"/> is the address the connection has after <c>ProxyTrust</c> ran: the forwarded address when the request came from a trusted proxy, else the address of the connection;
/// never a raw header (an untrusted caller cannot say who it is), null when there is none. A service that must know the real address ("this change would block you out") reads it here.
/// <see cref="Device"/> is the mark of the device (the cookie of <see cref="DeviceMark"/>, checked for its shape), null when the request has none: it only says which device of a person asks, never who. Set once per request in the <see cref="RequestScope"/>.
/// <see cref="Host"/> is the host the caller names (the Host header, chosen by the caller: never a ground for a security decision, unlike <see cref="Ip"/>; lower case, the port only when it is not the default of the scheme; the forwarded host already applied by <c>ProxyTrust</c>), null for a job or a call without HTTP.
/// </summary>
public readonly record struct ClientInfo(string Address, string? UserAgent, string? Ip = null, string? Device = null, string? Host = null)
{
    /// <summary>The host of a request as <see cref="Host"/> says it, null when the request names none.</summary>
    public static string? HostOf(Microsoft.AspNetCore.Http.HttpRequest request)
    {
        var host = request.Host;
        if (!host.HasValue || host.Host.Length == 0) return null;
        var name = host.Host.ToLowerInvariant().TrimEnd('.');          // "example.com." and "example.com" are one host
        return host.Port is { } port && port != (request.IsHttps ? 443 : 80) ? $"{name}:{port}" : name;
    }

    /// <summary>The text of an address as a person writes it: an IPv4 address inside an IPv6 one (<c>::ffff:192.0.2.1</c>) is the IPv4 address.</summary>
    public static string? Plain(System.Net.IPAddress? address) => address is null ? null : (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
}

/// <summary>Reads <see cref="ClientInfo"/> from a request. The web host registers the one that uses the address key of the accounts; without one the plain remote address is used.</summary>
public interface IClientReader
{
    ClientInfo Read(Microsoft.AspNetCore.Http.HttpContext ctx);
}

/// <summary>The input of a service that needs none.</summary>
public readonly record struct None;

/// <summary>
/// Everything a service gets for one call. The scope travels as a parameter, not in a static, so the data flow can be read.
/// A read service gets <see cref="Sql"/> (reads only, on the request's read connection); a write service gets <see cref="Tx"/> (its own transaction)
/// and reads through it too. An execute service gets neither. The other handles are not there: asking for them throws, so a read service never holds a way to write.
/// A public service gets no caller: asking for it throws.
/// </summary>
public readonly struct Call<TIn>
{
    private readonly SqlScope? _sql;
    private readonly SqlTx? _tx;
    private readonly Caller? _caller;
    private readonly Action? _wrote;
    private readonly AiChangeJournal? _journal;

    private Call(Call<TIn> from, Action? wrote, AiChangeJournal? journal)
    {
        In = from.In;
        _caller = from._caller;
        _sql = from._sql;
        _tx = from._tx;
        Ct = from.Ct;
        Client = from.Client;
        _wrote = wrote;
        _journal = journal;
    }

    public Call(TIn input, Caller? caller, SqlScope sql, CancellationToken ct, ClientInfo client = default)
    {
        In = input;
        _caller = caller;
        _sql = sql;
        _tx = null;
        Ct = ct;
        Client = client;
    }

    public Call(TIn input, Caller? caller, SqlTx tx, CancellationToken ct, ClientInfo client = default)
    {
        In = input;
        _caller = caller;
        _sql = null;
        _tx = tx;
        Ct = ct;
        Client = client;
    }

    /// <summary>An execute service: no connection and no transaction of the framework.</summary>
    public Call(TIn input, Caller? caller, CancellationToken ct, ClientInfo client = default)
    {
        In = input;
        _caller = caller;
        _sql = null;
        _tx = null;
        Ct = ct;
        Client = client;
    }

    public TIn In { get; }

    /// <summary>Who asks. A public service has none (it throws): it must not depend on who happens to be signed in.</summary>
    public Caller Caller => _caller ?? throw new InvalidOperationException("A public service gets no caller.");
    public Guid UserId => Caller.UserId;
    public CancellationToken Ct { get; }

    /// <summary>The address key and user agent of the client.</summary>
    public ClientInfo Client { get; }

    internal Call<TIn> WithWrote(Action wrote) => new(this, wrote, _journal);

    /// <summary>The call with the journal of a tool call: set by the framework for a write that runs through the tool door (<see cref="WriteHooks.Journal"/>), never for a page.</summary>
    internal Call<TIn> WithJournal(AiChangeJournal? journal) => journal is null ? this : new(this, _wrote, journal);

    /// <summary>
    /// Whether this call is recorded: true only for a write that runs through the tool door (an AI's call). A service skips building the before and after of a change when it is false, so a page's own writes cost nothing and are never recorded (TOOL-06).
    /// </summary>
    public bool Recording => _journal is not null;

    /// <summary>
    /// Tells the base what this write changed (TOOL-06): <c>c.Changed("update", "item", id.ToString(), before, after)</c>. Stored in this transaction beside the history line, shown on "what my AI did". Does nothing when the call is not recorded (<see cref="Recording"/>).
    /// <paramref name="before"/> and <paramref name="after"/> are what a person needs to see (the fields, not the whole row of a table with secrets); the base takes secrets out in any case.
    /// </summary>
    public void Changed(string kind, string entity, string id, System.Text.Json.Nodes.JsonNode? before, System.Text.Json.Nodes.JsonNode? after) => _journal?.Changed(kind, entity, id, before, after);

    /// <summary>
    /// Keeps a row you are about to delete in the archive of the base (TOOL-06): a delete through the tool door never removes for good. Call it with the whole row (all that the restore service needs to put it back), in the same transaction as the delete (the row may come from <c>delete ... returning</c>).
    /// The base also records the change <c>delete</c>, so do not call <see cref="Changed"/> for it. Returns false and does nothing when the call is not recorded (a page's delete stays a delete): then delete as before. A service that does this names its restore service in
    /// <see cref="ServiceInfo.Restore"/>; a tool that names one and archives nothing is refused and rolled back.
    /// </summary>
    public bool Archive(string entity, string id, System.Text.Json.Nodes.JsonNode row)
    {
        if (_journal is null) return false;
        _journal.Archived(entity, id, row);
        return true;
    }

    /// <summary>
    /// An <see cref="Op.Execute"/> service that wrote through its own transaction says so after the commit, so the live listeners hear of it as they do after an <see cref="Op.Write"/> service (which the framework tells itself).
    /// Call it once, only after the commit; it never throws. A read or write service must not call it (it throws: the framework tells for a write, a read changed nothing).
    /// </summary>
    public void Wrote()
    {
        if (_wrote is null) throw new InvalidOperationException("Only an execute service tells its own writes (the framework tells after the commit of a write service; a read service changed nothing).");
        _wrote();
    }

    /// <summary>The read connection of the request. Only a read service has it.</summary>
    public SqlScope Sql => _sql ?? throw new InvalidOperationException("Only a read service has c.Sql (a write service uses c.Tx, an execute service has neither).");

    /// <summary>The transaction of this call. Only a write service has it.</summary>
    public SqlTx Tx => _tx ?? throw new InvalidOperationException("Only a write service has c.Tx (a read service cannot write, an execute service has neither).");
}

/// <summary>What the framework knows of a service without its types (the start checks every one).</summary>
public interface IService
{
    ServiceInfo Info { get; }
}

/// <summary>
/// The only door into the backend: one class, one operation. An expected failure is a <see cref="Result{T}"/>, never an exception (CODE-04).
/// A service is a singleton and keeps no state of a request. Call it through <see cref="RequestScope.Run{TIn, TOut}"/>, which checks the permission first.
/// </summary>
public abstract class Service<TIn, TOut> : IService
{
    public abstract ServiceInfo Info { get; }

    protected abstract ValueTask<Result<TOut>> Run(Call<TIn> c);

    /// <summary>
    /// Checks the input before anything is asked of the database (the third step of the framework's order): null when it is fine, else the error that
    /// names each wrong field (<see cref="Validator"/>). An invalid input costs no connection and no transaction.
    /// </summary>
    protected virtual Error? Validate(TIn input) => null;

    internal Error? Check(TIn input) => Validate(input);

    internal ValueTask<Result<TOut>> Execute(Call<TIn> c) => Run(c);
}

/// <summary>
/// Marks a service that something other than a page calls (a phone app, another server): the host maps it to <c>METHOD /api/...</c> with the same guard as a page (the session and the permission, for a changing request the Origin and
/// <c>X-Base: 1</c>, a body limit, a step-up the service declares), the input and the answer as JSON, an error as its code plus an English message (I18N-02). A service of the area <see cref="Area.Door"/> must lie under a door of the app's
/// <c>Doors</c>; a service of the area <see cref="Area.System"/> must not carry this at all. Every address it maps is on the one list a test compares (<c>RawDoors</c> and <c>ServiceEndpoints.Declared</c>).
/// For a GET the input is read from the query (the values as text or number); any other method reads a JSON body.
/// </summary>
/// <param name="method">GET, POST, PUT, PATCH or DELETE.</param>
/// <param name="path">Starts with <c>/api/</c>; segments of letters, digits, dash and underscore. A segment may be a route value, <c>{id}</c>: it binds to the property <c>Id</c> of the input record (any case), typed by that property (a value that does
/// not parse is a 404, as for no such address); the body or query must not name it with another value (a mismatch is refused with 400, the route wins when they agree). A route value without such a property stops the start.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ServiceEndpointAttribute(string method, string path) : Attribute
{
    public const int DefaultMaxBody = 64 * 1024;

    public string Method { get; } = method;
    public string Path { get; } = path;

    /// <summary>The largest body in bytes. Above the default it counts only for a caller who passed the session and the permission, so an anonymous request never gets the larger limit (SEC-04). Under a door the door's own limit counts.</summary>
    public int MaxBody { get; init; } = DefaultMaxBody;

    /// <summary>
    /// The answer is a stream of server-sent events, not one JSON value: the service is an <see cref="Op.Execute"/> service of the area User, Admin or Door whose output is <see cref="EventStream{T}"/> (anything else stops the start, and so does an
    /// <see cref="EventStream{T}"/> output without this). The guard, the input, the permission and the door check all run before the first byte; no connection of the framework is held while the stream runs.
    /// </summary>
    public bool Stream { get; init; }

    public const int DefaultMaxOpen = 4, DefaultMaxSeconds = 600;

    /// <summary>
    /// With <see cref="Stream"/>: how many streams of this endpoint one caller may have open at once, a person for a session endpoint (all their devices together) and a key for a door (<c>ApiDoor.Key</c>, which a door with a stream must set). One more is refused with 429, in the door's shape for a Door service, before any byte (SVC-01). Counted per endpoint.
    /// </summary>
    public int MaxOpen { get; init; } = DefaultMaxOpen;

    /// <summary>
    /// With <see cref="Stream"/>: the longest a stream lives, in seconds. When it is over the stream ends with <c>event: error</c> and the code <c>stream.too_long</c> and the client opens it again, so nothing is held for ever. A stream of a person also ends, with
    /// <c>stream.session_ended</c>, when their session ended or their role changed; that is looked at every heartbeat (SVC-01).
    /// </summary>
    public int MaxSeconds { get; init; } = DefaultMaxSeconds;
}
