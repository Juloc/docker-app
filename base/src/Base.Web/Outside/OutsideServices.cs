using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>The provider a service is about: its name in the app's configuration (<see cref="OutsideProvider.Name"/>).</summary>
public sealed record OutsideProviderInput(string Provider);

/// <summary>The client an administrator enters for a provider: the id and the secret the provider's console gave. An empty secret keeps the stored one (decision 381); there is none to keep on a first save, which is refused.</summary>
public sealed record OutsideClientInput(string Provider, string ClientId, string ClientSecret);

internal static class OutsideInputs
{
    /// <summary>The error for a provider the app does not name, or null.</summary>
    public static Error? Unknown(OutsideRegistry registry, string provider) =>
        registry.Find(provider) is null ? Error.Invalid("outside.unknown_provider", "This provider is not known.") : null;
}

/// <summary>
/// An administrator enters the installation's client of a provider (id and secret). The secret is sealed with the <see cref="SecretBox"/> before any statement and never shown again; a person who confirms it is them within the last five minutes enters it
/// (AUTH-15: a secret that lets this app act at the provider). Not a tool: a secret is entered by a person, never by an AI.
/// </summary>
[NoTool("A secret is entered by a person, never by an AI; a step-up guards it.")]
public sealed class SaveOutsideClient(OutsideRegistry registry, OutsideStore store, OutsideStandInGuard standIn) : Service<OutsideClientInput, None>
{
    // Execute: the secret goes through the SecretBox before any statement and the store owns its connection (a settings form, not a page of the walkthrough)
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { StepUp = "outside.client", Secret = true };

    protected override Error? Validate(OutsideClientInput input)
    {
        if (OutsideInputs.Unknown(registry, input.Provider) is { } unknown) return unknown;
        var v = new Validator();
        var id = v.Text("client_id", input.ClientId, 200);
        var secret = v.OptionalText("client_secret", input.ClientSecret, 500);
        if (id.Any(char.IsWhiteSpace)) v.Fail("client_id", Validator.NotValid);
        if (secret.Any(char.IsWhiteSpace)) v.Fail("client_secret", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<OutsideClientInput> c)
    {
        // while the stand-in is on, only a stand-in client is taken: a real secret is never stored next to a made-up server
        if (standIn.Refuses(c.In.ClientId.Trim())) return Error.Invalid("outside.standin_client", "While the stand-in is on, only a stand-in client is taken.");
        var secret = c.In.ClientSecret.Trim();
        if (secret.Length == 0)
        {
            // no new secret: the stored one stays (the id alone changes); a first save needs the secret
            if (await store.GetClientAsync(c.In.Provider, c.Ct) is not { } stored) return new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["client_secret"] = Validator.NotValid });
            secret = stored.ClientSecret;
        }
        await store.SetClientAsync(c.In.Provider, c.In.ClientId.Trim(), secret, c.Ct);
        return new None();
    }
}

/// <summary>
/// An administrator takes the installation's client of a provider away (decision 581), the counterpart of <see cref="SaveOutsideClient"/>: the same permission and the same fresh proof (AUTH-15), and a history line. The client, the open flows and every person's connection
/// of that provider go in one statement and each token is queued for the provider to revoke (<see cref="OutsideStore.RemoveClientAsync"/>); the worker of the queue tells the provider. The stand-in has nothing to refuse here: it only ever holds a client of its own.
/// Not a tool: a client is the administrator's setting, never an AI's.
/// </summary>
[NoTool("A client of the installation is the administrator's setting; a step-up guards it.")]
public sealed class RemoveOutsideClient(OutsideRegistry registry, OutsideStore store, AuditStore audit) : Service<OutsideProviderInput, None>
{
    // Execute: the store owns its connection (one statement of its own)
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { StepUp = "outside.client" };         // a step-up makes a service critical (as the one that sets the client)

    protected override Error? Validate(OutsideProviderInput input) => OutsideInputs.Unknown(registry, input.Provider);

    protected override async ValueTask<Result<None>> Run(Call<OutsideProviderInput> c)
    {
        var had = await store.RemoveClientAsync(c.In.Provider, c.Ct);
        if (had) await audit.AddAsync(c.Caller.Name, "outside.client_removed", c.Client.Address, $"provider={c.In.Provider}", c.Ct);        // the history names the provider only, never a client or a person's account
        return new None();     // the worker of the revoke queue tells the provider within half a minute (the tokens are other people's, not this request's)
    }
}

/// <summary>The client file an administrator dropped for a provider (<see cref="OutsideClientFile"/>): its name and its text, read as strict UTF-8 by the page. The text holds the secret: it is never logged nor sent back.</summary>
public sealed record OutsideClientFileInput(string Provider, string FileName, string Content);

/// <summary>
/// An administrator drops the client file the provider's console gave (Google's "Download JSON"): it is parsed strictly (<see cref="OutsideClientFile"/>) and the client is stored as <see cref="SaveOutsideClient"/> stores it (the secret sealed),
/// together with the return addresses of the file, so the guide page can warn when they lack this app's callback. Same permission and same fresh proof (AUTH-15); the drop's send button is the confirmation (decision 465). Nothing of the file comes back in an answer.
/// Not a tool: a secret is entered by a person, never by an AI.
/// </summary>
[NoTool("A secret is entered by a person, never by an AI; a step-up guards it.")]
public sealed class SaveOutsideClientFile(OutsideRegistry registry, OutsideStore store, OutsideStandInGuard standIn) : Service<OutsideClientFileInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { StepUp = "outside.client", Secret = true };

    protected override Error? Validate(OutsideClientFileInput input)
    {
        if (OutsideInputs.Unknown(registry, input.Provider) is { } unknown) return unknown;
        if (OutsideClientFile.RefuseName(input.FileName) is { } code) return Error.Invalid(code, "The file must be a .json file.");
        return System.Text.Encoding.UTF8.GetByteCount(input.Content) > OutsideClientFile.MaxBytes ? new Error(ErrorKind.TooLarge, "outside.file_too_big", "The file is too large.") : null;
    }

    protected override async ValueTask<Result<None>> Run(Call<OutsideClientFileInput> c)
    {
        var (file, error) = OutsideClientFile.Parse(System.Text.Encoding.UTF8.GetBytes(c.In.Content));
        if (file is null) return Error.Invalid(error!, "The file could not be used.");
        if (standIn.Refuses(file.ClientId)) return Error.Invalid("outside.standin_client", "While the stand-in is on, only a stand-in client is taken.");
        await store.SetClientAsync(c.In.Provider, file.ClientId, file.ClientSecret, file.RedirectUris, c.Ct);
        return new None();
    }
}

