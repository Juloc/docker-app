using System.Text;
using System.Text.Json.Nodes;
using DockerApp.Install;

namespace DockerApp.Tests;

/// <summary>The second-format store entry made from install data (decision 181): pure, through the real catalog parser.</summary>
public class StoreExportTests
{
    private const string Fp = "sha256:1111111111111111111111111111111111111111111111111111111111111111";

    private static CatalogData Catalog(string id, string compose, bool database = false, string? summary = null, string extra = "")
    {
        var install = new JsonObject
        {
            ["label"] = "Demo", ["image"] = "ghcr.io/example/" + id, ["compose"] = compose, ["service"] = "web", ["port"] = 8080, ["database"] = database, ["reach"] = "home",
        };
        if (summary is not null) install["summary"] = new JsonObject { ["en"] = summary };
        var json = "{\"apps\":[{\"id\":\"" + id + "\",\"install\":" + install.ToJsonString() + ",\"versions\":[{\"version\":\"1.2.0\",\"fingerprint\":\"" + Fp + "\"}]}]}";
        var data = CatalogFile.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Equal(DockerApp.Machine.CatalogState.Ok, data.State);
        return data;
    }

    private static StoreExportResult Export(CatalogData c) => StoreExport.Generate(c.Installs[0], c.InstallVersion(c.Installs[0].AppId, DateTimeOffset.UtcNow)?.Version);

    private const string FamilyDb = "services:\n  web:\n    image: {{image}}\n    pull_policy: missing\n    restart: unless-stopped\n    environment:\n      ConnectionStrings__Default: ${DB_CONNECTION}\n    ports:\n      - 8080:8080\n    volumes:\n      - data:/data\n    networks:\n      - default\n      - proxy\nvolumes:\n  data:\nnetworks:\n  proxy:\n    external: true\n";

    [Fact]
    public void A_family_app_with_a_database_becomes_a_valid_entry()
    {
        var r = Export(Catalog("demo", FamilyDb, database: true));
        Assert.Null(r.Skipped);
        var y = r.Yaml!;
        Assert.StartsWith("# Generated", y);
        Assert.Contains("x-matos:\n  id: demo\n  name: Demo\n", y);
        Assert.Contains("role: app", y);
        Assert.Contains("state: third-party", y);
        Assert.Contains("service: web", y);
        Assert.Contains("image: ghcr.io/example/demo:1.2.0", y);
        Assert.DoesNotContain("8080:8080", y);                       // the ui port is not published
        Assert.DoesNotContain("ports:", y);
        Assert.DoesNotContain("proxy", y);                           // the host's network is not carried
        Assert.DoesNotContain("networks:\n  proxy", y);
        Assert.DoesNotContain("consumes", y);
        Assert.Contains("  db:\n    image: postgres:18\n", y);
        Assert.Contains("POSTGRES_PASSWORD: ${DB_PASSWORD}", y);
        Assert.Contains("ConnectionStrings__Default: Host=db;Port=5432;Database=app;Username=app;Password=${DB_PASSWORD};Maximum Pool Size=2", y);
        Assert.Contains("- key: DB_PASSWORD\n      label: Database password\n      type: secret\n      generate: true", y);
        Assert.Contains("volumes:\n  db-data:\n  data:", y);         // both named volumes are declared
        Assert.Contains("- db-data:/var/lib/postgresql", y);
        Assert.Contains("depends_on:\n      - db", y);
        Assert.Contains(StoreExport.SignInNote, y);
        Assert.DoesNotContain("'", y);
        foreach (var key in System.Text.RegularExpressions.Regex.Matches(y, @"\$\{(\w+)").Select(m => m.Groups[1].Value).Distinct())
            Assert.Equal("DB_PASSWORD", key);                        // every ${KEY} is a variable of the entry
    }

