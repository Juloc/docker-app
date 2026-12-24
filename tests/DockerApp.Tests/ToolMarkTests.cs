using Base.Service;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>What each tool says of itself (decision 234): whether it gives something to the outside (it then asks the person every time) and whether its answer holds text of strangers or programs.</summary>
public class ToolMarkTests
{
    private static readonly string[] GoesOut =
    [
        "run_schedule", "save_schedule", "set_schedule_paused", "update_stack", "update_stack_guarded", "update_unproven", "install_app", "install_app_from_source", "reinstall_app", "answer_install", "connect_app", "publish_catalog", "terminal_send",
        "review_foreign", "add_nas_backup_target", "stop_container", "stop_stack", "pause_container", "down_stack", "restore_stack_version", "undo_stack_change", "set_database_limit", "adopt_stack", "add_app_source", "start_foreign",
        "set_stack_address", "set_stack_reach", "take_over_stack", "step_back_core_stack", "save_stack_version", "continue_without_backup", "restore_from_backup", "release_app_version",
    ];

    [Fact]
    public async Task Every_tool_says_whether_it_goes_out_and_the_ones_that_do_are_these()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var services = kit.App.Services.GetServices<IService>().ToList();
        Assert.Empty(ToolMarks.UnsaidOut(services));
        var tools = services.Where(s => ToolMarks.IsTool(s.GetType()) && s.GetType().Assembly == typeof(DockerAppHost).Assembly).ToDictionary(s => ToolMarks.Name(s.GetType()), s => s.Info);
        Assert.All(tools, t => Assert.True(t.Value.GoesOut is not null, t.Key + " says nothing"));
        Assert.Equal(GoesOut.Order(StringComparer.Ordinal), tools.Where(t => t.Value.GoesOut == true).Select(t => t.Key).Order(StringComparer.Ordinal));
        // what the AI does by itself: rolling back, restarting, looking for updates, fetching, and the newest version of the same source
        Assert.All(new[] { "rollback_stack", "restart_stack", "restart_container", "check_updates", "pull_stack", "pull_image", "fetch_app_source", "update_apps", "create_network", "run_backup_test", "run_machine_backup", "restore_volume_copy" },
            n => Assert.False(tools[n].GoesOut, n));
    }

    [Fact]
    public async Task Answers_with_text_of_strangers_are_marked_and_the_fixed_ones_are_not()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var tools = kit.App.Services.GetServices<IService>().Where(s => ToolMarks.IsTool(s.GetType())).ToDictionary(s => ToolMarks.Name(s.GetType()), s => s.Info);
        Assert.All(new[] { "container_logs", "read_merged_logs", "terminal_read", "read_action", "read_updates", "deploy_status", "list_app_sources", "read_catalog_apps", "read_install", "install_status", "review_foreign", "read_history",
            "read_stack_detail", "list_stacks", "read_machine", "plan_stack_update", "update_stack", "rollback_stack" }, n => Assert.True(tools[n].ForeignText, n));
        Assert.All(new[] { "read_update_list", "read_update_status", "update_apps", "update_unproven", "check_updates" }, n => Assert.False(tools[n].ForeignText, n));
    }
}
