using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>The changes of the settings page (decision 264), each on the version's text byte for byte: comments and order stay, and where a value is stored is the app's business.</summary>
public class StackChangerTests
{
    private const string File1 = "# my stack\nservices:\n  web:\n    image: registry.example.com/team/web:1.2.0   # pinned\n    restart: unless-stopped\n    ports:\n      # the page\n      - \"127.0.0.1:8080:80\"  # local\n      - \"9000:9000\"\n" +
        "    environment:\n      # how\n      MODE: fast\n      DB_PASSWORD: \"${PW}\"\n    volumes:\n      - data:/data\n      - /srv/demo:/own:ro\n  db:\n    image: postgres:18\n\nvolumes:\n  data:\n";

    private const string Env1 = "# settings\nPW=old-value\nLOST=1\n";

    private static (string Compose, string Env) Made(SettingChange change, string compose = File1, string env = Env1)
    {
        var made = StackChanger.Apply(compose, env, change);
        Assert.Null(made.Problem);
        return (made.Compose!, made.Env!);
    }

    [Fact]
    public void A_value_in_the_file_is_changed_in_its_line_and_one_in_the_settings_file_there()
    {
        Assert.Equal((File1.Replace("MODE: fast", "MODE: slow"), Env1), Made(new("var.set", "web", "MODE", "slow")));
        Assert.Equal((File1, Env1.Replace("PW=old-value", "PW=new-value")), Made(new("var.set", "web", "DB_PASSWORD", "new-value")));
        Assert.Equal((File1, Env1.Replace("LOST=1", "LOST=2")), Made(new("var.set", null, "LOST", "2")));
        var secret = Made(new("var.set", "web", "MODE", "Abc123!xyz-Abc123"));
        Assert.Equal(File1.Replace("MODE: fast", "MODE: \"${MODE}\""), secret.Compose);
        Assert.Equal(Env1 + "MODE='Abc123!xyz-Abc123'\n", secret.Env);
        Assert.Equal("env_unchanged", StackChanger.Apply(File1, Env1, new("var.set", "web", "MODE", "fast")).Problem);
    }

    [Fact]
    public void A_variable_is_added_taken_away_and_given_to_a_service()
    {
        var added = Made(new("var.add", "db", "TZ", "Europe/Berlin"));
        Assert.Equal(File1.Replace("    image: postgres:18\n", "    image: postgres:18\n    environment:\n      TZ: \"${TZ}\"\n"), added.Compose);
        Assert.Equal(Env1 + "TZ=Europe/Berlin\n", added.Env);
        Assert.Equal("env_name_taken", StackChanger.Apply(File1, Env1, new("var.add", "web", "MODE", "x")).Problem);

        Assert.Equal((File1.Replace("      MODE: fast\n", ""), Env1), Made(new("var.remove", "web", "MODE")));
        Assert.Equal((File1.Replace("      DB_PASSWORD: \"${PW}\"\n", ""), Env1.Replace("PW=old-value\n", "")), Made(new("var.remove", "web", "DB_PASSWORD")));
        Assert.Equal((File1, Env1.Replace("LOST=1\n", "")), Made(new("var.remove", null, "LOST")));
        Assert.Equal(File1.Replace("      DB_PASSWORD: \"${PW}\"\n", "      DB_PASSWORD: \"${PW}\"\n      LOST: \"${LOST}\"\n"), Made(new("var.reach", "web", "LOST")).Compose);
    }

    [Fact]
    public void A_new_storage_place_of_its_own_is_declared_at_the_top_and_a_folder_is_not()
    {
        Assert.Equal(File1.Replace("    image: postgres:18\n", "    image: postgres:18\n    volumes:\n      - pg:/var/lib/postgresql\n").Replace("  data:\n", "  data:\n  pg:\n"),
            Made(new("storage.add", "db", Source: "pg", Target: "/var/lib/postgresql")).Compose);
        Assert.Equal(File1.Replace("      - /srv/demo:/own:ro\n", "      - /srv/demo:/own:ro\n      - data:/again:ro\n"), Made(new("storage.add", "web", Source: "data", Target: "/again", ReadOnly: true)).Compose);
        Assert.Equal(File1.Replace("      - /srv/demo:/own:ro\n", "      - /srv/demo:/own:ro\n      - /mnt/x:/x\n"), Made(new("storage.add", "web", Source: "/mnt/x", Target: "/x")).Compose);

        const string bare = "services:\n  web:\n    image: a:1\n";
        Assert.Equal(bare + "    volumes:\n      - cache:/cache\n\nvolumes:\n  cache:\n", Made(new("storage.add", "web", Source: "cache", Target: "/cache"), bare, "").Compose);
        Assert.Equal("target_taken", StackChanger.Apply(File1, Env1, new("storage.add", "web", Source: "x", Target: "/data")).Problem);
        Assert.Equal("target", StackChanger.Apply(File1, Env1, new("storage.add", "web", Source: "x", Target: "data")).Field);
        Assert.Equal("name", StackChanger.Apply(File1, Env1, new("storage.add", "web", Source: "a b", Target: "/x")).Field);
    }