/// <summary>
/// One provider of the app as the administrator sees its client: whether it is set and its id, never the secret nor its sealed form. The callback is the path; the page puts this server's origin before it.
/// <paramref name="RedirectUris"/> are the return addresses of the client file the client came from (null: unknown, a client entered by hand); <see cref="HoldsCallback"/> asks whether they hold this app's callback.
/// </summary>
public sealed record OutsideClientView(string Name, string Display, string? ClientId, bool SecretSet, string CallbackPath, IReadOnlyList<string>? RedirectUris = null)
{
    /// <summary>Whether the file's return addresses hold this app's callback at <paramref name="origin"/>; null when they are unknown (no file) or there is no client.</summary>
    public bool? HoldsCallback(string origin) => ClientId is null || RedirectUris is null ? null : OutsideClientFile.HoldsCallback(RedirectUris, origin + CallbackPath);
}

public sealed record OutsideClientsView(IReadOnlyList<OutsideClientView> Providers);

/// <summary>The clients of the installation for the page of the settings: per provider the id (or none), whether a secret is stored, and the address to register at the provider.</summary>
[NoTool("A client of the installation is the administrator's setting.")]
public sealed class ReadOutsideClients(OutsideRegistry registry) : Service<None, OutsideClientsView>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings, Area.Admin);

    protected override async ValueTask<Result<OutsideClientsView>> Run(Call<None> c)
    {
        var rows = (await c.Sql.QueryAsync("select provider, client_id, secret_sealed <> '', redirect_uris from outside_clients", static r => (Provider: r.GetString(0), Id: r.GetString(1), Set: r.GetBoolean(2), Uris: r.IsDBNull(3) ? null : r.GetFieldValue<string[]>(3)), c.Ct)).ToDictionary(r => r.Provider);
        return new OutsideClientsView([.. registry.All.Select(p => rows.TryGetValue(p.Name, out var r)
            ? new OutsideClientView(p.Name, Title(p.Name), r.Id, r.Set, p.CallbackPath, r.Uris)
            : new OutsideClientView(p.Name, Title(p.Name), null, false, p.CallbackPath))]);
    }

    private static string Title(string name) => char.ToUpperInvariant(name[0]) + name[1..];
}

/// <summary>Finishes a connect under the person's own session: the code that came back to the callback waits in THEIR flow for THIS session, and only here is it exchanged (<see cref="OutsideConnect.FinishAsync"/>). The answer is the label of the account, never a token.</summary>
[NoTool("Connecting an account needs the person's own browser session.")]
public sealed class FinishOutsideConnect(OutsideRegistry registry, OutsideConnect connect) : Service<OutsideProviderInput, OutsideConnected>
{
    // Execute: a call to the provider must not sit inside an open transaction
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Secret = true };

    protected override Error? Validate(OutsideProviderInput input) => OutsideInputs.Unknown(registry, input.Provider);

    protected override async ValueTask<Result<OutsideConnected>> Run(Call<OutsideProviderInput> c) => await connect.FinishAsync(c.Caller, registry.Find(c.In.Provider)!, c.Client, c.Ct);
}

/// <summary>Disconnects the person's account at a provider: the token is queued for revoking, the rows go, and the revoke is tried at once. Any signed-in person may take back their own connection, whatever their role holds.</summary>
[NoTool("Disconnecting is the person's own decision.")]
public sealed class DisconnectOutside(OutsideRegistry registry, OutsideConnect connect) : Service<OutsideProviderInput, None>
{
    // Execute: a call to the provider must not sit inside an open transaction
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override Error? Validate(OutsideProviderInput input) => OutsideInputs.Unknown(registry, input.Provider);

    protected override async ValueTask<Result<None>> Run(Call<OutsideProviderInput> c)
    {
        await connect.DisconnectAsync(c.Caller, registry.Find(c.In.Provider)!, c.Client, c.Ct);
        return new None();
    }
}

/// <summary>What a person may see of their own connection at a provider: whether it is there, its label, its scopes, its state (<c>connected</c>, <c>needs_reconnect</c>). Never a token.</summary>
[NoTool("The label of an account is the person's own and personal; a tool is not needed to read it.")]
public sealed class ReadOutsideAccount(OutsideRegistry registry) : Service<OutsideProviderInput, OutsideAccountView>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override Error? Validate(OutsideProviderInput input) => OutsideInputs.Unknown(registry, input.Provider);

    protected override async ValueTask<Result<OutsideAccountView>> Run(Call<OutsideProviderInput> c) =>
        (await c.Sql.QueryAsync(OutsideStore.ViewSql, OutsideStore.ReadView, c.Ct, c.UserId, c.In.Provider)).FirstOrDefault() ?? OutsideStore.NoView(c.In.Provider);
}
