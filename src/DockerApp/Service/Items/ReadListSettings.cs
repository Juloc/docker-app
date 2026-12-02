using Base.Core;
using Base.Service;

namespace DockerApp.Items;

/// <summary>The person's own setting of the list (<c>items.hideDone</c>), for the settings page. Any signed-in person may read their own settings. The statement names the person (DATA-03).</summary>
[NoTool("a page setting, not for an AI")]
public sealed class ReadListSettings : Service<None, bool>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<bool>> Run(Call<None> c)
    {
        var rows = await c.Sql.QueryAsync("select exists (select 1 from user_settings where user_id = $1 and key = 'items.hideDone' and value = 'true'::jsonb)", static r => r.GetBoolean(0), c.Ct, c.UserId);
        return rows[0];
    }
}
