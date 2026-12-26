using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Files;

namespace Base.Web;

/// <summary>What the app hands over to be saved in the Files app: the bytes, their length (the Files app made the slot for the announced size) and whatever must be closed with them.</summary>
public sealed class FileToSave(Stream content, long length, IDisposable? owner = null) : IAsyncDisposable
{
    public Stream Content { get; } = content;
    public long Length { get; } = length;

    public async ValueTask DisposeAsync()
    {
        await Content.DisposeAsync();
        owner?.Dispose();
    }
}

/// <summary>What the save dialog shows of a file: its name (cleaned by the base, at most 150 characters) and its size in bytes.</summary>
public sealed record FileSaveName(string Name, long Size);

/// <summary>
/// The hook of an app for "Save in Files" (decision 888): the base knows nothing of the app's files, so it asks the app for the bytes of the thing the person pressed the menu line of. <paramref name="fileRef"/> is the app's own id that
/// <c>FilePick.SaveLine</c> carried. The app must check that <paramref name="caller"/> may read it and answer null when there is no such thing or the person may not (the base then says only that it is gone).
/// </summary>
public interface IFileSaveSource
{
    Task<FileToSave?> OpenAsync(Caller caller, string fileRef, CancellationToken ct);

    /// <summary>
    /// The name and the size of that file for the save dialog, or null when there is no such thing or <paramref name="caller"/> may not read it. The same duty to check the right as <see cref="OpenAsync"/>: the name of a thing is
    /// data of the person who may read it.
    /// </summary>
    Task<FileSaveName?> DescribeAsync(Caller caller, string fileRef, CancellationToken ct);
}

/// <summary>
/// <c>POST /base/files/save</c> (decision 888), the one door of "Save in Files" (<see cref="RawDoors.FilePickDoors"/>, proof: the session): the script of the save dialog posts <c>ref</c> (the app's id of the file) and <c>slot</c> (what the Files app made when the
/// person pressed "Save here"). The own origin, the session and the session's form token come first; nothing is asked of the app or of the Files app before they hold. Then the app's <see cref="IFileSaveSource"/> gives the bytes of that person's
/// file, and they go in ONE call to the Files app (<c>PUT {files}/api/files/v1/save/{slot}</c>, the connect key as Bearer, the hub subject of the person, without which nothing is asked or sent). The answer is JSON: <c>{ok, name, link}</c> with a <c>link</c> that is on the
/// Files origin, or <c>{code}</c> (<c>gone</c>, <c>too_large</c>, <c>unavailable</c>, <c>failed</c>) with the matching status.
/// </summary>
internal static class FileSaveDoor
{
    public static void MapFileSaveDoor(this IEndpointRouteBuilder app) => app.MapPost(FilePick.SavePath, SaveAsync).ExcludeFromDescription();

    private static IResult Said(int status, string code) => Results.Json(new { ok = false, code }, statusCode: status);

    private static bool RefOk(string value) => value.Length is > 0 and <= 200 && !value.Any(char.IsControl);

    private static async Task<IResult> SaveAsync(HttpContext ctx, FilesClient client)
    {
        if (await HubDoors.OwnFormAsync(ctx) is not { } form) return Results.Empty;
        if (await FileDoors.SessionAsync(ctx) is not { } session) return Results.Empty;
        var caller = session.Caller;
        // SEC-04: the session's token is in the form, and only then the app and the Files app are asked for anything
        if (!RequestChecks.TokenEquals(HubDoors.OneOf(form, RequestChecks.TokenField), caller.FormToken)) { await HubDoors.Refuse(ctx, caller); return Results.Empty; }
        var fileRef = HubDoors.OneOf(form, "ref");
        var slot = HubDoors.OneOf(form, "slot");
        if (!RefOk(fileRef) || !FilePick.TicketOk(slot)) return Said(StatusCodes.Status400BadRequest, "failed");

        var sp = ctx.RequestServices;
        var hook = sp.GetService<IFileSaveSource>();
        var link = sp.GetService<FilePickLink>();
        if (hook is null || link is null || await link.ConnectionAsync(FilePickLink.SaveScope, ctx.RequestAborted) is not { } files) return Said(StatusCodes.Status404NotFound, "unavailable");

        // without the person's hub subject the Files app takes nothing: stop before the app is asked for the bytes and before anything is sent
        if (await sp.GetRequiredService<HubPeople>().SubOfAsync(caller.UserId, ctx.RequestAborted) is not { } sub) return Said(StatusCodes.Status403Forbidden, "unavailable");

        await using var file = await hook.OpenAsync(caller, fileRef, ctx.RequestAborted);
        if (file is null) return Said(StatusCodes.Status404NotFound, "gone");
        var saved = await client.SaveAsync(files, slot, sub, file.Content, file.Length, ctx.RequestAborted);
        if (!saved.Ok) return saved.Error!.Code switch
        {
            "pick_gone" => Said(StatusCodes.Status409Conflict, "gone"),
            "pick_too_large" => Said(StatusCodes.Status413PayloadTooLarge, "too_large"),
            "pick_unavailable" => Said(StatusCodes.Status502BadGateway, "unavailable"),
            _ => Said(StatusCodes.Status502BadGateway, "failed"),
        };
        return Results.Json(new { ok = true, name = saved.Value.Name, link = OnOrigin(saved.Value.Link, files.Origin) });
    }

    /// <summary>The link of the answer when it is an address on the Files origin (http or https), else null: the toast never leads anywhere else.</summary>
    internal static string? OnOrigin(string? link, string origin) =>
        link is { Length: > 0 and <= 2000 } && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0
        && string.Equals(uri.GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase) ? uri.AbsoluteUri : null;
}
