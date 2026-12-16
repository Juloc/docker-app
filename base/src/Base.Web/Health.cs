using Base.Data;
using Base.Web.Auth;
using Npgsql;

namespace Base.Web;

/// <summary>
/// <c>GET /api/health</c> (OPS-04, CONTRACT-01): whether the app and its database work. Anonymous: the fields are fixed and say nothing private. The
/// database is asked for two seconds at most; when it does not answer the status is 503 and <c>status</c> is <c>down</c>. <c>checks</c> lists what was looked at (the database, the app's own signals) with a fixed sentence each: no outside call, no address, no reason (decision 782).
/// </summary>
internal static class HealthEndpoint
{
    public static void MapHealth(this IEndpointRouteBuilder app, AppInfo info) =>
        app.MapGet(RawDoors.Health, async (NpgsqlDataSource data, HealthState state, TimeProvider clock, CancellationToken ct) =>
        {
            var dbOk = false;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                dbOk = await data.ScalarAsync<int>("select 1", timeout.Token) == 1;
            }
            catch (Exception) { /* database not reachable: ok = false */ }
            var status = !dbOk ? "down" : state.Degraded ? "degraded" : "ok";
            var databaseStatus = dbOk ? "ok" : "down";
            var databaseText = dbOk ? "The database answers." : "The database does not answer.";
            var appStatus = state.Degraded ? "degraded" : "ok";
            var appText = state.Degraded ? "Something is wrong, the app still works." : "Nothing is wrong.";
            HealthCheck[] checks = [new("database", databaseStatus, databaseText), new("app", appStatus, appText)];
            return Results.Json(new Health(dbOk, dbOk, info.Id, info.Version, info.BaseVersion, status, AppInfo.ContractVersion,
                clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture), checks), WebJson.Default.Health, statusCode: dbOk ? 200 : 503);
        });
}
