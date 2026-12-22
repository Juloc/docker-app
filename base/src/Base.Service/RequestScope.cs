using Base.Core;
using Base.Data;

namespace Base.Service;

/// <summary>
/// Work done inside the transaction of ONE write service of a request, set through <see cref="RequestScope.NextWrite"/> (decision 352). <see cref="Before"/> runs after the check that the session or token still holds (AUTH-12) and before the service: an <see cref="Error"/> it returns
/// is the result of the call, the service does not run and the transaction is rolled back. <see cref="Journal"/> is what the service records through <see cref="Call{TIn}.Changed"/> and <see cref="Call{TIn}.Archive"/> (TOOL-06); <see cref="After"/> runs when the service succeeded and before the commit, with the caller and the service's output; when it throws, the whole write is rolled back.
/// </summary>
public sealed record WriteHooks(Func<SqlTx, Caller, object?, CancellationToken, ValueTask>? After = null, Func<SqlTx, Caller, CancellationToken, ValueTask<Error?>>? Before = null, AiChangeJournal? Journal = null);

/// <summary>
/// One per request, made by the framework (scoped in DI). It resolves the caller once, owns the request's read scope and counts what the request
/// asked for. Pages and the JSON door both call services through it, so both are checked and counted the same way.
/// The order of a call: the caller, the permission (in memory), the input, the press of a critical step, then a read on the one read connection or a write in its own transaction.
/// </summary>
public sealed class RequestScope(DataSources data, ICallerReader callers, ISessionGate gate, Permissions permissions, WriteNotifier? notifier = null, PersonRequestNotifier? personRequests = null) : IAsyncDisposable
{
    private bool _resolved;

    public Caller? Caller { get; private set; }

    /// <summary>The new value of the session cookie when the session was renewed while the caller was read; the page pipeline sends it back.</summary>
    public string? NewSessionToken { get; private set; }

    /// <summary>The address key and user agent of the client, set once when the request starts (see <see cref="IClientReader"/>).</summary>
    public ClientInfo Client { get; private set; }

    public void SetClient(ClientInfo client) => Client = client;

    public SqlScope Sql { get; } = new(data.Read);
    public int ServiceCalls { get; private set; }

    /// <summary>
    /// What the request asked through connections of its own that the framework did not open: an <see cref="Op.Execute"/> service that takes a connection from the data sources, or any code that does while the request runs (PERF-02).
    /// Counted by <see cref="RequestDb"/> in every pool, so a page cannot hide its database work in a service that is exempt from the trip budget.
    /// </summary>
    public DbCounter Foreign { get; } = new();

    /// <summary>
    /// What the renewal of the session did while the caller was read (a rare extra: every 10 minutes of a person's use at most). Counted and shown (<c>rtrips</c> in <c>X-Base-Counts</c>), but not part of <see cref="Trips"/>, <see cref="Statements"/>
    /// or <see cref="ForeignConnections"/>, so a page's budget and the budget test do not see it.
    /// </summary>
    public DbCounter Renewal { get; } = new();

    /// <summary>
    /// What this request paid to refill a cache that is shared by many requests and ran out just now (the guided setup's view of a person, every 30 seconds at most). The page happened to find it empty, so the trips are not its own:
    /// counted and shown (the header <c>X-Base-Refill</c>, only when there was any), but not part of <see cref="Trips"/>, <see cref="Statements"/> or <see cref="ForeignConnections"/>, so a page's budget and the budget test count the same on every run.
    /// Enter it with <see cref="RequestDb.Enter"/> around the refill only (and put the previous counter back).
    /// </summary>
    public DbCounter Refill { get; } = new();

    /// <summary>Trips and statements of the read connection plus those of foreign connections: what the page really asked. The write transactions are counted apart.</summary>
    public int Trips => Sql.Trips + Foreign.Trips;
    public int Statements => Sql.Statements + Foreign.Statements;

    /// <summary>Connections of foreign code that ran a statement (see <see cref="Foreign"/>).</summary>
    public int ForeignConnections => Foreign.Connections;

    /// <summary>Every connection the request took from a pool: the read connection (each time), one per write transaction and the foreign ones.</summary>
    public int Connections => Sql.Opened + WriteTransactions + Foreign.Connections + Renewal.Connections + Refill.Connections;
    private int WriteTransactions { get; set; }

