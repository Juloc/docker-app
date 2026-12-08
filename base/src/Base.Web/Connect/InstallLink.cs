using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>
/// What <c>install.json</c> holds when it is exactly what the installer writes: <c>{hub, origin, code}</c> and, optionally, <c>hubInner</c> (decision 406), each checked (<see cref="InstallRules"/>). <see cref="HubInner"/> is the address under which THIS
/// container reaches the hub when it cannot reach the public one (same Docker host, hairpin): used only for the calls of this server, never shown, never a redirect, never an issuer.
/// </summary>
internal sealed record InstallFile(string Hub, string Origin, string Code, string? HubInner = null);

/// <summary>The pure checks of the install link (decision 370): no database, no network, no file.</summary>
internal static class InstallRules
{
    public const string FileName = "install.json", CodePrefix = "jos_inst_";
    public const int MaxFileBytes = 4096;

    /// <summary>The time the whole exchange may take, so the start of an app never hangs on a hub that does not answer.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    /// <summary>
    /// A lowercase https origin and nothing else: the scheme, the host and a port that is not the default one, in exactly the spelling a browser sends in <c>Origin</c>. No path (not even a slash), query, fragment or user; ASCII only; and what the
    /// address checks of connect refuse (a final dot, a zone id, a host of digits that is no address) is refused here too.
    /// </summary>
    public static bool PlainHttpsOrigin(string? s) =>
        s is { Length: > 8 and <= 200 } && s.All(c => c is > ' ' and < '\u007f') && s == s.ToLowerInvariant() && s.StartsWith("https://", StringComparison.Ordinal)
        && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == "https" && u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0 && s == u.GetLeftPart(UriPartial.Authority)
        && ConnectRules.UriProblem(s) is null;

    /// <summary>
    /// The inner address of the hub (decision 406): exactly the form the connection stores (<see cref="HubKeyStore.NormalizeInnerUrl"/>: https to any host, or plain http inside the own network only, an origin and nothing else), ASCII and lower case, and not the hub's
    /// public address nor the app's own. A name is judged again when it is connected to (plain http goes only to what it resolves to inside the own network).
    /// </summary>
    public static bool InnerOk(string s, string hub, string origin) =>
        s.Length <= 200 && s.All(c => c is > ' ' and < '\u007f') && s == s.ToLowerInvariant() && HubKeyStore.NormalizeInnerUrl(s) == s && s != hub && s != origin;

    /// <summary>The code of the installer: <c>jos_inst_</c> and 256 random bits in a plain alphabet; the length is bounded, and no other character may stand in a log, a body or a file.</summary>
    public static bool CodeShape(string? code) =>
        code is { Length: >= 20 and <= 200 } && code.StartsWith(CodePrefix, StringComparison.Ordinal) && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    /// <summary>The file, or the reason it is refused (a fixed word: never a value of the file).</summary>
    public static (InstallFile? File, string? Why) Read(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, "not an object");
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String || p.Name is not ("hub" or "origin" or "code" or "hubInner")) return (null, "not exactly hub, origin and code (and hubInner)");
                if (!found.TryAdd(p.Name, p.Value.GetString()!)) return (null, "a name twice");
            }
            if (!found.ContainsKey("hub") || !found.ContainsKey("origin") || !found.ContainsKey("code")) return (null, "not exactly hub, origin and code (and hubInner)");
            var (hub, origin, code) = (found["hub"], found["origin"], found["code"]);
            if (!PlainHttpsOrigin(hub)) return (null, "hub is not a lowercase https origin");
            if (!PlainHttpsOrigin(origin)) return (null, "origin is not a lowercase https origin");
            if (hub == origin) return (null, "hub and origin are the same");
            if (!CodeShape(code)) return (null, "code has not the shape of an install code");
            found.TryGetValue("hubInner", out var inner);
            if (inner is not null && !InnerOk(inner, hub, origin)) return (null, "hubInner is not an inner address of the hub");
            return (new InstallFile(hub, origin, code, inner), null);
        }
        catch (JsonException) { return (null, "not JSON"); }
    }
}

/// <summary>
/// The install link at the first start (decision 370, the hub's contract 5.2): an app that JulOS's Docker app installs finds <c>install.json</c> in its data folder (<c>BASE_DATA</c>), links itself to the hub with the code in it and so needs no
/// code typed by anybody. The file is read and then DELETED at once, whatever follows, so a code never stays on disk. It is used only for an app that is still fresh (no account, no hub setting, no connection) and only when it is exactly
/// <c>{hub, origin, code}</c> with two lowercase https origins that differ and a code of the shape the hub makes. The exchange is the connect exchange with <c>grant: "install"</c> through the same guarded connection, no key marker, no Bearer, at most
/// fifteen seconds; the answer is used only when its <c>base</c> and the sign-in client's issuer are the hub that was named and it carries a real key (a kept key is refused). What it made is written by the one place that connect uses
/// (<see cref="ConnectWriter"/>) in ONE transaction that checks the app is still fresh, and ends with a line <c>connect.install</c> in the history (the hub's origin and the rights, never the code or a key); the file's origin also becomes the default address of the app for passkeys (<c>site.address</c>, AUTH-17). Any failure is a warning without the code and leaves
/// the app as a fresh installation: the setup code still works. The first person who signs in through the hub with the role <c>admin</c> becomes the administrator (AUTH-09).
/// </summary>
public sealed class InstallLink(string dataDir, DataSources data, AppConnectionStore store, HubKeyStore hubKeys, HubSettingsStore hubSettings, HubDirectory directory, ConnectClient client, AuditStore audit, ILogger<InstallLink> log)
{
    /// <summary>The audit event of a link made at start.</summary>
    public const string Event = "connect.install";

