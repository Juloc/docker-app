using Base.Web;
using Base.Ui;
using Base.Core;
using System.Globalization;
using Base.Accounts;
using Base.Data;
using Base.Service;
using Npgsql;

namespace DockerApp.Install;

/// <summary>
/// The two doors of the images of a foreign entry (decision 197): <c>GET /api/install/v1/apps/{id}/icon</c> and <c>GET /api/install/v1/apps/{id}/screenshots/{n}</c> (n from 0). They lie under the store's door prefix, so <c>DoorGuard</c> asks the connect key with the
/// scope <c>install</c> before the handler runs, and the handler asks the same check again (<see cref="ConnectedApps.PassAsync"/> with <see cref="StoreDoor.Scope"/>) so no way in skips it. They serve the bytes that the fetch stored, with the stored content type: no request to the
/// address the entry named is ever made here. A raw door cannot be listed in <c>BaseAppOptions.RawDoors</c> (an own door may not cover a listed path); the prefix's <c>ApiDoor</c> is its proof.
/// </summary>
internal static class StoreImageDoors
{
    /// <summary>The address of an app's stored icon for the pages of this app: a signed-in person with <c>docker.read</c> only (decision 259).</summary>
    public static string PagePath(string app) => "/pictures/apps/" + Uri.EscapeDataString(app);

    private static async Task<IResult> PageAsync(HttpContext ctx, string id)
    {
        SecurityHeaders.Apply(ctx);
        ctx.Response.Headers.CacheControl = "no-store";
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        var caller = await scope.ResolveCallerAsync(ctx.Request.Cookies[Cookies.SessionName(app, ctx.Request.IsHttps)], ctx.RequestAborted);
        if (caller is null) return Results.StatusCode(StatusCodes.Status401Unauthorized);
        if (!scope.Allows("docker.read")) return Results.StatusCode(StatusCodes.Status403Forbidden);
        await scope.Sql.ReleaseAsync();
        return InstallChecks.App(id) is not null ? Results.StatusCode(StatusCodes.Status404NotFound) : await AssetAsync(ctx, id, SourceImages.Icon, 0);
    }

    public static void MapStoreImageDoors(this IEndpointRouteBuilder app)
    {
        app.MapGet("/pictures/apps/{id}", (HttpContext ctx, string id) => PageAsync(ctx, id)).ExcludeFromDescription();
        app.MapGet(StoreDoor.IconPattern, (HttpContext ctx, string id) => ServeAsync(ctx, id, SourceImages.Icon, "0")).ExcludeFromDescription();
        app.MapGet(StoreDoor.ShotPattern, (HttpContext ctx, string id, string n) => ServeAsync(ctx, id, SourceImages.Shot, n)).ExcludeFromDescription();
    }

    private static async Task<IResult> ServeAsync(HttpContext ctx, string id, string kind, string number)
    {
        SecurityHeaders.Apply(ctx);
        var connected = ctx.RequestServices.GetRequiredService<ConnectedApps>();
        if (ConnectedApps.Current(ctx) is null && !await connected.PassAsync(ctx, StoreDoor.Scope))
        {
            ctx.Response.Headers.WWWAuthenticate = "Bearer";
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }
        ctx.Response.Headers.CacheControl = "no-store";
        if (InstallChecks.App(id) is not null || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= SourceImages.MaxShots || kind == SourceImages.Icon && index != 0) return Results.StatusCode(StatusCodes.Status404NotFound);
        return await AssetAsync(ctx, id, kind, index);
    }

    /// <summary>The stored picture with its headers: the same for the store's door and for a signed-in person's page.</summary>
    private static async Task<IResult> AssetAsync(HttpContext ctx, string id, string kind, int index)
    {
        var headers0 = ctx.Response.Headers;
        headers0.CacheControl = "no-store";
        StoredAsset? found;
        await using (var tx = await SqlTx.BeginAsync(ctx.RequestServices.GetRequiredService<NpgsqlDataSource>(), ctx.RequestAborted))
            found = ctx.RequestServices.GetRequiredService<CatalogFile>().Read().InstallOf(id) is not null            // an id of our own catalog is never a source's (decision 182)
                ? await ctx.RequestServices.GetRequiredService<CatalogPictures>().AssetAsync(tx, id, kind, index, ctx.RequestAborted)
                : await ctx.RequestServices.GetRequiredService<SourceStore>().AssetAsync(tx, id, kind, index, ctx.RequestAborted);
        if (found is null) return Results.StatusCode(StatusCodes.Status404NotFound);

        var headers = ctx.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        headers.CacheControl = "private, max-age=3600";
        var etag = "\"" + found.Sha256 + "\"";
        headers.ETag = etag;
        if (ctx.Request.Headers.IfNoneMatch.ToString().Split(',').Any(t => t.Trim() == etag)) return Results.StatusCode(StatusCodes.Status304NotModified);
        return Results.Bytes(found.Bytes, found.ContentType);
    }
}
