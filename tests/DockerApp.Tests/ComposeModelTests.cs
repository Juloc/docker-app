using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>The form of a Compose file (decision 72): the text is the truth, an edit changes the lines of the touched fields only, a file the parser cannot hold is text only. Pure, no database.</summary>
public class ComposeModelTests
{
    private const string Plain = """
        # the demo stack
        services:
          web:
            image: registry.example.com/demo/web:1.0   # pinned
            restart: unless-stopped
            ports:
              - "8080:8080"
              # the admin port
              - "127.0.0.1:9000:9000"
            environment:
              DB_HOST: postgres
              DB_PASSWORD: "hunter2"
              MODE: 'fast'
            volumes:
              - data:/data
            healthcheck:
              test: ["CMD", "curl", "-f", "http://localhost/health"]
              interval: 30s
            command: |
              echo "it's: a script
              exec run &
          db:
            image: postgres:18
            environment:
              - POSTGRES_USER=demo
              - POSTGRES_DB=demo
        volumes:
          data:
        """;

    private static ComposeModel Read(string text)
    {
        var r = ComposeModel.Parse(text);
        Assert.True(r.Model is not null, r.Why);
        return r.Model!;
    }

    [Fact]
    public void A_file_that_the_form_changes_nothing_in_comes_back_byte_for_byte_and_the_model_reads_the_fields()
    {
        var model = Read(Plain);
        Assert.Equal(Plain, model.Apply([]).Text);
        var web = model.Services.Single(s => s.Name == "web");
        Assert.Equal("registry.example.com/demo/web:1.0", web.Image.Value);
        Assert.Equal("unless-stopped", web.Restart.Value);
        Assert.Equal(["8080:8080", "127.0.0.1:9000:9000"], web.Ports.Value);
        Assert.Equal([new EnvEntry("DB_HOST", "postgres"), new EnvEntry("DB_PASSWORD", "hunter2"), new EnvEntry("MODE", "fast")], web.Environment.Value);
        Assert.Equal(["data:/data"], web.Volumes.Value);
        Assert.True(web.Image.Editable && web.Ports.Editable && web.Environment.Editable && web.Volumes.Editable);
        var db = model.Services.Single(s => s.Name == "db");
        Assert.Equal([new EnvEntry("POSTGRES_USER", "demo"), new EnvEntry("POSTGRES_DB", "demo")], db.Environment.Value);
        // the same edit as what the file has changes nothing, byte for byte
        var same = model.Apply([new("web", web.Image.Value, web.Restart.Value, web.Ports.Value, web.Environment.Value, web.Volumes.Value)]);
        Assert.Equal(Plain, same.Text);
    }

    [Fact]
    public void An_edit_changes_only_the_touched_lines_and_keeps_comments_and_unknown_keys()
    {
        var model = Read(Plain);
        var result = model.Apply([new("web", Image: "registry.example.com/demo/web:1.1")]);
        Assert.Equal(Plain.Replace("web:1.0   # pinned", "web:1.1   # pinned"), result.Text);
        // a port added keeps the one that stays with its comment in front of it
        var ports = model.Apply([new("web", Ports: ["8080:8080", "127.0.0.1:9000:9000", "9100:9100"])]);
        Assert.Contains("      # the admin port\n      - \"127.0.0.1:9000:9000\"\n      - \"9100:9100\"\n    environment:", ports.Text);
        Assert.Equal(Plain.Replace("      - \"9100:9100\"\n", ""), ports.Text!.Replace("      - \"9100:9100\"\n", ""));
        // a port taken away takes its comment with it, nothing else
        var fewer = model.Apply([new("web", Ports: ["8080:8080"])]);
        Assert.Equal(Plain.Replace("      # the admin port\n      - \"127.0.0.1:9000:9000\"\n", ""), fewer.Text);
        // the healthcheck, the command with its block text and the volumes of the file stay
        Assert.Contains("test: [\"CMD\", \"curl\", \"-f\", \"http://localhost/health\"]", fewer.Text);
        Assert.Contains("echo \"it's: a script", fewer.Text);
        // reparsing what was written gives the same model
        Assert.Equal(["8080:8080"], Read(fewer.Text!).Services[0].Ports.Value);
    }

    [Fact]
    public void The_environment_keeps_a_value_that_the_form_did_not_send_and_writes_a_map_or_a_list_as_the_file_does()
    {
        var model = Read(Plain);
        var kept = model.Apply([new("web", Environment: [new("DB_HOST", "db"), new("DB_PASSWORD", null), new("MODE", null), new("NEW_ONE", "x y")])]);
        Assert.Contains("      DB_HOST: \"db\"\n      DB_PASSWORD: \"hunter2\"\n      MODE: 'fast'\n      NEW_ONE: \"x y\"\n", kept.Text);
        var list = model.Apply([new("db", Environment: [new("POSTGRES_USER", null), new("POSTGRES_DB", "other"), new("EXTRA", "a b")])]);
        Assert.Contains("      - POSTGRES_USER=demo\n      - POSTGRES_DB=other\n      - \"EXTRA=a b\"\n", list.Text);
        Assert.Equal("duplicate", model.Apply([new("web", Environment: [new("A", "1"), new("A", "2")])]).Code);
        Assert.Equal("invalid", model.Apply([new("web", Environment: [new("1 A", "1")])]).Code);
    }

