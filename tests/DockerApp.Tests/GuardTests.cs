using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>The guard (decision 100): who may do what to the app itself, the core and every other stack. Pure rules, no engine.</summary>
public class GuardTests
{
    private static readonly IReadOnlySet<string> Listed = new HashSet<string> { "extra-core" };
    private static readonly IReadOnlySet<string> Own = new HashSet<string> { "docker-app-app-1", "docker-app" };

    [Fact]
    public void The_app_itself_is_restarted_by_a_person_but_never_stopped_taken_down_paused_removed_or_updated_by_compose_even_with_a_yes()
    {
        foreach (var confirmed in new[] { false, true })
        {
            var person = Asker.Click(confirmed);
            foreach (var verb in new[] { "stop", "down", "pause", "remove" }) Assert.Equal("self_stop", Guard.Refusal(Standing.Self, verb, person));
            Assert.Equal("self_update_by_core_program", Guard.Refusal(Standing.Self, "update", person));
            foreach (var verb in new[] { "restart", "start", "pull", "unpause" }) Assert.Null(Guard.Refusal(Standing.Self, verb, person));
        }
    }

    [Fact]
    public void A_core_stack_stops_for_a_person_only_after_a_yes_and_starts_restarts_pulls_pauses_and_updates_without_one()
    {
        foreach (var verb in new[] { "stop", "down", "remove", "forget" })
        {
            Assert.Equal("confirm_core", Guard.Refusal(Standing.Core, verb, Asker.Click(false)));
            Assert.Null(Guard.Refusal(Standing.Core, verb, Asker.Click(true)));
        }
        foreach (var verb in new[] { "start", "restart", "pull", "pause", "unpause", "update" }) Assert.Null(Guard.Refusal(Standing.Core, verb, Asker.Click(false)));
    }

    [Fact]
    public void Any_other_stack_needs_no_question_except_down_which_always_needs_the_yes()
    {
        foreach (var verb in new[] { "start", "stop", "restart", "pause", "unpause", "pull", "update", "remove" }) Assert.Null(Guard.Refusal(Standing.Other, verb, Asker.Click(false)));
        Assert.Equal("confirm_down", Guard.Refusal(Standing.Other, "down", Asker.Click(false)));
        Assert.Null(Guard.Refusal(Standing.Other, "down", Asker.Click(true)));
    }

    [Fact]
    public void A_tool_or_a_schedule_keeps_the_old_rule_core_and_self_are_refused_and_it_cannot_confirm_a_down()
    {
        foreach (var standing in new[] { Standing.Core, Standing.Self })
            foreach (var verb in Guard.Verbs) Assert.Equal("protected", Guard.Refusal(standing, verb, Asker.Tool));
        Assert.Equal("protected", Guard.Refusal(Standing.Core, "stop", new Asker(false, true)));        // a yes that is not a person's is none
        Assert.Null(Guard.Refusal(Standing.Other, "stop", Asker.Tool));
        Assert.Equal("confirm_down", Guard.Refusal(Standing.Other, "down", new Asker(false, true)));
    }

    [Fact]
    public void The_default_asker_is_the_strict_one()
    {
        Asker nobody = default;
        Assert.False(nobody.Person);
        Assert.Equal("protected", Guard.Refusal(Standing.Core, "stop", nobody));
    }

    [Fact]
    public void The_standing_comes_from_the_own_names_the_protected_list_and_the_core_names_and_the_app_wins()
    {
        Assert.Equal(Standing.Self, Guard.StandingOf(Listed, Own, "docker-app-app-1", "docker-app"));
        Assert.Equal(Standing.Self, Guard.StandingOf(Listed, Own, "docker-app-db-1", "docker-app"));      // the app's own project, the database too
        Assert.Equal(Standing.Core, Guard.StandingOf(Listed, Own, "caddy-caddy-1", "caddy"));              // a core name
        Assert.Equal(Standing.Core, Guard.StandingOf(Listed, Own, "x-1", "extra-core"));                   // DOCKER_PROTECTED
        Assert.Equal(Standing.Other, Guard.StandingOf(Listed, Own, "paperless-web-1", "paperless"));
        Assert.Equal(Standing.Other, Guard.StandingOf(Listed, null, "docker-app-app-1", null));           // own names unknown: the access layer fails closed, the guard cannot tell
        Assert.Equal(Standing.Self, Guard.StandingOfStack(Listed, "docker-app"));
        Assert.Equal(Standing.Core, Guard.StandingOfStack(Listed, "julos"));
        Assert.Equal(Standing.Other, Guard.StandingOfStack(Listed, "paperless"));
    }

    [Fact]
    public void Logs_and_terminals_the_core_is_open_to_a_person_the_app_itself_has_no_terminal_and_a_log_is_for_a_caller_who_may_write()
    {
        Assert.Equal("protected", Guard.LogRefusal(Standing.Core, trusted: false));
        Assert.Null(Guard.LogRefusal(Standing.Core, trusted: true));
        Assert.Null(Guard.LogRefusal(Standing.Self, trusted: true));
        Assert.Null(Guard.LogRefusal(Standing.Other, trusted: false));
        Assert.Null(Guard.TerminalRefusal(Standing.Core, person: true));
        Assert.Equal("protected", Guard.TerminalRefusal(Standing.Core, person: false));
        Assert.Equal("protected", Guard.TerminalRefusal(Standing.Self, person: true));
        Assert.Null(Guard.TerminalRefusal(Standing.Other, person: false));
    }

    [Fact]
    public void Forgetting_a_stack_always_asks_and_is_never_for_the_app_itself_or_a_tool()
    {
        Assert.Equal("confirm_forget", Guard.Refusal(Standing.Other, "forget", Asker.Click(false)));
        Assert.Null(Guard.Refusal(Standing.Other, "forget", Asker.Click(true)));
        Assert.Equal("confirm_core", Guard.Refusal(Standing.Core, "forget", Asker.Click(false)));
        Assert.Equal("self_stop", Guard.Refusal(Standing.Self, "forget", Asker.Click(true)));
        Assert.Equal("confirm_forget", Guard.Refusal(Standing.Other, "forget", new Asker(false, true)));
        Assert.True(Guard.IsQuestion("confirm_forget"));
    }

    [Fact]
    public void Taking_a_stack_into_the_store_asks_once_for_every_stack_the_core_too_and_is_never_for_the_app_itself_or_a_tool()
    {
        Assert.Equal("confirm_take_over", Guard.Refusal(Standing.Other, "take_over", Asker.Click(false)));
        Assert.Null(Guard.Refusal(Standing.Other, "take_over", Asker.Click(true)));
        Assert.Equal("confirm_take_over", Guard.Refusal(Standing.Core, "take_over", Asker.Click(false)));
        Assert.Null(Guard.Refusal(Standing.Core, "take_over", Asker.Click(true)));                        // the same one yes, not a second question
        Assert.Equal("self_stop", Guard.Refusal(Standing.Self, "take_over", Asker.Click(true)));
        Assert.Equal("confirm_take_over", Guard.Refusal(Standing.Other, "take_over", new Asker(false, true)));    // a tool cannot say yes
        Assert.Equal("protected", Guard.Refusal(Standing.Core, "take_over", Asker.Tool));
        Assert.True(Guard.IsQuestion("confirm_take_over"));
    }
}
