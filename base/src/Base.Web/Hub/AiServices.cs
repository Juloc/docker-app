using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web;

/// <summary>Whether a hub is set up, whether the person switched the AI on, and the calls of today against the limit: what the person's AI card shows. Any signed-in person, about themselves (the id is the caller's, never an input, DATA-03).</summary>
/// <remarks>
/// A real read (1.0 step 7d): the hub's rows, the person's two settings and the calls of today travel as ONE batch on the request's read connection, so the page's trips are counted. The one thing outside is the person's zone
/// (<see cref="PersonZone"/>): the base's own is the caller's zone, which came with the caller statement and asks nothing; an app that registers a zone that reads the database owns those trips.
/// </remarks>
[NoTool("a page needs it, a model has no use for it")]
public sealed class ReadAiState(HubKeyStore keys, PersonZone zone, Zones zones, TimeProvider clock, Permissions permissions, AppInfo info) : Service<None, AiState>
{
    private static readonly string[] HubKeys = [.. HubKeyStore.ConnectionKeys];
    private static readonly string[] PersonKeys = [HubAi.EnabledKey, HubAi.CallsKey];

    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<AiState>> Run(Call<None> c)
    {
        var day = HubAi.DayIn(clock, zone.Target is StoredPersonZone ? zones.For(c.Caller) : await zone(c.UserId, c.Ct));
        var batch = c.Sql.Batch();
        var hub = batch.Add("select key, value::text from instance_settings where key = any($1)", static r => (Key: r.GetString(0), Json: r.GetString(1)), (object)HubKeys);
        var mine = batch.Add("select key, value::text from user_settings where user_id = $1 and key = any($2)", static r => (Key: r.GetString(0), Json: r.GetString(1)), c.UserId, PersonKeys);
        var used = batch.Add("select calls from ai_calls where user_id = $1 and day = $2", static r => r.GetInt32(0), c.UserId, day);
        var links = batch.Add(AppConnectionStore.ListSql, AppConnectionStore.Read);
        await batch.RunAsync(c.Ct);
        var instance = hub.Items.ToDictionary(r => r.Key, r => r.Json);
        var state = HubAi.StateFrom(keys.AiFrom(instance).Complete, mine.Items.ToDictionary(r => r.Key, r => r.Json), used.Items.Count > 0 ? used.Items[0] : 0);
        return state.Configured ? state : state with { Way = AiLink.Missing(links.Items.FirstOrDefault(r => r.Kind == ConnectionKind.Hub), keys.From(instance), permissions.Has(c.Caller.Role, BasePermissions.Settings), info.Name) };
    }
}

/// <summary>What an app asks the AI: a short fixed <see cref="Purpose"/> key (the log says only this), the prompt of the app and its context, and how many tokens the answer may have.</summary>
public sealed record AskInput(string Purpose, string System, string Text, int MaxTokens = HubAi.DefaultMaxTokens);

/// <summary>
/// The AI through the hub for an app's page (AI-01): the app builds the prompt and the context, this does the rest in the order of 0.x (<c>HubAi</c>, unchanged): the person's switch and a connected hub (else <c>ai_off</c>), the call counted BEFORE it is made against
/// the person's daily limit and the daily cap (else <c>ai_limit</c>, nothing goes to the hub), the call with the app key and a time limit, and the hub's error as one of <c>ai_used_up</c> (with its reset time), <c>ai_unavailable</c> or <c>ai_failed</c>. The answer is
/// text, never kept. It asks for no permission but a session, since the page that calls it names its own; the person's switch is the gate. Execute: it calls another server, which is exempt from the 30 ms of a page (PERF-01) and has no statement of the request to
/// count (the counting of calls is the logic's own). Never a question, an answer or the key in a log.
/// </summary>
[NoTool("the AI asks itself, not through a tool")]
public sealed partial class AskAi(HubAi ai) : Service<AskInput, string>
{
    [GeneratedRegex("^[a-z][a-z0-9._-]{0,39}$")]
    private static partial Regex PurposePattern();

    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override Error? Validate(AskInput input) =>
        PurposePattern().IsMatch(input.Purpose ?? "") ? null : Error.Invalid("invalid", "The purpose is a short key: a-z, digits, dot, dash, underscore.");

    protected override async ValueTask<Result<string>> Run(Call<AskInput> c) =>
        await ai.AskAsync(c.UserId, c.In.Purpose, c.In.System, c.In.Text, c.Ct, c.In.MaxTokens);
}
