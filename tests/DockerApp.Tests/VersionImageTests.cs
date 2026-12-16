using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Exceptions;
using DockerApp.Stacks;
using DockerApp.Versions;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>An exception belongs to the image it was given for (decision 180): a new tag of the same repository keeps it, another repository asks a person again, a stack without exceptions changes image freely, and the migration fills what was granted before. Needs the test database (BASE_TEST_DB).</summary>
public partial class VersionTests
{
    private const string WebRepo = "registry.example.com/demo/web", OtherRepo = "registry.example.com/other/web", Folder = ",\"volumes\":[{\"type\":\"bind\",\"source\":\"/srv/demo/data\",\"target\":\"/data\"}]";

    private static async Task GrantFolderAsync(Rig rig, string repository)
    {
        var granted = await rig.RunAsync(rig.Service<GrantException>(), new NewException("demo", "bind_mount", "/srv/demo/data", "/data", false, false, "", repository));
        Assert.True(granted.Ok, granted.Error?.Code);
    }

    [Fact]
    public async Task A_new_tag_of_the_same_repository_keeps_the_exception_and_saves_without_asking()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        await GrantFolderAsync(rig, WebRepo);
        rig.Compose.Config(Rendered(Web2, Folder));
        rig.Compose.Effect("up", 1, ("demo-web-1", Web2));
        var saved = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", File1.Replace(Web1, Web2), "new tag"), Via.Token);
        Assert.True(saved.Ok, saved.Error?.Code);
        Assert.Equal("3", await rig.ScalarAsync("select max(version) from stack_versions"));
    }

    [Fact]
    public async Task Another_repository_on_a_service_with_an_exception_is_refused_to_a_tool_and_saves_nothing_until_a_person_grants_it_again()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        await GrantFolderAsync(rig, WebRepo);
        var other = OtherRepo + ":1.0";
        rig.Compose.Config(Rendered(other, Folder));
        rig.Compose.Effect("up", 1, ("demo-web-1", other));
        var text = File1.Replace(Web1, other);

        var refused = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", text, "other image"), Via.Token);
        Assert.Equal("exceptions_need_person", refused.Error!.Code);
        Assert.Contains("web", refused.Error.Message);
        Assert.Contains(OtherRepo, refused.Error.Message);
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));                       // nothing was saved

        // the person's look shows the need for the new image, to grant again as for a new exception
        var look = await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", text));
        Assert.Equal(OtherRepo, look.Value!.Refusals.Single(f => f.Needs is not null).Needs!.Image);

        await GrantFolderAsync(rig, OtherRepo);
        var saved = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", text, "other image"), Via.Token);
        Assert.True(saved.Ok, saved.Error?.Code);
        Assert.Equal("3", await rig.ScalarAsync("select max(version) from stack_versions"));
    }

    [Fact]
    public async Task A_stack_without_exceptions_changes_its_image_freely()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var other = OtherRepo + ":1.0";
        rig.Compose.Config(Rendered(other));
        rig.Compose.Effect("up", 1, ("demo-web-1", other));
        var saved = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", File1.Replace(Web1, other), "other image"), Via.Token);
        Assert.True(saved.Ok, saved.Error?.Code);
    }

    [Fact]
    public async Task The_migration_gives_each_earlier_exception_the_repositories_of_the_current_version()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();                                                                                  // web: registry.example.com/demo/web:1.0 and db: postgres:18
        var script = new StreamReader(typeof(DockerAppHost).Assembly.GetManifestResourceStream("migrations/app/016_exception_image.sql")!).ReadToEnd();
        // back to the table as it was before: no column, the old unique index, rows without an image
        await rig.Db.ExecAsync("alter table stack_exceptions drop column image; create unique index stack_exceptions_one on stack_exceptions (stack, kind, value, coalesce(target, ''), read_only, below)", default);
        await rig.Db.ExecAsync("insert into stack_exceptions (id, stack, kind, value, target, granted_by) values (gen_random_uuid(), 'demo', 'bind_mount', '/srv/demo/data', '/data', 'test'), (gen_random_uuid(), 'demo', 'cap_add', 'NET_ADMIN', null, 'test'), (gen_random_uuid(), 'gone', 'port', '81', null, 'test')", default);
        await rig.Db.ExecAsync(script, default);
        var rows = await rig.Db.QueryAsync("select stack || ' ' || kind || ' ' || coalesce(image, '-') from stack_exceptions order by 1", r => r.GetString(0), default);
        Assert.Equal(["demo bind_mount postgres", "demo bind_mount " + WebRepo, "demo cap_add postgres", "demo cap_add " + WebRepo, "gone port -"], rows.Order(StringComparer.Ordinal));
    }
}
