using Base.Accounts;
using Base.Data;

namespace Base.Web;

/// <summary>
/// What one answer of a granter changes, ready to be written (decision 369, decision 370): the connection's row, and for the hub its key, its sign-in client and the AI's connection. <see cref="Previous"/>, <see cref="Current"/>,
/// <see cref="Own"/> and <see cref="Cfg"/> are what was there before, read inside the same transaction (empty for the first connect of an app).
/// </summary>
internal sealed record ConnectWrite(string Granter, string Kind, string Name, ConnectAnswer Answer, string[] Scopes, string? Issuer, string? ClientId, string? AiBase, string? KeyHash, string? AiKeyHash,
    ConnectSignIn? SignIn, ConnectAiLink? Ai, bool AskedAi, ConnectionRow? Previous, HubConnection Current, HubConnection Own, HubConfig Cfg, Guid? LinkedBy);

/// <summary>
/// The ONE place that stores what a granter's answer made (CONTRACT-03): the finish of a connect the person asked for (<see cref="FinishConnectAsk"/>) and the install link at start (<see cref="InstallLink"/>) write the same rows the same way, inside the
/// transaction of the caller, so a key replaces every copy of an old one at once and a failure leaves what was there before.
/// </summary>
internal static class ConnectWriter
{
    public static async Task<bool> WriteAsync(AppConnectionStore store, HubKeyStore hubKeys, HubSettingsStore hubSettings, SqlTx tx, ConnectWrite w, CancellationToken ct)
    {
        var answer = w.Answer;
        var hub = w.Kind == ConnectionKind.Hub;
        if (!await store.SaveAsync(tx, w.Granter, w.Kind, w.Name, answer.Base, hub ? null : answer.Key, w.Scopes, answer.AppId, w.Issuer, w.ClientId, w.AiBase, w.KeyHash, w.AiKeyHash, w.LinkedBy, ct)) return false;      // a row of the other kind stays as it is (decision 416): nothing else is written
        if (!hub) return true;
        if (!answer.KeyKept) await hubKeys.SaveInAsync(tx, answer.Base, w.Current.Url == answer.Base ? w.Current.InnerUrl : null, answer.Key!, ct);
        // the hub is the AI itself only when it granted "ai" and named no address of it (a hub before the AI app); a new key without that is no AI key (decision 1059)
        if (w.AskedAi && w.Ai is null && !(answer.KeyKept && w.Previous?.AiBase is not null)) await HubKeyStore.SetHubAiInAsync(tx, true, ct);
        else if (!answer.KeyKept) await HubKeyStore.SetHubAiInAsync(tx, false, ct);
        if (w.SignIn is not null) await hubSettings.SaveInAsync(tx, w.SignIn.Issuer, w.SignIn.ClientId, w.SignIn.ClientSecret, w.Cfg.Url, ct);
        if (w.Ai is { KeyKept: false }) await hubKeys.SaveAiInAsync(tx, w.Ai.Base, w.Ai.Key!, ct);
        // asking for the AI again without an AI connection in the answer: the one an earlier connect made (still as it made it) goes, so AI traffic does not keep going to a host this answer does not name
        else if (w.AskedAi && w.Ai is null && !answer.KeyKept && w.Previous?.AiBase is { } old && w.Own.Url == old && w.Own.Key is not null && ConnectRules.Hash(w.Own.Key) == w.Previous.AiKeyHash)
            await HubKeyStore.ClearAiInAsync(tx, ct);
        return true;
    }
}
