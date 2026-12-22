using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using DockerApp.Images;

namespace DockerApp.Tests;

/// <summary>The pure rules of image recipes and builds (decision 208): names, tags, addresses, the Dockerfile, the context and the log.</summary>
public class ImageBuildRulesTests
{
    [Theory]
    [InlineData("dev-tools", null)]
    [InlineData("localhost/team/dev-tools", null)]
    [InlineData("localhost:5000/tools", null)]
    [InlineData("docker.io/library/nginx", "name_not_local")]
    [InlineData("ghcr.io/example/app", "name_not_local")]
    [InlineData("example/app", "name_not_local")]
    [InlineData("localhost.example.com/app", "name_not_local")]
    [InlineData("Dev", "name_not_valid")]
    [InlineData("a b", "name_not_valid")]
    [InlineData("localhost/../x", "name_not_valid")]
    [InlineData("", "name_not_valid")]
    public void A_name_is_of_this_machine(string name, string? refusal) => Assert.Equal(refusal, BuildRules.NameRefusal(name));

    [Theory]
    [InlineData("latest", true)]
    [InlineData("1.2-rc_1", true)]
    [InlineData("-x", false)]
    [InlineData("a:b", false)]
    [InlineData("a/b", false)]
    public void A_tag_is_plain(string tag, bool good) => Assert.Equal(good, BuildRules.IsTag(tag));

    private static RecipeInput GitHub(string? url, string? branch = null, string? folder = null) => new("tools", "github", Url: url, Branch: branch, Folder: folder);

    [Theory]
    [InlineData("https://github.com/example/tools", null, null, true)]
    [InlineData("https://github.com/example/tools.git", "dev/x", "a/b", true)]
    [InlineData("http://github.com/example/tools", null, null, false)]
    [InlineData("https://example.com/example/tools", null, null, false)]
    [InlineData("https://192.0.2.4/example/tools", null, null, false)]
    [InlineData("https://user:pw@github.com/example/tools", null, null, false)]
    [InlineData("https://github.com/example", null, null, false)]
    [InlineData("https://github.com/example/tools", "a..b", null, false)]
    [InlineData("https://github.com/example/tools", null, "a/../b", false)]
    [InlineData("https://github.com/example/tools", null, "..", false)]
    public void A_github_source_is_a_public_repository_and_a_folder_inside_it(string url, string? branch, string? folder, bool good) => Assert.Equal(good, BuildRules.Check(GitHub(url, branch, folder)).Error is null);

    [Theory]
    [InlineData("RUN true", "dockerfile_no_from")]
    [InlineData("FROM a\nADD http://192.0.2.1/x /x", "dockerfile_add_url")]
    [InlineData("FROM a\nADD --chown=1 https://example.com/x /x", "dockerfile_add_url")]
    [InlineData("FROM a\nADD \"htt\"p://example.com/x /x", "dockerfile_add_url")]
    [InlineData("FROM a\nADD htt\\\np://example.com/x /x", "dockerfile_add_url")]
    [InlineData("FROM a\nADD [\"http://example.com/x\", \"/x\"]", "dockerfile_add_url")]
    [InlineData("FROM a\nARG U\nADD $U /x", "dockerfile_add_url")]
    [InlineData("FROM a\nONBUILD ADD http://example.com/x /x", "dockerfile_add_url")]
    [InlineData("FROM a\nLABEL io.juloc.docker.build=1", "dockerfile_reserved")]
    [InlineData("FROM a\nADD local.tar /x\nCOPY a $HOME/", null)]
    public void A_dockerfile_is_refused_for_what_may_not_be_built(string text, string? refusal) => Assert.Equal(refusal, BuildRules.Read(text).Error);

    [Fact]
    public void The_base_images_are_named_and_every_from_gets_the_label()
    {
        var read = BuildRules.Read("# escape=\\\nARG V=1\nFROM debian:13-slim AS build\nRUN a \\\n  && b\nFROM \\\n  alpine\nCOPY --from=build /a /a\nCOPY --from=0 /b /b\nCOPY --from=busybox:1 /c /c\n", "LABEL x=1");
        Assert.Null(read.Error);
        Assert.Equal(["debian:13-slim", "alpine", "busybox:1"], read.Images);
        Assert.Equal(7, read.Steps);
        Assert.Equal([3, 6], read.LabelSteps);
        Assert.Equal("# escape=\\\nARG V=1\nFROM debian:13-slim AS build\nLABEL x=1\nRUN a \\\n  && b\nFROM \\\n  alpine\nLABEL x=1\nCOPY --from=build /a /a\nCOPY --from=0 /b /b\nCOPY --from=busybox:1 /c /c\n\n", read.Text);
    }

    [Theory]
    [InlineData("    image: tools\n", true)]
    [InlineData("    image: \"tools:latest\" # mine\n", true)]
    [InlineData("  a: {image: docker.io/library/tools}\n", true)]
    [InlineData("    image: tools:${TAG:-1}\n", true)]
    [InlineData("    image: tools:2\n", false)]
    [InlineData("    image: other/tools\n", false)]
    public void A_compose_text_says_whether_it_uses_a_tag(string line, bool uses) => Assert.Equal(uses, BuildRules.ComposeUses("services:\n" + line, "tools", "latest"));

    private static byte[] Zip(params (string Name, string Text, int Mode)[] files)
    {
        using var all = new MemoryStream();
        using (var zip = new ZipArchive(all, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text, mode) in files)
            {
                var entry = zip.CreateEntry(name);
                entry.ExternalAttributes = mode << 16;
                using var writer = new StreamWriter(entry.Open());
                writer.Write(text);
            }
        return all.ToArray();
    }