    /// <summary>
    /// Whether this app is still fresh: no user row of any kind, no connection row, no setting of the hub (<c>hub.*</c>) and none of the AI's own connection (<c>ai.api_url</c>, <c>ai.inner_url</c>, <c>ai.app_key</c>, so a link typed by hand is never overwritten).
    /// The other <c>ai.*</c> settings (the switch, the counters) are not a connection and do not count.
    /// </summary>
    private const string TakenSql =
        "select exists (select 1 from users) or exists (select 1 from app_connections) or exists (select 1 from instance_settings where starts_with(key, 'hub.') or key in ('ai.api_url', 'ai.inner_url', 'ai.app_key'))";

    /// <summary>The time the read of the file may take: a file of a few hundred bytes never needs more.</summary>
    private static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(5);

    /// <summary>What the start does: nothing when there is no file. Never throws.</summary>
    public async Task RunAsync(CancellationToken ct = default)
    {
        try { await RunCoreAsync(ct); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // the type only: the text of an exception may carry what was being handled
            log.LogWarning("The install link failed ({Kind}); this app starts as a fresh installation.", e.GetType().Name);
        }
    }

    /// <summary>The hub made a link (or may have) and nobody here holds its key: the installer, or the owner at the hub, has to take it back. Never the code, never a key.</summary>
    private void MayHold(string hub, string origin) =>
        log.LogWarning("The hub {Hub} may hold a link for {Origin}: unlink it there, or reinstall with replace.", hub, origin);

    /// <summary>Reads the file once and deletes it, in a <c>finally</c> so that nothing can leave it on disk. Only a regular file with a few bytes is opened (a FIFO and a device have the size 0, a link, a directory and a big file are refused before anything opens them).</summary>
    private async Task<(string? Text, string? Refused, bool Kept)> TakeFileAsync(string path, CancellationToken ct)
    {
        string? text = null, refused = null;
        var kept = false;
        try
        {
            var info = new FileInfo(path);
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.Directory) || info.Length is 0 or > InstallRules.MaxFileBytes) refused = "not a plain small file";
            else
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(ReadLimit);
                try { text = await File.ReadAllTextAsync(path, limit.Token); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { refused = "cannot be read"; }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { refused = "cannot be read"; }
        finally
        {
            // deleted at once, whatever happened above: a code never stays on disk; when it cannot be deleted it is not used either
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { kept = true; }
        }
        return (text, refused, kept);
    }

    private async Task RunCoreAsync(CancellationToken ct)
    {
        var path = Path.Combine(dataDir, InstallRules.FileName);
        var present = new FileInfo(path);
        if (!present.Exists && present.LinkTarget is null) return;
        var (text, refused, kept) = await TakeFileAsync(path, ct);
        if (kept) { log.LogWarning("{File} could not be deleted, so it is not used.", InstallRules.FileName); return; }
        InstallFile? file = null;
        if (refused is null) (file, refused) = InstallRules.Read(text!);
        if (file is null) { log.LogWarning("{File} is refused: {Why}.", InstallRules.FileName, refused); return; }

        if (await data.Write.ScalarAsync<bool>(TakenSql, ct)) { log.LogWarning("{File} is not used: this app has an account or a connection already.", InstallRules.FileName); return; }

        // the exchange is a call of this server: it goes to the inner address when the installer gave one (decision 406); the answer is still bound to the public hub below
        var exchanged = await client.InstallAsync(file.HubInner ?? file.Hub, file.Code, file.Origin, InstallRules.Limit, ct);
        if (!exchanged.Ok)
        {
            var outcome = ConnectOutcome.Of(exchanged.Error!);
            log.LogWarning("The install link was not accepted by {Hub} ({Outcome}); this app starts as a fresh installation.", file.Hub, outcome);
            // a clear refusal made nothing; no answer in time, an answer that cannot be read or a failure of the hub may have
            if (outcome is ConnectOutcome.Unreachable or ConnectOutcome.GranterError or ConnectOutcome.BadAnswer) MayHold(file.Hub, file.Origin);
            return;
        }
        // from here the key exists at the hub and was shown to nobody else: every way out that does not store it says so
        try { if (!await StoreAsync(file, exchanged.Value)) MayHold(file.Hub, file.Origin); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.LogWarning("The install link of {Hub} could not be stored ({Kind}); this app starts as a fresh installation.", file.Hub, e.GetType().Name);
            MayHold(file.Hub, file.Origin);
        }
    }