    /// <summary>
    /// Makes this request the one whose database work is counted from here on in the current async flow (and the flows it starts). The host calls it at the start of a request;
    /// <see cref="Run{TIn, TOut}"/> does it again, so a service called from anywhere is counted to its request.
    /// </summary>
    public void Enter() => RequestDb.Enter(Foreign);
    public TimeSpan DbTime => Sql.DbTime;

    /// <summary>Trips and statements of the write transactions of this request (each write call has its own; see <see cref="SqlTx"/>).</summary>
    public int WriteTrips { get; private set; }
    public int WriteStatements { get; private set; }

    /// <summary>
    /// The caller of the session token; asked once, the answer is kept. No token means no caller and no trip. <paramref name="renew"/> says this request may give the session a new cookie (<see cref="NewSessionToken"/>):
    /// only a top-level page load passes true (decision 750), because only its answer surely carries the cookie to the browser; a stream, a door, a frame or a post never renews (they still move <c>last_seen</c>).
    /// </summary>
    public async ValueTask<Caller?> ResolveCallerAsync(string? sessionToken, CancellationToken ct, bool renew = false)
    {
        if (_resolved) return Caller;
        _resolved = true;
        if (string.IsNullOrEmpty(sessionToken)) return null;
        // a renewal of the session (the cookie is due, or last_seen is stale) runs on a connection of its own while the caller is read; it is counted apart (Renewal), never against the page's budget
        var before = RequestDb.Enter(Renewal);
        CallerRead read;
        try { read = await callers.ReadAsync(Sql, sessionToken, renew, ct); }
        finally { RequestDb.Enter(before); }
        Caller = read.Caller;
        NewSessionToken = read.NewToken;
        return Caller;
    }

    /// <summary>
    /// Gives this request the caller a way in other than the session cookie made: the tool door's access token (1.3, SEC-07, TOOL-02). Only the tool door calls it, once, before anything else asked for the caller; a request whose caller was already looked at
    /// (<see cref="ResolveCallerAsync"/>) refuses it, so a request is never two people. A caller that did not come in a browser (<see cref="Via"/> is not <see cref="Via.Browser"/>) is no visit of the person: <see cref="PersonRequestNotifier"/> is not told.
    /// </summary>
    public void UseCaller(Caller caller)
    {
        if (_resolved) throw new InvalidOperationException("The caller of this request was already read.");
        _resolved = true;
        Caller = caller;
    }

    private string? _pressed;

    /// <summary>
    /// The page pipeline calls this when the post of a form carried the purpose of a step in <see cref="StepUpRule.ButtonField"/> together with the session's form token from the own origin (decision 465, AUTH-15): the button of that form is then the confirmation of a
    /// step with that purpose, in this request only. Only a person's browser session can press: a token and the hub's statement never confirm (the request is left as it is). Nothing is written to the session, so nothing stands for another step or for a later request.
    /// </summary>
    internal void ConfirmByButton(string purpose) { if (Caller is { Via: Via.Browser }) _pressed = purpose; }

    /// <summary>Set by the host once the check of an <c>ApiDoor</c> passed for this request: only then does a service of the area <see cref="Area.Door"/> run. A page never sets it.</summary>
    public bool DoorPassed { get; private set; }

    public void MarkDoorPassed() => DoorPassed = true;

    /// <summary>
    /// Whether the session of this request's caller still holds and the person still has the role the request started with (the check of AUTH-12), looked at again now in a short transaction that writes nothing: for an answer that lasts (a stream) so a person who signed out or was blocked
    /// is not served until it ends. Always true when there is no caller (a door). It is not counted in the request's trips: a stream holds no connection while it waits, and this one is open for a moment.
    /// </summary>
    public async ValueTask<bool> CallerStillHoldsAsync(CancellationToken ct)
    {
        if (Caller is not { } caller) return true;
        await using var tx = await SqlTx.BeginAsync(data.Write, ct);
        try { return await gate.HoldsAsync(tx, caller, ct); }
        finally { await tx.RollbackAsync(); }
    }

