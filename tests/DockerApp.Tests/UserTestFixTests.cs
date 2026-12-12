using DockerApp.Install;

namespace DockerApp.Tests;

/// <summary>Round 1 of the user test (docs/USER-TEST-2026-12-12.md): the pure parts of the fixes.</summary>
public class UserTestFixTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_reach_field_is_no_answer(string? field)
    {
        Assert.Null(InstallRules.Asked(field));
    }

    [Theory]
    [InlineData("home")]
    [InlineData("internet")]
    public void A_given_reach_stays(string field)
    {
        Assert.Equal(field, InstallRules.Asked(field));
    }

    [Fact]
    public void A_stack_line_names_the_stack_and_never_the_reach_word()
    {
        Assert.Equal(["demo"], DockerApp.History.HistoryRules.Subjects("stack.down", "demo", "kept"));
        Assert.Equal(["demo"], DockerApp.History.HistoryRules.Subjects("stack.restart", "demo", null));
        Assert.Equal(["demo"], DockerApp.History.HistoryRules.Subjects("stack.restart", null, "demo"));
        Assert.Equal(["demo", "version 3"], DockerApp.History.HistoryRules.Subjects("stack.edit", "demo", "version 3"));
        Assert.Equal(["demo-web-1"], DockerApp.History.HistoryRules.Subjects("container.start", "demo", "demo-web-1"));
        Assert.Empty(DockerApp.History.HistoryRules.Subjects("container.start", "demo", "demo"));
    }

    [Fact]
    public void The_history_is_newest_first_by_the_time_it_happened()
    {
        var t = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        DockerApp.History.HistoryLine Line(long id, int minutes) => new(id, t.AddMinutes(minutes), "person", "x", null, "stack.down", "demo", null, "ok", null, null, 0, false);
        var ids = DockerApp.History.HistoryRules.Newest([Line(1, 5), Line(2, -30), Line(3, 40), Line(4, 5)]).Select(l => l.Id).ToArray();
        Assert.Equal([3L, 4L, 1L, 2L], ids);   // a line written late about an earlier time (id 2) does not jump to the top
    }

    [Fact]
    public void A_path_that_already_has_a_query_keeps_it_and_gets_one_question_mark()
    {
        // F16: the sheet link of a row with the list open was "/stacks?open=demo?sheet=..."
        var a = Explorer.Address("/stacks?open=demo", ("sheet", "s:demo"));
        Assert.Equal("/stacks?open=demo&sheet=s%3Ademo", a);
        Assert.Single(a, '?');
    }

    [Fact]
    public void A_word_that_is_named_again_is_replaced_and_an_empty_one_removes_it()
    {
        Assert.Equal("/stacks?open=a&sheet=c%3Ax", Explorer.Address("/stacks?sheet=s:demo&open=a", ("sheet", "c:x")));
        Assert.Equal("/stacks?open=a", Explorer.Address("/stacks?open=a&sheet=s", ("sheet", null)));
        Assert.Equal("/stacks", Explorer.Address("/stacks", ("sheet", "")));
        Assert.Equal("/stacks?f=running", Explorer.Address("/stacks", ("f", "running")));
    }
}
