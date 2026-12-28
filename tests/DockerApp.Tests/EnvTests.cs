using Base.Data;
using Base.Service;
using DockerApp.Machine;
using System.Net;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Tests;

/// <summary>The settings (.env) of a stack (decision 89): the pure file model; the pages are in SettingsPageTests.</summary>
public partial class VersionTests
{
    [Fact]
    public void The_env_file_reads_quotes_and_comments_and_a_change_touches_only_its_line()
    {
        var text = "# header\nA=1\nB=\"two words\" # note\nC='x$y'\n\nSECRET_KEY=abc # not part\n";
        var parsed = EnvFile.Parse(text);
        Assert.Null(parsed.Why);
        Assert.Equal(["A", "B", "C", "SECRET_KEY"], parsed.Vars.Select(v => v.Name));
        Assert.Equal(["1", "two words", "x$y", "abc"], parsed.Vars.Select(v => v.Value));
        var set = EnvFile.Set(text, "A", "9")!;
        Assert.Equal(text.Replace("A=1", "A=9"), set);
        var removed = EnvFile.Remove(text, "A")!;
        Assert.Equal(text.Replace("A=1\n", ""), removed);
        var added = EnvFile.Set(text, "NEW_ONE", "v")!;
        Assert.StartsWith(text, added);
        Assert.Contains("NEW_ONE=v", added);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("two words")]
    [InlineData("a\"b'c$d\\e")]
    [InlineData("")]
    [InlineData("# not a comment")]
    public void A_value_survives_encode_and_parse(string value)
    {
        var line = EnvFile.Encode("X", value);
        Assert.Equal(value, EnvFile.Parse(line + "\n").Vars.Single().Value);
    }

    [Fact]
    public void A_value_over_several_lines_makes_the_file_text_only_and_names_are_checked()
    {
        Assert.NotNull(EnvFile.Parse("A=\"one\ntwo\"\n").Why);
        Assert.True(EnvFile.ValidName("APP_PORT"));
        Assert.False(EnvFile.ValidName("1APP"));
        Assert.False(EnvFile.ValidName("A B"));
        Assert.False(EnvFile.ValidValue("a\nb"));
    }
}
