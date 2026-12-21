using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>
/// Writes a service's <see cref="IEventStream"/> as <c>text/event-stream</c> (the answer of a <c>[ServiceEndpoint(..., Stream = true)]</c>). It runs AFTER the whole guard of the endpoint and the service's own <c>Run</c> have answered, so nothing was written yet
/// when a refusal is still possible. A comment line opens the stream, then every item goes out as one event and is flushed at once; a comment every <see cref="LiveOptions.Heartbeat"/> keeps a proxy from closing a quiet stream; <c>Cache-Control: no-store</c> and
/// <c>X-Accel-Buffering: no</c> keep it from being kept or held back, and the response is never compressed (the MIME type <c>text/event-stream</c> is not on the compressible list, and the buffering of the response is switched off). The client leaving
/// (<c>RequestAborted</c>) cancels the enumeration. It ends with <c>event: done</c> (the number of items), or with <c>event: error</c> when the enumeration fails; the status is 200 by then and cannot change. A request has no headers after its first byte, so the
/// counts of the request (<c>X-Base-Counts</c>) cannot go there: they are written to the server log when the stream ends (decision 343).
/// A stream has a longest life (<c>MaxSeconds</c> of its endpoint): when it is over the stream ends with <c>event: error</c> and <c>stream.too_long</c>. The stream of a person also ends with <c>stream.session_ended</c> when their session ended or their role changed;
/// that is looked at every heartbeat, also while items keep coming (decision 344).
/// </summary>
internal static class EventStreamWriter
{
    /// <summary>How long a producer that ignores the cancellation of a left client is waited for before it is let go (and disposed when it finally returns).</summary>
    internal static TimeSpan Grace { get; set; } = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan WriteFloor = TimeSpan.FromSeconds(2);

    internal static readonly Error TooLong = new(ErrorKind.Failed, "stream.too_long", "The stream reached its time limit.");
    internal static readonly Error SessionEnded = new(ErrorKind.Unauthorized, "stream.session_ended", "The session ended.");

    public static async Task WriteAsync(HttpContext ctx, RequestScope scope, IEventStream stream, string path, TimeSpan maxAge, bool checkSession, IDisposable? place = null)
    {
        var response = ctx.Response;
        var ct = ctx.RequestAborted;
        var services = ctx.RequestServices;
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("Base.Web.EventStream");
        var heartbeat = services.GetService<LiveOptions>()?.Heartbeat ?? new LiveOptions().Heartbeat;
        var started = Stopwatch.GetTimestamp();
        var lastCheck = started;
        using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);          // ends with the stream, so a producer that waits is told to stop when WE end it (too long, session ended)

        // the reasons this stream ends by itself: too old, or (a person's) its session ended; the session is looked at once per heartbeat at most
        async ValueTask<Error?> EndReasonAsync(bool heartbeatDue = false)
        {
            if (Stopwatch.GetElapsedTime(started) >= maxAge) return TooLong;
            if (!checkSession || (!heartbeatDue && Stopwatch.GetElapsedTime(lastCheck) < heartbeat)) return null;
            lastCheck = Stopwatch.GetTimestamp();
            return await scope.CallerStillHoldsAsync(ct) ? null : SessionEnded;
        }

