using System.Text.Json;
using Base.Core;

namespace Base.Web;

/// <summary>The one shape of every failed answer of the API: a stable code the browser translates, an English message, and the wrong fields (I18N-02).</summary>
public sealed record ErrorBody(string Error, string Message, IReadOnlyDictionary<string, string>? Fields = null, int? RetryAfter = null);

public static class HttpErrors
{
    public static async Task WriteAsync(HttpContext ctx, Error error)
    {
        ctx.Response.StatusCode = error.Status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        if (error.RetryAfter > 0) ctx.Response.Headers.RetryAfter = error.RetryAfter.ToString();
        var body = new ErrorBody(error.Code, error.Message, error.Fields, error.RetryAfter > 0 ? error.RetryAfter : null);
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(body, WebJson.Default.ErrorBody));
    }

    /// <summary>An <see cref="Error"/> as the answer of an endpoint.</summary>
    public static IResult ToHttp(this Error error) => new ErrorResult(error);

    /// <summary>The value as JSON when the result is fine, else the error.</summary>
    public static IResult ToHttp<T>(this Result<T> result, Func<T, IResult> ok) => result.Ok ? ok(result.Value) : new ErrorResult(result.Error!);

    public static IResult ToHttp(this Result result) => result.Ok ? Results.NoContent() : new ErrorResult(result.Error!);

    private sealed class ErrorResult(Error error) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext) => WriteAsync(httpContext, error);
    }
}
