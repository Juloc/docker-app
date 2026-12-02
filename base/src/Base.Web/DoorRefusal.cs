using System.Text.Json;
using Base.Core;

namespace Base.Web;

/// <summary>
/// How the refusals of an own door are written (SEC-07). The status of a refusal is always the guard's (<see cref="Error.Status"/>, plus <c>Retry-After</c>); the BODY is base's error shape (<see cref="HttpErrors"/>) unless the door
/// carries a writer (<see cref="ApiDoor.Refuse"/>), which shapes it in the app's own contract. A writer runs against a buffer: whatever it writes goes out only when it returns, so a writer that throws never leaves half a body
/// behind, and the answer is then the refusal in base's shape (a failing writer is never a pass and never a 500 with details; it is logged by its exception type alone).
/// </summary>
internal static class DoorRefusal
{
    public static async Task WriteAsync(HttpContext ctx, ApiDoor? door, Error error)
    {
        if (door?.Refuse is not { } writer) { await HttpErrors.WriteAsync(ctx, error); return; }
        var response = ctx.Response;
        var original = response.Body;
        var buffer = new MemoryStream();
        try
        {
            response.Body = buffer;
            response.StatusCode = error.Status;
            if (error.RetryAfter > 0) response.Headers.RetryAfter = error.RetryAfter.ToString();
            await writer(ctx, error);
            response.Body = original;
            response.StatusCode = error.Status;               // the status is the guard's: the writer shapes the body
            if (buffer.Length > 0)
            {
                response.ContentLength = buffer.Length;
                buffer.Position = 0;
                await buffer.CopyToAsync(original, ctx.RequestAborted);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            response.Body = original;
            ctx.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("Base.Web.DoorRefusal")
                .LogWarning("The refusal writer of the door '{Door}' failed ({Type}); the refusal is answered in the shape of the base.", door.Prefix, e.GetType().Name);
            response.Headers.Remove("Content-Length");
            response.Headers.Remove("Content-Encoding");
            await HttpErrors.WriteAsync(ctx, error);
        }
        finally { response.Body = original; }
    }
}
