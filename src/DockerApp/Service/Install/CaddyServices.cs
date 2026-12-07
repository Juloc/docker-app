using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web.Settings;
using DockerApp.Caddy;

namespace DockerApp.Install;

// Slice 5, the connection to Caddy (decision 73): the address of Caddy's door is a setting (OPS-03, `install.caddyUrl`), the key is sealed in its own table and never shown again.

/// <summary>Whether Caddy is connected and where its door is. Never the key.</summary>
[NoTool("it is a page of the settings")]
public sealed class ReadCaddyConnection(CaddyKeyStore keys, SettingRules rules) : Service<None, CaddyConnection>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings);

    protected override async ValueTask<Result<CaddyConnection>> Run(Call<None> c)
    {
        var stored = await c.Sql.InstanceAsync(rules, c.Ct);
        var address = stored.TryGetValue(CaddyClient.AddressKey, out var json) && JsonSerializer.Deserialize<string>(json) is { Length: > 0 } a ? a : CaddyClient.DefaultAddress;
        return new CaddyConnection(await keys.IsSetAsync(c.Sql, c.Ct), address, stored);
    }
}

/// <summary>
/// Sets or removes the key of Caddy's connection of the kind "Installation". With it this app can ask Caddy for routes (a step that changes where traffic goes: a fresh proof, AUTH-15). A key of another shape is refused; an empty field changes nothing. The key is sealed and is in
/// no answer, no log and no history line.
/// </summary>
[NoTool("it stores a key (step-up)")]
public sealed class SaveCaddyKey(CaddyKeyStore keys, AuditStore audit) : Service<CaddyKeyInput, None>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.Settings) { StepUp = "docker.caddy.key", Secret = true };

    protected override Error? Validate(CaddyKeyInput input)
    {
        var v = new Validator();
        if (!string.IsNullOrEmpty(input.Key) && !CaddyKeyStore.IsKey(input.Key.Trim())) v.Fail("key", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<CaddyKeyInput> c)
    {
        if (c.In.Remove) { await keys.ClearAsync(c.Tx, c.Ct); await audit.AddAsync(c.Tx, c.Caller.Name, "docker.caddy.key_removed", c.Client.Address, null, c.Ct); }
        else if (!string.IsNullOrEmpty(c.In.Key)) { await keys.SetAsync(c.Tx, c.In.Key.Trim(), c.Ct); await audit.AddAsync(c.Tx, c.Caller.Name, "docker.caddy.key_set", c.Client.Address, null, c.Ct); }
        return default(None);
    }
}
