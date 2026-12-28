using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>The line that brings a value of .env into a container (decision 258): added, left alone, taken away, and the places that still name it.</summary>
public class EnvReferenceTests
{
    private const string File1 = "services:\n  web:\n    image: a:1\n    environment:\n      # mode\n      MODE: fast\n      A: \"${A}\"\n  job:\n    image: a:1\n    environment:\n      - A\n  db:\n    image: b:1\n";

    [Fact]
    public void A_service_that_names_the_variable_stays_and_another_gets_one_line()
    {
        var made = ComposeModel.Refer(File1, "A", "*");
        Assert.Null(made.Problem);
        Assert.Empty(made.Own);
        Assert.Equal(File1 + "    environment:\n      A: \"${A}\"\n", made.Text);
        Assert.Equal("env_no_service", ComposeModel.Refer(File1, "B", null).Problem);
        Assert.Equal("env_no_service", ComposeModel.Refer(File1, "B", "nobody").Problem);
    }

    [Fact]
    public void Removing_takes_the_exact_reference_only_and_keeps_every_other_line()
    {
        var file = File1 + "    environment:\n      A: \"${A}\"\n    labels:\n      x: \"${A:-y}\"\n      y: \"$$A\"\n# ${A}\n";
        var without = ComposeModel.Unrefer(file, "A");
        Assert.Equal(File1.Replace("      A: \"${A}\"\n", "") + "    labels:\n      x: \"${A:-y}\"\n      y: \"$$A\"\n# ${A}\n", without);
        var places = ComposeModel.Naming(without, "A");
        Assert.Equal(["job", "db"], places.Select(p => p.Service));
    }

    [Theory]
    [InlineData("services:\n  web: &w\n    image: a:1\n")]
    [InlineData("services:\n  web:\n    image: a:1\n    environment: []\n")]
    public void A_file_or_block_the_form_cannot_change_is_refused(string file) => Assert.Equal("env_not_editable", ComposeModel.Refer(file, "A", null).Problem);

    [Fact]
    public void A_typed_secret_goes_into_the_settings_under_a_name_that_holds_nothing_else()
    {
        var model = ComposeModel.Parse("services:\n  web:\n    environment:\n      DB_PASSWORD: \"${PW}\"\n      API_KEY: old\n  db:\n    environment:\n      DB_PASSWORD: \"${SHARED}\"\n      X: \"${SHARED}\"\n").Model!;
        var typed = model.Typed([
            new ServiceEdit("web", Environment: [new("DB_PASSWORD", "one"), new("API_KEY", "two"), new("POSTGRES_PASSWORD_FILE", "/run/s")]),
            new ServiceEdit("db", Environment: [new("DB_PASSWORD", "three"), new("X", null)])], "PW=old\nSHARED=s\nAPI_KEY=other\n");
        Assert.Equal(["${PW}", "${web_API_KEY}", "/run/s"], typed.Edits[0].Environment!.Select(e => e.Value));
        Assert.Equal("${DB_PASSWORD}", typed.Edits[1].Environment![0].Value);
        Assert.Equal([new EnvSetting("PW", "one"), new("web_API_KEY", "two"), new("DB_PASSWORD", "three")], typed.Settings);
    }
}