    /// <summary>Checks the answer and stores what it made. False: nothing was stored (a warning says why).</summary>
    private async Task<bool> StoreAsync(InstallFile file, ConnectAnswer answer)
    {
        var scopes = answer.Scopes.Distinct(StringComparer.Ordinal).ToArray();
        // only what was granted is looked at: an AI object (or a sign-in client) of a right that was not granted is dropped BEFORE its checks, so an unusable one cannot break a link without it
        var signin = scopes.Contains("signin", StringComparer.Ordinal) ? answer.SignIn : null;
        var linkedAi = scopes.Contains("ai", StringComparer.Ordinal) ? answer.Ai : null;
        // what is stored is bound to the hub that was named: the key, the sign-in and every server call go where the installer said, not where an answer says
        var bad = answer.KeyKept ? "a kept key" : ConnectRules.OriginOf(answer.Base) != file.Hub ? "base is not the hub"
            : signin is not null && ConnectRules.OriginOf(signin.Issuer) != file.Hub ? "sign-in issuer is not the hub"
            : linkedAi is not null && (linkedAi.KeyKept || ConnectRules.UriProblem(linkedAi.Base) is not null) ? "AI link not usable" : null;
        if (bad is not null) { log.LogWarning("The answer of {Hub} is not used ({Why}); this app starts as a fresh installation.", file.Hub, bad); return false; }

        var done = CancellationToken.None;         // a stop of the host does not cut the storing
        await using var tx = await SqlTx.BeginAsync(data.Write, done);
        try
        {
            // the people of this app are locked against writes until this transaction ends (Postgres does the locking), so a setup that finishes at this moment either is seen by the check below or waits for the commit
            await tx.ExecAsync("lock table users in share mode", done);
            // the app must still be fresh (checked again inside the transaction, so nothing a person did meanwhile is overwritten)
            if ((await tx.QueryAsync(TakenSql, r => r.GetBoolean(0), done)).FirstOrDefault())
            {
                await tx.RollbackAsync();
                log.LogWarning("The install link of {Hub} was not stored: this app is no longer fresh.", file.Hub);
                return false;
            }
            var none = new HubConnection(null, null);
            var current = new HubConnection(answer.Base, null, file.HubInner);         // the inner address becomes the one this server calls the hub by (HubConnection.CallUrl), the public one stays what people and every check use
            var write = new ConnectWrite(file.Hub, ConnectionKind.Hub, AskRules.NameOf(answer.Base), answer, scopes, signin?.Issuer, signin?.ClientId, linkedAi?.Base, ConnectRules.Hash(answer.Key!), linkedAi is null ? null : ConnectRules.Hash(linkedAi.Key!),
                signin, linkedAi, AskedAi: false, Previous: null, Current: current, Own: none, Cfg: new HubConfig(null, null, null, false, null), LinkedBy: null);
            if (!await ConnectWriter.WriteAsync(store, hubKeys, hubSettings, tx, write, done)) throw new InvalidOperationException("a connection of another kind is stored");      // cannot be: the app is fresh (caught by RunAsync, the app starts fresh)
            await audit.AddAsync(tx, "install", Event, null, $"{file.Hub} scopes={string.Join(",", scopes)}{(signin is null ? "" : " signin")}{(linkedAi is null ? "" : " ai=" + AskRules.NameOf(linkedAi.Base))}", done);
            // the origin the installer named is the default address of the app for passkeys (AUTH-17), in the same transaction; the person can change it on the installation page. Only when it is a host name and no address stands already
            if (PasskeySite.Normalize(file.Origin) is { } address)
                await tx.ExecAsync("insert into instance_settings (key, value) values ($1, $2::text::jsonb) on conflict (key) do nothing", done, PasskeySite.SettingKey, JsonSerializer.Serialize(address));
            await tx.CommitAsync(done);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await tx.RollbackAsync();
            log.LogWarning("The install link of {Hub} could not be stored ({Kind}); this app starts as a fresh installation.", file.Hub, e.GetType().Name);
            return false;
        }
        // the sign-in button reads the hub's settings from memory: tell it, after the commit
        // the link IS stored from here: a failure of these two steps must never read as "not stored" (the hint to unlink would take a working link away)
        try
        {
            await hubSettings.RefreshAsync(done);
            directory.Forget();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.LogWarning("Linked to {Hub} by the install link, but the hub settings could not be read again ({Kind}); they take effect after a restart.", file.Hub, e.GetType().Name);
            return true;
        }
        log.LogInformation("Linked to {Hub} by the install link. The first person who signs in there as an administrator becomes this app's administrator.", file.Hub);
        return true;
    }
}
