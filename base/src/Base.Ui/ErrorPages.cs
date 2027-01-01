using System.Buffers;
using System.Globalization;
using Base.Core;
using Base.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Base.Ui;

/// <summary>
/// The answers of the base to something that went wrong (403, 404, 413, 429, 500, and the few others), in the look of <c>stateCard()</c> of 0.x: one card in the middle of an empty page, a mark, one
/// sentence, a way back to the start. They replace the plain short texts of the first steps for a browser (an <c>Accept</c> that names <c>text/html</c>); the status codes stay. A request that does not take
/// HTML keeps the plain text. Never a stack trace and never the message of an exception: the page says only what a person can use.
/// </summary>
public sealed class ErrorPages(TextCatalog texts, Assets assets, ShellInfo? shell, AppId? app = null)
{
    /// <summary>Whether this client takes a page: the <c>Accept</c> of a browser names <c>text/html</c>.</summary>
    public static bool Wants(HttpRequest request) => PageDocument.AcceptsHtml(request);

    public Task WriteAsync(HttpContext ctx, Error error, Caller? caller = null) => WriteAsync(ctx, error.Status, error.RetryAfter, error.Message, caller);

    /// <summary>
    /// Answers with this status: a page for a browser, else <paramref name="plain"/> as text (the status and a short line). <paramref name="retryAfter"/> is the wait of a 429, in seconds.
    /// </summary>
    public async Task WriteAsync(HttpContext ctx, int status, int retryAfter, string plain, Caller? caller = null)
    {
        var response = ctx.Response;
        response.StatusCode = status;
        response.Headers.CacheControl = "no-store";
        if (retryAfter > 0) response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        if (!PageDocument.AcceptsHtml(ctx.Request))
        {
            response.ContentType = "text/plain; charset=utf-8";
            await response.WriteAsync($"{status} {plain}", ctx.RequestAborted);
            return;
        }

        caller ??= await SignedInAsync(ctx);
        // "again" only where asking again for the same address can help: a page that was only read, and a fault that passes
        var again = HttpMethods.IsGet(ctx.Request.Method) && (status == 429 || status >= 500);
        await WriteCardAsync(ctx, status, "error." + ErrorCard.Look(status).Key + ".title", new ErrorCard(status, retryAfter) { Retry = again }, caller);
    }

    /// <summary>
    /// One card in the middle of an empty page, as the answers above: for a door that must say something in the app's look and is no page (the frame's way to a provider, decision 1054). Status 200 unless named; never kept.
    /// </summary>
    public async Task WriteCardAsync(HttpContext ctx, int status, string titleKey, IComponent card, Caller? caller = null)
    {
        var response = ctx.Response;
        response.StatusCode = status;
        response.Headers.CacheControl = "no-store";
        // the same order as a page (PageHost): the person's choice, else what this device used before signing out (decision 553), else what the browser asks for
        var chosen = caller?.Language ?? (app is null ? null : Cookies.LanguageValue(ctx.Request.Cookies[Cookies.LanguageName(app, ctx.Request.IsHttps)], texts.Languages));
        var set = texts.For(chosen, ctx.Request.Headers.AcceptLanguage);
        using var content = new PooledBuffer(4 * 1024);
        using var head = new PooledBuffer(1024);
        var uses = new PageUses();
        var icons = new IconSet(assets.Url("icons.svg"), shell?.FilledIcons ?? false, assets.Url);
        var h = new Html(content, set, null, icons, uses);
        h.Open(Tag.Body);
        h.Open(Tag.Main); h.Class("auth"u8);
        card.Write(ref h);
        h.Close(Tag.Main);
        Going.Write(ref h);
        h.Close(Tag.Body);
        h.Close(Tag.Html);
        assets.Parts.Add(content.WrittenSpan, uses);
        PageDocument.WriteHead(new Html(head, set), titleKey, null, shell?.NameFor(set.Language), set, caller, assets, uses, look: shell?.Look, icons: shell?.HeadIcons, keyboardResizes: shell?.KeyboardResizes ?? false, appTouch: shell?.AppTouch ?? false);

        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength = head.WrittenCount + content.WrittenCount;
        Base.Service.SecurityHeaders.Apply(ctx);
        var writer = response.BodyWriter;
        writer.Write(head.WrittenSpan);
        writer.Write(content.WrittenSpan);
        await writer.FlushAsync(ctx.RequestAborted);
    }

    /// <summary>
    /// The signed-in person of the request, for the language of the page (decision 479): a 404 or a 500 is written where no page ran, so nobody read the session yet. A request without a session, or one whose
    /// session cannot be read now (the database is the fault), is simply nobody: the browser's language decides, as before.
    /// </summary>
    private async ValueTask<Caller?> SignedInAsync(HttpContext ctx)
    {
        if (app is null || ctx.RequestServices?.GetService<RequestScope>() is not { } scope) return null;
        try { return await scope.ResolveCallerAsync(Cookies.ReadSession(app, ctx.Request).Value, ctx.RequestAborted); }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { return null; }
    }
}

/// <summary>
/// The card of an error page (<c>stateCard()</c> of 0.x): a mark, one sentence and a way back to the start, in the middle of an empty page. <see cref="ErrorPages"/> writes it for a status; it is a
/// component of its own so the catalogue can show it. <paramref name="retryAfter"/> is the wait of a 429, in seconds.
/// </summary>
public sealed class ErrorCard(int status, int retryAfter = 0) : IComponent
{
    /// <summary>A key that asks for the same address again (decision 1058).</summary>
    public bool Retry { get; init; }

    internal static (string Key, string Icon, string Tone) Look(int status) => status switch
    {
        400 => ("400", Ic.Alert, "danger"),
        401 => ("401", Ic.Lock, "danger"),
        403 => ("403", Ic.Lock, "danger"),
        404 => ("404", Ic.Search, ""),
        405 => ("405", Ic.Alert, "danger"),
        413 => ("413", Ic.Alert, "danger"),
        429 => ("429", Ic.Clock, ""),
        500 => ("500", Ic.Alert, "danger"),
        _ => ("other", Ic.Alert, "danger"),
    };

    public void Write(ref Html h)
    {
        var (key, icon, tone) = Look(status);
        h.Open(Tag.Div); h.Class("auth-card"u8);
        h.Open(Tag.Div); h.Class("state"u8); h.Set(Attr.Role, tone == "danger" ? "alert" : "status");
        h.Open(Tag.Span); h.Class("state-mark"u8); if (tone.Length > 0) h.Class(tone); Icon.Write(ref h, icon); h.Close(Tag.Span);
        h.Open(Tag.H1); h.Class("auth-title"u8); h.T("error." + key + ".title"); h.Close(Tag.H1);
        h.Open(Tag.P); h.Class("auth-line"u8);
        if (status == 429) h.T("error.429.text", ("seconds", Math.Max(1, retryAfter))); else h.T("error." + key + ".text");
        h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("state-actions"u8);
        // an empty address is this very page (its query too), so nothing of the request is written into it
        if (Retry) { h.Open(Tag.A); h.Class("btn"u8); h.Class("go"u8); h.Set(Attr.Href, ""); h.T("error.retry"); h.Close(Tag.A); }
        h.Open(Tag.A); h.Class("btn"u8); h.Set(Attr.Href, "/"); h.T("error.home"); h.Close(Tag.A);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
