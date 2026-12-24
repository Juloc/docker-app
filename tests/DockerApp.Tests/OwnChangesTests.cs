using DockerApp.Install;

namespace DockerApp.Tests;

/// <summary>The three-way comparison before a file is written anew from its recipe (decision 226), pure.</summary>
public sealed class OwnChangesTests
{
    private const string Base = "services:\n  web:\n    image: registry.example.com/a/web:1.0\n    environment:\n      - KEEP=1\n      - OLD=x\n    ports:\n      - \"8080:80\"\n    volumes:\n      - data:/data\nvolumes:\n  data:\n";
    private const string Recipe = "services:\n  web:\n    image: registry.example.com/a/web:2.0\n    environment:\n      - KEEP=1\n      - NEW=n\n    ports:\n      - \"8080:80\"\n    volumes:\n      - data:/data\nvolumes:\n  data:\n";

    private static FileSet Files(string compose, string env = "") => new(compose, env);

    private static string With(string compose, string line) => compose.Replace("    environment:\n", "    environment:\n" + line);

    private static Compared Compare(string? basis, string mine, string recipe = Recipe) => OwnChanges.Compare("demo", basis is null ? null : Files(basis), Files(mine), Files(recipe));

    private static string Words(Compared c) => string.Join("; ", c.Own) + " | " + string.Join("; ", c.Kept.Select(k => k.Words + (k.OverRecipe ? " !" : "")));

    [Fact]
    public void An_added_and_a_changed_entry_are_kept_and_the_recipes_new_one_arrives_and_its_removal_is_not_kept()
    {
        var mine = With(Base.Replace("KEEP=1", "KEEP=2"), "      - TZ=Europe/Berlin\n");
        var compared = Compare(Base, mine);
        Assert.Equal(" | web KEEP; web TZ", Words(compared));
        var made = OwnChanges.Carry(Files(Recipe), Files(mine), compared.Kept)!;
        Assert.Contains("TZ=Europe/Berlin", made.Compose);
        Assert.Contains("KEEP=2", made.Compose);
        Assert.Contains("NEW=n", made.Compose);
        Assert.DoesNotContain("OLD", made.Compose);
        Assert.Contains("a/web:2.0", made.Compose);
        // the next comparison still knows that these are the person's, though the installer wrote them last
        Assert.Equal(" | web KEEP; web TZ", Words(Compare(made.Compose, made.Compose)));
    }

    [Fact]
    public void A_value_the_new_recipe_changed_too_is_the_persons_and_is_said()
    {
        var compared = Compare(Base, Base.Replace("KEEP=1", "KEEP=2"), Recipe.Replace("KEEP=1", "KEEP=3"));
        Assert.Equal(" | web KEEP !", Words(compared));
    }

    [Theory]
    [InlineData("      - \"8080:80\"\n", "      - \"8080:80\"\n      - \"9000:9000\"\n", "web: ports")]
    [InlineData("      - data:/data\n", "      - data:/data\n      - /srv/media:/media\n", "web: volumes")]
    [InlineData("    ports:\n", "    mem_limit: 1g\n    ports:\n", "web: mem_limit")]
    [InlineData("    ports:\n", "    user: \"1000\"\n    ports:\n", "web: user")]
    [InlineData("registry.example.com/a/web:1.0", "registry.example.com/fork/web:1.0", "web: image")]
    [InlineData("volumes:\n  data:\n", "  cache:\n    image: redis:8\nvolumes:\n  data:\n", "service cache (added)")]
    public void Anything_else_of_its_own_is_not_merged_and_is_named(string from, string to, string where)
    {
        var mine = Base.Replace(from, to, StringComparison.Ordinal);
        Assert.Equal(where + " | ", Words(Compare(Base, mine)));
    }

    [Fact]
    public void A_setting_of_the_settings_file_that_the_recipe_does_not_write_is_kept()
    {
        var compared = OwnChanges.Compare("demo", Files(Base, "A=1\n"), Files(Base, "A=1\nB=2\n"), Files(Recipe, "A=1\n"));
        Assert.Equal(" | settings B", Words(compared));
        Assert.Equal("A=1\nB=2\n", OwnChanges.Carry(Files(Recipe, "A=1\n"), Files(Base, "A=1\nB=2\n"), compared.Kept)!.Env);
    }

    [Fact]
    public void The_long_forms_of_a_file_written_out_from_what_runs_are_no_change()
    {
        const string running = "services:\n  web:\n    image: \"registry.example.com/a/web:1.0\"\n    environment:\n      KEEP: \"${KEEP}\"\n      OLD: \"x\"\n    ports:\n      - mode: \"ingress\"\n        target: 80\n        published: \"8080\"\n        protocol: \"tcp\"\n"
            + "    volumes:\n      - type: \"volume\"\n        source: \"data\"\n        target: \"/data\"\nvolumes:\n  data:\n    name: \"demo_data\"\n";
        var compared = OwnChanges.Compare("demo", Files(Base), Files(running, "KEEP=1\n"), Files(Recipe));
        Assert.Empty(compared.Own);
        Assert.DoesNotContain(compared.Kept, k => k.Service == "web");
    }

    [Fact]
    public void With_nothing_the_installer_wrote_what_the_recipe_lacks_counts_as_own()
    {
        var hand = With(Base.Replace("      - OLD=x\n", ""), "      - TZ=Europe/Berlin\n");
        Assert.Equal(" | web TZ", Words(Compare(null, hand)));
        Assert.Equal("web: labels | web TZ", Words(Compare(null, hand.Replace("    ports:\n", "    labels:\n      - a=b\n    ports:\n"))));
    }
}