    [Fact]
    public void A_field_the_file_does_not_have_is_added_at_the_end_of_its_service_and_an_emptied_one_goes()
    {
        var model = Read(Plain);
        var added = model.Apply([new("db", Restart: "always", Ports: ["5432:5432"], Volumes: ["pg:/var/lib/postgresql"])]);
        Assert.Contains("      - POSTGRES_DB=demo\n    restart: always\n    ports:\n      - \"5432:5432\"\n    volumes:\n      - \"pg:/var/lib/postgresql\"\nvolumes:\n  data:", added.Text);
        var gone = model.Apply([new("web", Restart: "", Volumes: [])]);
        Assert.DoesNotContain("restart:", gone.Text);
        Assert.DoesNotContain("data:/data", gone.Text);
        Assert.Contains("healthcheck:", gone.Text);
        // "no" must be quoted, or Compose reads a false
        Assert.Contains("restart: \"no\"", model.Apply([new("db", Restart: "no")]).Text);
        Assert.Equal("required", model.Apply([new("web", Image: " ")]).Code);
        Assert.Equal("invalid", model.Apply([new("web", Restart: "sometimes")]).Code);
        Assert.Equal("unknown_service", model.Apply([new("nope", Image: "x")]).Code);
    }

    [Fact]
    public void A_list_at_the_indent_of_its_key_and_crlf_lines_round_trip()
    {
        const string same = "services:\r\n  web:\r\n    image: a/b:1\r\n    ports:\r\n    - \"80:80\"\r\n    - 81:81\r\n    labels:\r\n    - x=y\r\n";
        var model = Read(same);
        Assert.Equal(same, model.Apply([]).Text);
        Assert.Equal(["80:80", "81:81"], model.Services[0].Ports.Value);
        Assert.Equal(same.Replace("    - 81:81\r\n", ""), model.Apply([new("web", Ports: ["80:80"])]).Text);
    }

    [Theory]
    [InlineData("services:\n  web: &w\n    image: a\n", "anchors_or_tags")]
    [InlineData("x-common: &c\n  restart: always\nservices:\n  web:\n    <<: *c\n    image: a\n", "anchors_or_tags")]
    [InlineData("services:\n  web:\n    image: a\n---\nservices:\n  w2:\n    image: b\n", "multi_document")]
    [InlineData("services:\n\tweb:\n    image: a\n", "tabs")]
    [InlineData("services:\n  web:\n    image: a\n    command: \"one\n      two\"\n", "multi_line")]
    [InlineData("services:\n  web:\n    image: a\n    ports: [\n      \"80:80\" ]\n", "multi_line")]
    [InlineData("version: '3'\n", "no_services")]
    [InlineData("services:\n  web:\n    image: a\n  web:\n    image: b\n", "duplicate_key")]
    [InlineData("services:\n  web:\n    image: a\n    image: b\n", "duplicate_key")]
    [InlineData("", "empty")]
    [InlineData("services:\n  web: {image: a}\n", "services_shape")]
    public void A_file_the_parser_cannot_hold_is_refused_with_a_reason_and_never_guessed(string text, string why) => Assert.Equal(why, ComposeModel.Parse(text).Why);

    [Fact]
    public void A_field_in_a_shape_the_form_does_not_hold_is_read_only_and_an_edit_of_it_is_refused()
    {
        const string text = "services:\n  web:\n    image: a/b:1\n    ports:\n      - target: 80\n        published: 8080\n    environment: {A: b}\n    volumes: [\"x:/x\"]\n    restart: \"al\\u0061ys\"\n";
        var model = Read(text);
        var web = model.Services[0];
        Assert.True(web.Image.Editable);
        Assert.False(web.Ports.Editable);
        Assert.False(web.Environment.Editable);
        Assert.False(web.Volumes.Editable);
        Assert.False(web.Restart.Editable);
        Assert.Equal("not_editable", model.Apply([new("web", Ports: ["81:81"])]).Code);
        Assert.Equal(text, model.Apply([new("web", Ports: null)]).Text);
        Assert.Contains("image: a/b:2", model.Apply([new("web", Image: "a/b:2")]).Text);
    }

    [Fact]
    public void Secret_names_are_told_by_their_words()
    {
        foreach (var n in new[] { "DB_PASSWORD", "api_key", "SECRET_X", "TOKEN", "PRIVATE_THING" }) Assert.True(ComposeModel.IsSecretName(n), n);
        foreach (var n in new[] { "DB_HOST", "MODE", "PORT" }) Assert.False(ComposeModel.IsSecretName(n), n);
    }
}

public class LineDiffTests
{
    [Fact]
    public void A_difference_marks_new_and_gone_lines_and_folds_the_rest()
    {
        var before = string.Join('\n', Enumerable.Range(1, 30).Select(i => "line " + i)) + "\n";
        var after = before.Replace("line 15\n", "line 15 changed\n") + "line 31\n";
        var all = LineDiff.Compute(before, after);
        Assert.Equal((2, 1), LineDiff.Counts(all));
        Assert.Equal(31, all.Count(l => l.Op != '-'));
        var hunks = LineDiff.Hunks(all, 2);
        Assert.Contains(hunks, l => l.Op == '~' && l.Skipped > 0);
        Assert.Contains(hunks, l => l.Op == '-' && l.Text == "line 15" && l.OldNo == 15);
        Assert.Contains(hunks, l => l.Op == '+' && l.Text == "line 31" && l.NewNo == 31);
        Assert.Equal((0, 0), LineDiff.Counts(LineDiff.Compute("a\nb\n", "a\r\nb\r\n")));
    }
}