    /// <summary>
    /// What the NEXT <see cref="Run{TIn, TOut}"/> of this request does inside the transaction of a write service (1.3, decision 352): the tool door sets it just before it runs a tool, so the history line of the call commits or rolls back WITH the change
    /// (a change whose line failed is never half done). Taken by the next call to <see cref="Run{TIn, TOut}"/> whatever that is and then cleared; a service that is no <see cref="Op.Write"/> does not use it. Never set by a page.
    /// </summary>
    public WriteHooks? NextWrite { get; set; }

    public bool Allows(string permission) => Caller is { } c && permissions.Has(c.Role, permission);

    public ValueTask<Result<TOut>> Run<TIn, TOut>(Service<TIn, TOut> service, TIn input, CancellationToken ct)
    {
        var info = service.Info;
        var hooks = NextWrite;                          // for this call only
        NextWrite = null;
        // a public service needs no session and gets no caller, whoever happens to be signed in; a door service runs only behind the check of its door; any other one needs the caller and the permission (in memory)
        Caller? caller = null;
        if (info.Area == Area.Door && !DoorPassed) return ValueTask.FromResult<Result<TOut>>(Error.Unauthorized());
        if (info.Area is Area.User or Area.Admin)
        {
            if (Caller is not { } known) return ValueTask.FromResult<Result<TOut>>(Error.Unauthorized());
            if (!permissions.Has(known.Role, info.Permission)) return ValueTask.FromResult<Result<TOut>>(Error.Forbidden());
            // the input is checked first (as in 0.x, and it is pure: no database, no side effect), so a wrong input is told as wrong and never asks for a proof
            if (service.Check(input) is { } wrong) return ValueTask.FromResult<Result<TOut>>(wrong);
            // a critical step runs only when the button of the form of THIS post is the confirmation of exactly this step (decision 465, AUTH-15): a browser session, the form token and the own origin were checked by the pipeline;
            // the press is good for exactly ONE call: it is taken here, before the call starts, and given back only if that call fails. Without it the call is refused before anything is read or written, and the page answers "Really?" (decision 762)
            if (info.StepUp is { } purpose)
            {
                if (known.Via != Via.Browser || _pressed != purpose)
                    return ValueTask.FromResult<Result<TOut>>(StepUpRule.Needed(purpose));
                _pressed = null;
                return RunPressed(service, input, known with { PressedFor = purpose }, hooks, purpose, ct);
            }
            caller = known;
        }
        else if (service.Check(input) is { } invalid) return ValueTask.FromResult<Result<TOut>>(invalid);
        return Dispatch(service, input, caller, hooks, ct);
    }

    /// <summary>
    /// A step whose button was its confirmation (decision 465): the step runs with a caller that carries the press for this one call, and the history line <c>stepup.confirmed</c> with the purpose is written in the step's own transaction for a write, else after the step
    /// returned Ok (a step that was refused, by the rights re-read (AUTH-12) or by the service itself, leaves no line). The press was taken by <see cref="Run{TIn, TOut}"/> before the call: when the call is refused or fails it is given back.
    /// </summary>
    private async ValueTask<Result<TOut>> RunPressed<TIn, TOut>(Service<TIn, TOut> service, TIn input, Caller caller, WriteHooks? hooks, string purpose, CancellationToken ct)
    {
        Result<TOut> result;
        try { result = await Dispatch(service, input, caller, hooks, ct); }
        catch
        {
            _pressed = purpose;
            throw;
        }
        if (!result.Ok) _pressed = purpose;
        // the step has run: whatever the history line does now, the press is not given back (it was used)
        else if (service.Info.Op != Op.Write) await gate.RecordPressAsync(null, caller, Client.Address, ct);
        return result;
    }

    private ValueTask<Result<TOut>> Dispatch<TIn, TOut>(Service<TIn, TOut> service, TIn input, Caller? caller, WriteHooks? hooks, CancellationToken ct)
    {
        var info = service.Info;
        ServiceCalls++;
        // the flow that starts here carries this request's counter, whatever opened the scope (an async method started below keeps what was set before its first await)
        var before = RequestDb.Enter(Foreign);
        try
        {
            return info.Op switch
            {
                Op.Write => RunWrite(service, input, caller, hooks, ct),
                Op.Execute when info.ReadsOnly => RunReadsOnly(service, input, caller, ct),
                Op.Execute => service.Execute(new Call<TIn>(input, caller, ct, Client).WithWrote(() => PublishWrite(service.GetType(), caller))),
                _ => service.Execute(new Call<TIn>(input, caller, Sql, ct, Client)),
            };
        }
        finally { RequestDb.Enter(before); }
    }

