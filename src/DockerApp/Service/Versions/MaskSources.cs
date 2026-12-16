using Base.Data;
using Npgsql;
using DockerApp.Stacks;

namespace DockerApp.Versions;

/// <summary>Builds the <see cref="SecretMask"/> of a stack for what a tool answers (decision 179): the values of the settings file and the secret-looking <c>environment</c> values of the Compose text of the version that runs. Only the app's own memory is used: it keeps no database password and no hub link code after they are written, and never reads a container's environment values.</summary>
internal static class MaskSources
{
    public static async ValueTask<SecretMask> ForStackAsync(StackStore stacks, SqlScope sql, string? stack, CancellationToken ct)
    {
        if (stack is null || await stacks.FindAsync(sql, stack, ct) is not { CurrentVersion: { } cv } row || await stacks.VersionAsync(sql, row.Id, cv, ct) is not { } version) return SecretMask.Shapes;
        return Of(version, null);
    }

    /// <summary>The same for a service that has no SQL handle of its own (an execute service): it reads in a short transaction of its own. <paramref name="newCompose"/> is a text that is not saved yet; its secret-looking values count too.</summary>
    public static async ValueTask<SecretMask> ForStackAsync(StackStore stacks, NpgsqlDataSource db, string? stack, string? newCompose, CancellationToken ct)
    {
        if (stack is null) return Of(null, newCompose);
        await using var tx = await SqlTx.BeginAsync(db, ct);
        var version = await stacks.FindAsync(tx, stack, ct) is { CurrentVersion: { } cv } row ? await stacks.VersionAsync(tx, row.Id, cv, ct) : null;
        return Of(version, newCompose);
    }

    private static SecretMask Of(StackVersion? version, string? newCompose)
    {
        var values = new List<string>();
        if (newCompose is not null) values.AddRange(SecretMask.ComposeSecretValues(newCompose));
        if (version is not null) { values.AddRange(SecretMask.EnvValues(version.Env)); values.AddRange(SecretMask.ComposeSecretValues(version.Compose)); }
        return values.Count == 0 ? SecretMask.Shapes : new SecretMask(values);
    }
}
