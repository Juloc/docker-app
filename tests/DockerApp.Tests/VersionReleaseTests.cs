using System.Text;
using Base.Data;
using DockerApp.Updates;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>Which version of a catalog app counts (decisions 253 to 255): the pure rule, what asks whom, and the step from migration 031.</summary>
public class VersionReleaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static string Print(int n) => "sha256:" + new string((char)('a' + n), 64);

    private static CatalogData Data(string marks = "", bool needRelease = false, string vetoed = "")
    {
        string[] versions = ["1.0.0", "1.1.0", "1.2.0", "1.3.0-dev.1"];
        var list = string.Join(",", versions.Select((v, i) => "{\"version\":\"" + v + "\",\"fingerprint\":\"" + Print(i) + "\"" + (v == vetoed ? ",\"vetoed\":true" : "") + "}"));
        var data = CatalogFile.Parse(Encoding.UTF8.GetBytes("{\"apps\":[{\"id\":\"demo\",\"versions\":[" + list + "],\"install\":{\"label\":\"Demo\",\"image\":\"registry.example.com/demo/web\",\"compose\":\"services:\\n  web:\\n    image: {{image}}\\n\",\"service\":\"web\",\"port\":80}}]}"));
        Assert.Equal(DockerApp.Machine.CatalogState.Ok, data.State);
        // "1.2.0=held 1.1.0=released"
        var found = marks.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(m => m.Split('=')).ToDictionary(m => "demo@" + m[0], m => m[1]);
        return data with { Marks = found, Dev = needRelease ? DevVersions.NeedRelease : DevVersions.Offered };
    }

    [Theory]
    // marks, dev versions need a release, vetoed, what runs, what an install or repair takes, what is offered as newer
    [InlineData("", false, "", null, "1.3.0-dev.1", null)]                                            // the switch off: a dev version counts
    [InlineData("1.3.0-dev.1=held", false, "", "1.0.0", "1.2.0", "1.2.0")]                            // the newest held: the next older one that is newer
    [InlineData("1.3.0-dev.1=held 1.2.0=held", false, "", "1.0.0", "1.1.0", "1.1.0")]
    [InlineData("1.3.0-dev.1=held 1.2.0=held 1.1.0=held", false, "", "1.0.0", "1.0.0", null)]          // down to the running one: nothing
    [InlineData("1.3.0-dev.1=held 1.2.0=held", false, "", "1.2.0", "1.2.0", null)]                     // held but running: a repair of it, never an older one
    [InlineData("", false, "1.3.0-dev.1", "1.0.0", "1.2.0", "1.2.0")]                                 // vetoed in the file
    [InlineData("", true, "", null, "1.2.0", null)]                                                   // the switch on: a dev version needs a release
    [InlineData("1.3.0-dev.1=released", true, "", "1.2.0", "1.3.0-dev.1", "1.3.0-dev.1")]
    [InlineData("", true, "", "1.3.0-dev.1", "1.3.0-dev.1", null)]                                    // the dev version that runs counts
    [InlineData("1.3.0-dev.1=held", true, "", "1.3.0-dev.1", "1.3.0-dev.1", null)]
    public void The_one_rule(string marks, bool needRelease, string vetoed, string? running, string? install, string? offered)
    {
        var data = Data(marks, needRelease, vetoed);
        Assert.Equal(install, data.InstallVersion("demo", Now, running)?.Version);
        if (running is not null) Assert.Equal(offered, data.Offered("demo", running, Now)?.Version);
    }

    [Fact]
    public void A_release_stands_above_its_own_dev_and_needs_no_release_of_its_own()
    {
        var data = CatalogFile.Parse(Encoding.UTF8.GetBytes("{\"apps\":[{\"id\":\"demo\",\"versions\":[{\"version\":\"1.0.0-dev.2\",\"fingerprint\":\"" + Print(0) + "\"},{\"version\":\"1.0.0\",\"fingerprint\":\"" + Print(1) + "\"}]}]}")) with { Dev = DevVersions.NeedRelease };
        Assert.Equal("1.0.0", data.InstallVersion("demo", Now)?.Version);
        Assert.Equal("1.0.0", data.Offered("demo", "1.0.0-dev.2", Now)?.Version);
    }

    [Fact]
    public void Nothing_because_of_a_mark_says_so_and_the_registry_offers_only_what_the_catalog_knows_and_counts()
    {
        Assert.Equal("not_released", Data("1.0.0=held 1.1.0=held 1.2.0=held 1.3.0-dev.1=held").NoneBecause("demo", Now));
        static UpdateCandidate Tag(string tag) => new("demo", "family", "web", "registry.example.com/demo/web:1.0.0", "registry.example.com/demo/web:" + tag, "1.0.0", tag, "registry", "minor", null, null, null, false, true, false, true);
        Assert.True(Data().Offers(Tag("1.1.0")));
        Assert.False(Data("1.1.0=held").Offers(Tag("1.1.0")));
        Assert.False(Data("", vetoed: "1.1.0").Offers(Tag("1.1.0")));
        Assert.False(Data().Offers(Tag("9.0.0")));                                                        // the catalog does not know it
        Assert.True(Data().Offers(Tag("9.0.0") with { Image = "registry.example.com/other/web:1.0.0", NewRef = "registry.example.com/other/web:9.0.0" }));
        Assert.False(Data().Withheld("registry.example.com/demo/web@" + Print(2), []));
        Assert.True(Data("1.2.0=held").Withheld("registry.example.com/demo/web@" + Print(2), [Print(0)]));
        Assert.False(Data("1.2.0=held").Withheld("registry.example.com/demo/web@" + Print(2), [Print(2)]));   // it runs already
    }

    [Fact]
    public void A_hold_asks_nobody_and_a_release_asks_by_one_constant_of_the_code()
    {
        Assert.True(CatalogData.ReleaseAsks);
        Assert.Equal(DevVersions.Offered, CatalogData.NewDevVersions);
        Assert.True(ReleaseAppVersion.Marks(true).GoesOut);
        Assert.False(ReleaseAppVersion.Marks(false).GoesOut);                                             // written, not switched on
        var hold = new HoldAppVersion(null!, null!, null!, null!, null!).Info;
        var release = new ReleaseAppVersion(null!, null!, null!, null!, null!).Info;
        Assert.False(hold.GoesOut);
        Assert.Null(hold.Undo);                                                                           // no way back that would release without the question
        Assert.Equal(CatalogData.ReleaseAsks, release.GoesOut);
    }

    [Fact]
    public async Task The_marks_come_to_a_database_of_migration_031_with_its_rows_left_as_they_were()
    {
        var admin = AppKit.Database();
        var schema = "u_" + Guid.NewGuid().ToString("N");
        var ct = TestContext.Current.CancellationToken;
        await using (var source = NpgsqlDataSource.Create(admin)) await using (var make = source.CreateCommand("create schema " + schema)) await make.ExecuteNonQueryAsync(ct);
        await using var db = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(admin) { SearchPath = schema }.ConnectionString);
        try
        {
            var before = MigrationSet.From("app", [.. DockerAppHost.Migrations.Scripts.Where(m => string.CompareOrdinal(m.Id, "app/032") < 0)]);
            await new Migrator(db, [before], schema: schema).RunAsync(ct);
            await db.ExecAsync("insert into stacks (id, name, kind, address, database) values ($1, 'demo', 'family', null, null)", ct, Guid.NewGuid());
            var ran = await new Migrator(db, [DockerAppHost.Migrations], schema: schema).RunAsync(ct);
            Assert.Contains("app/032_version_marks", ran);
            Assert.Equal("demo", await db.ScalarAsync<string>("select name from stacks", ct));
            await db.ExecAsync("insert into app_version_marks (app, version, mark, who_kind, who_id) values ('demo', '1.0.0', 'held', 'person', 'x')", ct);
        }
        finally { await using var drop = db.CreateCommand("drop schema " + schema + " cascade"); await drop.ExecuteNonQueryAsync(CancellationToken.None); }
    }
}
