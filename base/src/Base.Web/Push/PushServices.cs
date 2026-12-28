using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Notifications;
using Microsoft.Extensions.Logging;

namespace Base.Web.Push;

// The services of the phone push (decision 403, SHELL-05). The three that the script of the page reaches through raw doors (the key, subscribe, unsubscribe) and the two the page's own forms use
// (the question and the removal of a device) are Execute services over the store, or a read on the request's connection. Every one names the person: the id of the caller, never an input (DATA-03).

/// <summary>What push needs to be there at all: the address of the app (the setting <c>site.address</c>), because the VAPID identity names it. Without one every door answers 503 <c>push.unavailable</c>.</summary>
internal static class PushRules
{
    public static readonly Error Unavailable = new(ErrorKind.Unavailable, "push.unavailable", "Push needs the address of this app (Installation settings).");

    /// <summary>The label of a device: no control characters, blanks folded, 1 to 60 characters. Null: no good.</summary>
    public static string? CleanLabel(string? label)
    {
        if (label is null) return null;
        var clean = string.Join(' ', new string([.. label.Select(c => char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c)]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length is >= 1 and <= PushStore.LabelMax ? clean : null;
    }
}

/// <summary>The public key of the app's VAPID pair, which the browser needs to make a subscription; the pair is made at the first call. Only the public half ever leaves the server.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadPushKey(PushStore store, PasskeySite site) : Service<None, PushKey>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<PushKey>> Run(Call<None> c)
    {
        if (!site.Available) return PushRules.Unavailable;
        var (_, pub) = await store.VapidAsync(c.Ct);
        return new PushKey(WebPush.B64(pub));
    }
}

/// <summary>
/// Stores the subscription of the device the person is on. The endpoint is checked as hard as when it is called (<see cref="PushEndpoint.Parse"/>: https, port 443, a name, nothing private), the keys must be a point on the curve and 16 bytes; a wrong
/// field stands at its name. An endpoint of ANOTHER person is refused; at most <see cref="PushStore.MaxPerPerson"/> devices per person. The history says a device was added, never its endpoint or keys.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class SubscribePush(PushStore store, PasskeySite site, AuditStore audit, Notifier notifier, TextCatalog texts) : Service<PushSubscribeInput, PushSubscribed>
{
    private static readonly Error Taken = Error.Conflict("push.taken", "This device is already connected to another person.");
    private static readonly Error Limit = Error.Conflict("push.limit", "At most 10 devices.");

    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override Error? Validate(PushSubscribeInput input)
    {
        var v = new Validator();
        if (PushEndpoint.Parse(input.Endpoint) is null) v.Fail("endpoint", Validator.NotValid);
        if (!WebPush.IsPublicKey(WebPush.FromB64(input.P256dh))) v.Fail("p256dh", Validator.NotValid);
        if (WebPush.FromB64(input.Auth) is not { Length: 16 }) v.Fail("auth", Validator.NotValid);
        if (input.Label is not null && PushRules.CleanLabel(input.Label) is null) v.Fail("label", Validator.TooLong);
        return v.Error;
    }

    protected override async ValueTask<Result<PushSubscribed>> Run(Call<PushSubscribeInput> c)
    {
        if (!site.Available) return PushRules.Unavailable;
        var label = PushRules.CleanLabel(c.In.Label) ?? (DeviceLabels.Of(c.Client.UserAgent) is { Length: > 0 } known ? known : "Browser");      // the list of the devices says which one it is: "Chrome · Android"
        var (result, id) = await store.SubscribeAsync(c.UserId, c.In.Endpoint!, WebPush.FromB64(c.In.P256dh)!, WebPush.FromB64(c.In.Auth)!, label, c.Ct);
        switch (result)
        {
            case PushSubscribeResult.Taken: return Taken;
            case PushSubscribeResult.TooMany: return Limit;
            case PushSubscribeResult.Created:
                await audit.AddAsync(c.Caller.Name, "push.added", c.Client.Address, label, CancellationToken.None);
                // a message at once: the person sees that it works and what it looks like (decision 1079)
                var words = texts.For(c.Caller.Language);
                string Word(string key) => System.Text.Encoding.UTF8.GetString(words.Get(key));
                await notifier.SendAsync(c.UserId, new NotificationDraft(QuietHours.Test, Word("push.test_title"), Word("push.test_text"), "/account", "ok", QuietHours.Test), CancellationToken.None);
                break;
        }
        return new PushSubscribed(id, result == PushSubscribeResult.Created);
    }
}

/// <summary>Switches push off on the device the person is on: removes the person's own subscription with this endpoint. Another person's endpoint, or none, is "not found" (nothing leaks).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class UnsubscribePush(PushStore store, AuditStore audit) : Service<PushSubscribeInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override Error? Validate(PushSubscribeInput input)
    {
        var v = new Validator();
        if (PushEndpoint.Parse(input.Endpoint) is null) v.Fail("endpoint", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<PushSubscribeInput> c)
    {
        if (await store.RemoveEndpointAsync(c.UserId, c.In.Endpoint!, c.Ct) is not { } label) return Error.NotFound();
        await audit.AddAsync(c.Caller.Name, "push.removed", c.Client.Address, label, CancellationToken.None);
        return new None();
    }
}

/// <summary>One device of the person for the page that removes it. Only the person's own: another person's id is "not found", the same answer as an id that does not exist (DATA-03).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadPushDevice : Service<Guid, PushDevice>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<PushDevice>> Run(Call<Guid> c) =>
        await c.Sql.QueryAsync(PushStore.OneSql, PushStore.ReadDevice, c.Ct, c.UserId, c.In) is [var row] ? row : Error.NotFound();
}

/// <summary>Removes a device of the person (a page's form, no script needed). It needs no fresh proof: a device that stops getting messages costs the person nothing but the messages.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RemovePushDevice(PushStore store, AuditStore audit) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        if (await store.RemoveAsync(c.UserId, c.In, c.Ct) is not { } label) return Error.NotFound();
        await audit.AddAsync(c.Caller.Name, "push.removed", c.Client.Address, label, CancellationToken.None);
        return new None();
    }
}