    [Fact]
    public void A_bind_mount_is_skipped_with_a_reason()
    {
        var compose = "services:\n  web:\n    image: {{image}}\n    volumes:\n      - /srv/media:/media\nvolumes:\n  data:\n";
        var r = Export(Catalog("bind", compose));
        Assert.Null(r.Yaml);
        Assert.Contains("bind mount", r.Skipped);
        Assert.Contains("bind mount", Export(Catalog("bind2", "services:\n  web:\n    image: {{image}}\n    volumes:\n      - ./data:/data\n")).Skipped);
    }

    [Fact]
    public void A_key_without_a_variable_or_default_is_skipped_and_one_with_a_default_is_fine()
    {
        Assert.Contains("${SECRET_KEY}", Export(Catalog("k", "services:\n  web:\n    image: {{image}}\n    environment:\n      A: ${SECRET_KEY}\n")).Skipped);
        Assert.NotNull(Export(Catalog("k2", "services:\n  web:\n    image: {{image}}\n    environment:\n      A: ${SECRET_KEY:-none}\n      B: ${MAT_PUBLIC_URL}\n")).Yaml);
    }

    [Fact]
    public void A_database_free_app_keeps_its_own_services_and_the_output_is_deterministic()
    {
        var c = Catalog("todo", "services:\n  web:\n    image: {{image}}\n    volumes:\n      - data:/data\n    networks:\n      - default\n      - proxy\n  db:\n    image: postgres:18.7\n    volumes:\n      - db:/var/lib/postgresql\nvolumes:\n  data:\n  db:\nnetworks:\n  proxy:\n    external: true\n");
        var a = Export(c); var b = Export(c);
        Assert.Equal(a.Yaml, b.Yaml);
        Assert.Contains("  db:\n    image: postgres:18.7", a.Yaml);
        Assert.DoesNotContain("variables:", a.Yaml);
        Assert.Contains("- volume: data\n      name: Data", a.Yaml);
        Assert.Contains("networks:\n      - default\n", a.Yaml);
        Assert.DoesNotContain("\r", a.Yaml!);
    }

    [Fact]
    public void A_description_with_a_colon_and_a_hash_is_quoted_and_a_quote_never_stays()
    {
        var r = Export(Catalog("q", "services:\n  web:\n    image: {{image}}\n", summary: "Lists: plan #1 and Bob's \"notes\""));
        Assert.Contains("description: \"Lists: plan #1 and Bob’s \\\"notes\\\"\"", r.Yaml);
        Assert.Equal("Plain text", StoreExport.Q("Plain text"));
        Assert.Equal("\"yes\"", StoreExport.Q("yes"));
        Assert.Equal("\"a\\\\b\"", StoreExport.Q("a\\b"));
        Assert.DoesNotContain("\n", StoreExport.Q("one\ntwo"));
    }

    [Fact]
    public void The_command_writes_one_folder_per_app_and_names_the_skipped()
    {
        var dir = Directory.CreateTempSubdirectory("store-export").FullName;
        try
        {
            var (written, skipped) = StoreExport.Write(Catalog("demo", FamilyDb, database: true), dir, DateTimeOffset.UtcNow);
            Assert.Equal(["demo"], written);
            Assert.Empty(skipped);
            Assert.True(File.Exists(Path.Combine(dir, "demo", "matos.yml")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_system_app_is_skipped_and_a_quoted_command_without_a_variable_stays()
    {
        var c = Catalog("caddy", "services:\n  web:\n    image: {{image}}\n");
        Assert.Equal(StoreExport.SystemReason, StoreExport.Generate(c.Installs[0], "1.0.0", system: true).Skipped);
        var ok = Export(Catalog("cmd", "services:\n  web:\n    image: {{image}}\n    entrypoint:\n      - sh\n      - -c\n      - |\n        echo 'hi'\n        # kept\n"));
        Assert.Null(ok.Skipped);
        Assert.Contains("echo 'hi'", ok.Yaml);
        Assert.Contains("quote", Export(Catalog("env", "services:\n  web:\n    image: {{image}}\n    environment:\n      A: 'x ${MAT_PUBLIC_URL}'\n")).Skipped);
    }
}