    [Fact]
    public void A_storage_place_goes_and_its_declaration_stays_to_be_chosen_again()
    {
        Assert.Equal(File1.Replace("      - data:/data\n", ""), Made(new("storage.remove", "web", Index: 0)).Compose);
        var model = ComposeModel.Parse(File1.Replace("      - data:/data\n", "")).Model!;
        Assert.Equal(["data"], model.OwnPlaces());
    }

    [Fact]
    public void The_place_and_read_only_of_a_mount_are_changed_in_its_line()
    {
        Assert.Equal(File1.Replace("      - data:/data\n", "      - data:/store:ro\n"), Made(new("storage.set", "web", Index: 0, Target: "/store", ReadOnly: true)).Compose);
        Assert.Equal(File1.Replace("/srv/demo:/own:ro", "/srv/demo:/own"), Made(new("storage.set", "web", Index: 1, Target: "/own")).Compose);
        Assert.Equal("env_unchanged", StackChanger.Apply(File1, Env1, new("storage.set", "web", Index: 1, Target: "/own", ReadOnly: true)).Problem);
        Assert.Equal("target_taken", StackChanger.Apply(File1, Env1, new("storage.set", "web", Index: 1, Target: "/data", ReadOnly: true)).Problem);
    }

    [Fact]
    public void A_port_is_changed_added_and_removed_in_its_line_and_its_comments_stay()
    {
        Assert.Equal(File1.Replace("\"127.0.0.1:8080:80\"", "\"127.0.0.1:8081:80\""), Made(new("port.set", "web", Index: 0, Host: "8081", Container: "80", OwnOnly: true)).Compose);
        Assert.Equal(File1.Replace("\"127.0.0.1:8080:80\"", "\"8080:80\""), Made(new("port.set", "web", Index: 0, Host: "8080", Container: "80", OwnOnly: false)).Compose);
        Assert.Equal(File1.Replace("      - \"9000:9000\"\n", "      - \"9000:9000\"\n      - \"127.0.0.1:5000:50\"\n"), Made(new("port.set", "web", Host: "5000", Container: "50", OwnOnly: true)).Compose);
        Assert.Equal(File1.Replace("      - \"9000:9000\"\n", ""), Made(new("port.remove", "web", Index: 1)).Compose);
        Assert.Equal("container", StackChanger.Apply(File1, Env1, new("port.set", "web", Host: "1", Container: "70000")).Field);
        // a number that stands in .env is changed there
        const string referred = "services:\n  web:\n    ports:\n      - \"${PORT}:80\"\n";
        Assert.Equal((referred, "PORT=82\n"), Made(new("port.set", "web", Index: 0, Host: "82", Container: "80"), referred, "PORT=81\n"));
    }

    [Fact]
    public void The_program_changes_its_image_and_restart_rule_and_an_older_version_is_known()
    {
        Assert.Equal(File1.Replace("web:1.2.0", "web:1.3.0").Replace("restart: unless-stopped", "restart: always"),
            Made(new("program", "web", Image: "registry.example.com/team/web:1.3.0", Restart: "always")).Compose);
        Assert.True(StackChanger.Older("a/web:1.2.0", "a/web:1.1.9"));
        Assert.True(StackChanger.Older("a/web:v2", "a/web:1.9"));
        Assert.False(StackChanger.Older("a/web:1.2", "a/web:1.2.1"));
        Assert.False(StackChanger.Older("a/web:latest", "a/web:1.0"));
        Assert.False(StackChanger.Older("a/web:2", "a/other:1"));
    }

    [Fact]
    public void The_settings_read_the_same_for_a_value_in_the_file_and_in_env_and_a_secret_only_by_name()
    {
        var model = ComposeModel.Parse(File1).Model!;
        var read = StackSettingsReader.Read(model, File1, Env1, null);
        var web = read.Services[0];
        Assert.Equal([("MODE", "fast"), ("DB_PASSWORD", null)], web.Variables.Select(v => (v.Name, v.Value)));
        Assert.Equal(("LOST", "1", false), (read.Loose[0].Name, read.Loose[0].Value, read.Loose[0].Arrives));
        Assert.Equal([("data", "/data", false, false), ("/srv/demo", "/own", true, true)], web.Mounts!.Select(m => (m.Source, m.Target, m.Folder, m.ReadOnly)));
        Assert.Equal([("8080", "80", true), ("9000", "9000", false)], web.Ports!.Select(p => (p.Host, p.Container, p.OwnOnly)));
        Assert.Equal("old-value", StackSettingsReader.Read(model, File1, Env1, "web/DB_PASSWORD").Services[0].Variables[1].Value);
    }

    [Fact]
    public void The_text_shows_a_secret_as_dots_and_gives_it_back_untouched()
    {
        const string file = "services:\n  web:\n    environment:\n      DB_PASSWORD: \"hunter2\"   # keep\n      - API_KEY=abc123\n";
        var shown = TextDots.Hide(file);
        Assert.DoesNotContain("hunter2", shown);
        Assert.DoesNotContain("abc123", shown);
        Assert.Equal((file, 0), TextDots.Restore(file, shown));
        Assert.Equal((file.Replace("# keep", "# kept"), 0), TextDots.Restore(file, shown.Replace("# keep", "# kept")));
        Assert.Equal((null, 4), TextDots.Restore(file, shown.Replace("DB_PASSWORD", "OTHER_PASSWORD")));
    }
}