    /// <summary>
    /// A service marked <see cref="ServiceInfo.ReadsOnly"/>: it never tells a write (<c>c.Wrote()</c> throws) and its statements are watched (<see cref="RequestDb.EnterReadsOnly"/>); one that looks like a write outside <see cref="RequestDb.Audit"/> is stopped before it is sent,
    /// the answer is the error <c>reads_only_wrote</c> (also when the service swallowed the exception) and <see cref="ReadsOnlyWrote"/> says so (the door logs it).
    /// </summary>
    private async ValueTask<Result<TOut>> RunReadsOnly<TIn, TOut>(Service<TIn, TOut> service, TIn input, Caller? caller, CancellationToken ct)
    {
        var watch = RequestDb.EnterReadsOnly();
        try
        {
            var result = await service.Execute(new Call<TIn>(input, caller, ct, Client).WithWrote(() => throw new InvalidOperationException("A ReadsOnly service never writes, so it never tells a write.")));
            if (watch.WriteCount == 0) return result;
        }
        catch (Exception) when (watch.WriteCount > 0) { }          // the stopped statement, however the service wrapped it: the answer below says it
        ReadsOnlyWrote++;
        return new Error(ErrorKind.Failed, ReadsOnlyWroteCode, "A service that only reads wanted to run a statement that looks like a write; it was stopped.");
    }

    /// <summary>The code of the answer of a ReadsOnly service that wrote.</summary>
    public const string ReadsOnlyWroteCode = "reads_only_wrote";

    /// <summary>How many calls of this request were a ReadsOnly service that wrote.</summary>
    public int ReadsOnlyWrote { get; private set; }

    /// <summary>Tells the live listeners that a write committed (the same news the framework sends after a <see cref="Op.Write"/> service): for an <see cref="Op.Execute"/> service that wrote through its own transaction, called as <c>c.Wrote()</c> after its commit.</summary>
    private void PublishWrite(Type service, Caller? caller) => notifier?.Publish(new WriteDone(service, caller?.UserId));

    /// <summary>
    /// One call, one transaction: begin, check that the session and the role still hold (AUTH-12; a public service has no session to check), run the service,
    /// then commit on a success and roll back on an error result or an exception.
    /// </summary>
    private async ValueTask<Result<TOut>> RunWrite<TIn, TOut>(Service<TIn, TOut> service, TIn input, Caller? caller, WriteHooks? hooks, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(data.Write, ct);
        WriteTransactions++;
        try
        {
            Result<TOut> result;
            if (caller is not null && !await gate.HoldsAsync(tx, caller, ct)) result = Error.Unauthorized();
            else
            {
                // a press (decision 465) is the confirmation of this call: its history line commits or rolls back with the step
                if (caller is { PressedFor: not null }) await gate.RecordPressAsync(tx, caller, Client.Address, ct);
                if (caller is not null && hooks?.Before is { } before && await before(tx, caller, ct) is { } refused) result = refused;
                else
                {
                    result = await service.Execute(new Call<TIn>(input, caller, tx, ct, Client).WithJournal(hooks?.Journal));
                    // what the caller of this call wants written with the change, in the same transaction (an exception here rolls the change back too)
                    if (result.Ok && caller is not null && hooks?.After is { } after) await after(tx, caller, result.Value, ct);
                }
            }
            if (result.Ok) { await tx.CommitAsync(ct); PublishWrite(service.GetType(), caller); }
            else await tx.RollbackAsync();
            return result;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
        finally
        {
            WriteTrips += tx.Trips;
            WriteStatements += tx.Statements;
        }
    }

    /// <summary>
    /// The end of the request (the host disposes the scope after the answer has gone out): tells <see cref="PersonRequestNotifier"/> that a signed-in person's request was answered. The hand-over is a write into a bounded queue, never awaited,
    /// and guarded by its own try, so nothing the hook does can fail or slow the request.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        if (Caller is { Via: Via.Browser } person && personRequests is not null)
        {
            try { personRequests.Publish(new PersonRequest(person.UserId, Client)); }
            catch { /* the hook must never fail the request */ }
        }
        return Sql.DisposeAsync();
    }
}