        // every write is bounded by the time the stream has left (and by one heartbeat): a client that stops reading cannot hold a blocked write past MaxSeconds (a socket buffer that is full blocks it, and a token that nobody cancels would wait for ever)
        // the last frame (done or error) has the floor of its own: the stream's time may be over just then (stream.too_long), and with the rest of it (a millisecond) a busy moment would drop the frame that says why the stream ends
        async Task Put(string text, bool last = false)
        {
            var left = last ? WriteFloor : maxAge - Stopwatch.GetElapsedTime(started);
            using var bound = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bound.CancelAfter(Min(heartbeat > WriteFloor ? heartbeat : WriteFloor, left));          // one heartbeat (never less than a couple of seconds, so a slow moment is no fault), and never past the end of the stream
            try { await WriteAsync(response, text, bound.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // the bound ran out: at the end of the stream's time (a heartbeat or a frame just before the limit had almost no time left) the stream ends as too long and says so; otherwise the client did not read
                if (!last && Stopwatch.GetElapsedTime(started) >= maxAge - TimeSpan.FromMilliseconds(50)) throw new EventStreamException(TooLong);
                throw new IOException("The client did not read the stream in time.");
            }
        }

        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/event-stream; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Accel-Buffering"] = "no";            // a proxy in front must not hold the events back
        ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        var items = 0;
        var outcome = "done";
        IAsyncEnumerator<object?>? en = null;
        Task<bool>? pending = null;
        try
        {
            await Put(": ready\n\n");
            en = stream.Boxed(run.Token).GetAsyncEnumerator(run.Token);
            try
            {
                while (true)
                {
                    pending ??= en.MoveNextAsync().AsTask();
                    using var beat = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var tick = Task.Delay(Min(heartbeat, maxAge - Stopwatch.GetElapsedTime(started)), beat.Token);
                    var first = await Task.WhenAny(pending, tick);
                    if (first != pending)
                    {
                        ct.ThrowIfCancellationRequested();
                        // a quiet stream looks at its session at every heartbeat
                        if (await EndReasonAsync(heartbeatDue: true) is { } why) throw new EventStreamException(why);
                        await Put(": ping\n\n");
                        continue;
                    }
                    await beat.CancelAsync();
                    var more = await pending;
                    pending = null;
                    if (!more) break;
                    await Put(Frame(en.Current));
                    items++;
                    if (await EndReasonAsync() is { } ended) throw new EventStreamException(ended);
                }
                if (stream.SendDone) await Put(FrameOf(new SseEvent("done", "{\"items\":" + items.ToString(CultureInfo.InvariantCulture) + "}")), last: true);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { outcome = "aborted"; }          // the client left (while waiting, or while a frame was written)
            catch (IOException) { outcome = "aborted"; }
            catch (Exception e)
            {
                outcome = "error";
                var error = e is EventStreamException known ? known.Error : new Error(ErrorKind.Failed, "stream.failed", "The stream failed.");
                if (e is not EventStreamException) log?.LogWarning(e, "The stream {Path} failed after {Items} items.", path, items);
                string data;
                try { data = stream.ErrorData is { } shape ? shape(error) : JsonSerializer.Serialize(new ErrorBody(error.Code, error.Message, error.Fields), WebJson.Default.ErrorBody); }
                catch { data = "{\"error\":\"stream.failed\",\"message\":\"The stream failed.\"}"; }          // the app's shaping of an error never ends the stream without one
                try { await Put(FrameOf(new SseEvent("error", data)), last: true); }
                catch (Exception w) when (w is OperationCanceledException or IOException) { outcome = "aborted"; }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException) { outcome = "aborted"; }          // the client left before the first frame
        finally
        {
            await run.CancelAsync();
            if (en is not null) await EndAsync(en, pending, log, path, place);
            else place?.Dispose();
            // the counts of the request cannot go in a header after the first byte: they go to the log (what the framework took for this request; a stream is an Execute service, so it holds no connection of the framework)
            log?.LogInformation("Stream {Path} {Outcome}: items={Items} ms={Ms} calls={Calls} trips={Trips} statements={Statements} fconns={Fconns} held={Held}",
                path, outcome, items, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, scope.ServiceCalls, scope.Trips, scope.Statements, scope.ForeignConnections, scope.Sql.Holds);
        }

        string Frame(object? item)
        {
            if (item is SseEvent e) return FrameOf(e);
            return FrameOf(new SseEvent(null, stream.Data(item, ServiceEndpoints.Json)));
        }
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => b <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : a < b ? a : b;

    /// <summary>
    /// Disposes the enumerator when no call to it is pending (an enumerator must not be disposed while one is). A producer that ignores the cancellation of a client that left is waited for a few seconds and then let go: it is disposed when it comes back.
    /// </summary>
    private static async Task EndAsync(IAsyncEnumerator<object?> en, Task<bool>? pending, ILogger? log, string path, IDisposable? place)
    {
        if (pending is { IsCompleted: false } p)
        {
            await Task.WhenAny(p, Task.Delay(Grace));
            if (!p.IsCompleted)
            {
                log?.LogWarning("The producer of the stream {Path} ignores the cancellation of a client that left.", path);
                _ = DisposeWhenDoneAsync(en, p, place);          // the caller's place stays taken until the producer really ends: a producer that is deaf cannot be multiplied by opening streams
                return;
            }
        }
        try { await en.DisposeAsync(); } catch (Exception e) { log?.LogWarning("Ending the producer of the stream {Path} failed ({Type}).", path, e.GetType().Name); }
        finally { place?.Dispose(); }
    }

    private static async Task DisposeWhenDoneAsync(IAsyncEnumerator<object?> en, Task pending, IDisposable? place)
    {
        try
        {
            try { await pending; } catch { /* cancelled or failed: nothing to tell anybody */ }
            try { await en.DisposeAsync(); } catch { /* the same */ }
        }
        finally { place?.Dispose(); }
    }

    private static async Task WriteAsync(HttpResponse response, string text, CancellationToken ct)
    {
        await response.WriteAsync(text, Encoding.UTF8, ct);
        await response.Body.FlushAsync(ct);
    }

    /// <summary>The wire form of one event: its name when it has one, and its data one <c>data:</c> line per line of text (a line break in data must not end the event).</summary>
    internal static string FrameOf(SseEvent e)
    {
        var b = new StringBuilder();
        if (e.Name is { } name)
        {
            if (name.Length == 0 || name.Any(c => c is '\r' or '\n' or ':')) throw new InvalidOperationException("An event name is plain text without a line break or a colon.");
            b.Append("event: ").Append(name).Append('\n');
        }
        foreach (var line in e.Data.Split('\n')) b.Append("data: ").Append(line.TrimEnd('\r')).Append('\n');
        return b.Append('\n').ToString();
    }
}