    private static (string? Refusal, List<(string Name, bool Run)> Files) Tar(byte[] zip, BuildLimits? limits = null, string folder = "tools")
    {
        using var target = new MemoryStream();
        var refusal = new BuildContext(null!, limits ?? BuildLimits.Default).WriteTar(target, "FROM a\n", zip, folder);
        target.Position = 0;
        var files = new List<(string, bool)>();
        using var reader = new TarReader(target);
        while (reader.GetNextEntry() is { } e) files.Add((e.Name, (e.Mode & UnixFileMode.UserExecute) != 0));
        return (refusal, files);
    }

    private const int Plain = 0x81A4, Runs = 0x81ED, Link = 0xA1FF;

    [Fact]
    public void The_context_is_the_folder_alone_with_the_checked_dockerfile()
    {
        var zip = Zip(("repo-main/tools/Dockerfile", "FROM b\n", Plain), ("repo-main/tools/run.sh", "echo", Runs), ("repo-main/other/x", "no", Plain));
        Assert.Equal("FROM b\n", BuildContext.ReadDockerfile(zip, "tools").Text);
        var (refusal, files) = Tar(zip);
        Assert.Null(refusal);
        Assert.Equal([("Dockerfile", false), ("run.sh", true)], files);
        Assert.Equal("no_dockerfile", BuildContext.ReadDockerfile(zip, "gone").Error);
    }

    [Fact]
    public void A_context_that_leaves_its_folder_holds_a_link_or_is_too_big_is_refused()
    {
        Assert.Equal("context_path", Tar(Zip(("repo-main/tools/../etc/x", "a", Plain))).Refusal);
        Assert.Equal("context_symlink", Tar(Zip(("repo-main/tools/l", "/etc/passwd", Link))).Refusal);
        Assert.Equal("context_too_large", Tar(Zip(("repo-main/tools/a", "12345", Plain)), BuildLimits.Default with { ContextBytes = 4 }).Refusal);
        Assert.Equal("context_too_many", Tar(Zip(("repo-main/tools/a", "1", Plain), ("repo-main/tools/b", "2", Plain)), BuildLimits.Default with { ContextFiles = 1 }).Refusal);
    }

    [Theory]
    [InlineData("node_modules", "node_modules/a/b.js", true)]
    [InlineData("node_modules", "src/node_modules/a.js", false)]
    [InlineData("**/node_modules", "src/node_modules/a.js", true)]
    [InlineData("*.log", "a.log", true)]
    [InlineData("*.log", "logs/a.log", false)]
    [InlineData("**/*.log", "a.log", true)]
    [InlineData("/build/", "build/out", true)]
    [InlineData("docs\n!docs/README.md", "docs/README.md", false)]
    [InlineData("docs\n!docs/README.md", "docs/other.md", true)]
    [InlineData("*\n!src", "src/a.cs", false)]
    [InlineData("*\n!src", "secret.txt", true)]
    [InlineData("# secret.txt\n\nsecre?.[tu]xt", "secret.txt", true)]
    public void A_dockerignore_says_what_is_left_out(string file, string path, bool left) => Assert.Equal(left, new DockerIgnore(file).Excludes(path));

    [Fact]
    public void The_context_leaves_out_what_the_dockerignore_names_but_keeps_the_two_files_the_builder_reads()
    {
        var zip = Zip(("repo-main/tools/Dockerfile", "FROM b\n", Plain), ("repo-main/tools/.dockerignore", "*\n!run.sh\n", Plain), ("repo-main/tools/run.sh", "echo", Runs), ("repo-main/tools/secret.env", "x", Plain),
            ("repo-main/tools/link", "/etc/passwd", Link));
        var (refusal, files) = Tar(zip);
        Assert.Null(refusal);
        Assert.Equal(["Dockerfile", ".dockerignore", "run.sh"], files.Select(f => f.Name));
    }

    [Fact]
    public void The_log_hides_secrets_leaves_out_our_label_steps_and_numbers_the_persons_steps()
    {
        const string text = "FROM a\nENV API_KEY=abcdef123456\nRUN echo\n";
        var log = new BuildLog(TimeProvider.System);
        log.Of(BuildRules.Read(text, "LABEL x=1"), text);
        Assert.True(log.Feed("Step 1/4 : FROM a\n ---> 123\n"));
        Assert.False(log.Feed("Step 2/4 : LABEL x=1\n ---> Running in 1\n"));
        Assert.True(log.Feed("Step 3/4 : ENV API_KEY=abcdef123456\n"));
        Assert.True(log.Feed("Step 4/4 : RUN echo\n"));
        log.Feed("\u001b[91mno\n\u001b[0m");
        log.Feed("the value is abcdef123456\n-----BEGIN " + "PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----\npassword=hunter2-not-real\nhalf");
        log.Flush();
        var all = string.Join('\n', log.Snapshot().Lines.Select(l => l.Text));
        Assert.DoesNotContain("abcdef123456", all);
        Assert.DoesNotContain("AAAA", all);
        Assert.DoesNotContain("hunter2", all);
        Assert.DoesNotContain("LABEL", all);
        Assert.DoesNotContain("\u001b", all);
        Assert.Contains("\nno\n", all);
        Assert.Contains("Step 2/3 : ENV", all);
        Assert.EndsWith("half", all);
        Assert.Equal(3, log.Step);
        for (var i = 0; i < BuildLog.MaxLines + 5; i++) log.Add(new string('x', BuildLog.MaxLine + 100));
        var (lines, dropped) = log.Snapshot();
        Assert.Equal(BuildLog.MaxLines, lines.Count);
        Assert.True(dropped > 0);
        Assert.All(lines, l => Assert.True(l.Text.Length <= BuildLog.MaxLine));
    }
}
