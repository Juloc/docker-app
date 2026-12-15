using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>The guard (decision 100): who may do what to the app itself, the core and every other stack. Pure rules, no engine.</summary>
public class GuardTests
{
    private static readonly IReadOnlySet<string> Listed = new HashSet<string> { "extra-core" };
    private static readonly IReadOnlySet<string> Own = new HashSet<string> { "docker-app-app-1", "docker-app" };

    [Fact]
    public void The_app_itself_is_restarted_by_a_person_but_never_stopped_taken_down_paused_removed_or_updated_by_compose()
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
    public void A_core_stack_is_stopped_taken_down_removed_forgotten_and_updated_by_a_persons_click_at_once_with_no_question()
    {
        foreach (var verb in new[] { "stop", "down", "remove", "forget", "take_over", "start", "restart", "pull", "pause", "unpause", "update" })
        {
            Assert.Null(Guard.Refusal(Standing.Core, verb, Asker.Click(false)));
            Assert.Null(Guard.Refusal(Standing.Core, verb, Asker.Click(true)));
        }
    }

    [Fact]
    public void Any_other_stack_needs_no_question_not_even_for_down_forget_and_take_over_by_a_persons_click()
    {
        foreach (var verb in Guard.Verbs) Assert.Null(Guard.Refusal(Standing.Other, verb, Asker.Click(false)));
    }

    [Fact]
    public void A_tool_or_a_schedule_keeps_the_old_rule_core_and_self_are_refused_and_no_tool_takes_a_stack_down_forgets_it_or_takes_it_over()
    {
        foreach (var standing in new[] { Standing.Core, Standing.Self })
            foreach (var verb in Guard.Verbs) Assert.Equal("protected", Guard.Refusal(standing, verb, Asker.Tool));
        Assert.Equal("protected", Guard.Refusal(Standing.Core, "stop", new Asker(false, true)));        // a yes that is not a person's is none
        Assert.Null(Guard.Refusal(Standing.Other, "stop", Asker.Tool));
        foreach (var verb in new[] { "down", "forget", "take_over" })
        {
            Assert.Equal("protected", Guard.Refusal(Standing.Other, verb, Asker.Tool));
            Assert.Equal("protected", Guard.Refusal(Standing.Other, verb, new Asker(false, true)));
        }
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
    public void Forgetting_and_taking_over_are_never_for_the_app_itself_and_the_guard_asks_no_question()
    {
        Assert.Equal("self_stop", Guard.Refusal(Standing.Self, "forget", Asker.Click(true)));
        Assert.Equal("self_stop", Guard.Refusal(Standing.Self, "forget", Asker.Click(false)));
        Assert.Equal("self_stop", Guard.Refusal(Standing.Self, "take_over", Asker.Click(true)));
        foreach (var standing in new[] { Standing.Other, Standing.Core, Standing.Self })
            foreach (var verb in Guard.Verbs)
                Assert.DoesNotContain("confirm", Guard.Refusal(standing, verb, Asker.Click(false)) ?? "");
    }
}
