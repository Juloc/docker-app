using System.Text;
using System.Text.Json;
using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Deploy;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The deploy tools on a started app with a stand-in deployer and Docker engine (docs/DEPLOY-TOOLS.md): the job is signed, the protected names and the stacks that need a guard are refused before the deployer is asked, the limits hold,
/// the lines of the history carry image references and nothing else, and the log tool never reads a protected log. Needs the test database (BASE_TEST_DB).
/// </summary>
public class DeployTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";
    private const string Job = "0123456789abcdef0123456789abcdef";
    private const string Health = "{\"web\":{\"host\":\"app.example.com\",\"path\":\"/health\"}}";

    private static async Task<AppKit> StartAsync(FakeDeployer deployer, FakeEngine? engine = null, string? protectedNames = "julos,caddy") =>
        await AppKit.StartAsync(more: b =>
        {
            b.Configuration["DOCKER_DEPLOYER_SOCKET"] = deployer.Path;
            b.Configuration["DOCKER_DEPLOYER_KEY"] = deployer.KeyPath;
            b.Configuration["DOCKER_HEALTH"] = deployer.HealthPath;
            if (engine is not null)
            {
                b.Configuration["DOCKER_SOCKET"] = engine.Path;
                b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            }
            if (protectedNames is not null) b.Configuration["DOCKER_PROTECTED"] = protectedNames;
        });

    private static async Task<Result<TOut>> CallAsync<TService, TIn, TOut>(AppKit kit, string token, TIn input) where TService : Service<TIn, TOut>
    {
        await using var scope = kit.App.Services.CreateAsyncScope();
        var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
        request.Enter();
        await request.ResolveCallerAsync(token, TestContext.Current.CancellationToken);
        return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, TestContext.Current.CancellationToken);
    }

    private static string Accepted(string extra = "") =>
        "{\"ok\":true,\"code\":\"ok\",\"data\":{\"job\":\"" + Job + "\",\"commit\":\"" + Commit + "\",\"changes\":[{\"service\":\"web\",\"old\":\"ghcr.io/o/web:1\",\"new\":\"ghcr.io/o/web:2\"}]" + extra + "}}";

    [Fact]
    public void A_job_is_signed_with_the_key_and_valid_for_one_minute()
    {
        var now = DateTimeOffset.UtcNow;
        var line = DeployClient.Envelope(FakeDeployer.Key, "stack.plan", "Chief", "plan_stack_update", now, ("stack", "web"));
        using var env = JsonDocument.Parse(line);
        var text = env.RootElement.GetProperty("job").GetString()!;
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(FakeDeployer.Key, Encoding.UTF8.GetBytes(text))).ToLowerInvariant(), env.RootElement.GetProperty("sig").GetString());
        var job = JsonDocument.Parse(text).RootElement;
        Assert.Equal(now.ToUnixTimeSeconds() + 60, job.GetProperty("exp").GetInt64());
        Assert.Equal(32, job.GetProperty("nonce").GetString()!.Length);
        Assert.NotEqual(job.GetProperty("nonce").GetString(), JsonDocument.Parse(JsonDocument.Parse(DeployClient.Envelope(FakeDeployer.Key, "stack.plan", "Chief", "t", now)).RootElement.GetProperty("job").GetString()!).RootElement.GetProperty("nonce").GetString());
    }

    [Fact]
    public void The_health_file_is_read_strictly_and_a_wrong_row_empties_the_whole_file()
    {
        Assert.Equal("app.example.com", HealthFile.Parse(Encoding.UTF8.GetBytes(Health))["web"].Host);
        foreach (var bad in new[] { "[]", "{\"web\":{\"host\":\"a b\",\"path\":\"/\"}}", "{\"web\":{\"host\":\"a.example.com\",\"path\":\"/h?x=1\"}}", "{\"web\":{\"host\":\"a.example.com\",\"path\":\"/\",\"header\":\"x\"}}",
                                    "{\"web\":{\"host\":\"a.example.com\"}}", "{\"web\":{\"host\":\"a.example.com\",\"path\":\"/\"},\"web\":{\"host\":\"b.example.com\",\"path\":\"/\"}}", "{\"Web\":{\"host\":\"a.example.com\",\"path\":\"/\"}}", "not json" })
            Assert.Empty(HealthFile.Parse(Encoding.UTF8.GetBytes(bad)));
    }

    [Fact]
    public async Task A_protected_stack_or_container_is_refused_before_the_deployer_or_docker_is_asked()
    {
        await using var deployer = new FakeDeployer();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(deployer, engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        engine.Clear();
        Assert.Equal("protected", (await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("julos"))).Error!.Code);
        Assert.Equal("protected", (await CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(kit, owner.Token, new("caddy"))).Error!.Code);
        Assert.Equal("protected", (await CallAsync<RollbackStack, StackInput, DeployStarted>(kit, owner.Token, new("julos"))).Error!.Code);
        Assert.Equal("protected", (await CallAsync<PlanStackUpdate, StackInput, StackPlan>(kit, owner.Token, new("julos"))).Error!.Code);
        Assert.Equal("protected", (await CallAsync<StopContainer, ContainerInput, ActionId>(kit, owner.Token, new("julos"))).Error!.Code);
        Assert.Empty(deployer.Cmds());
        Assert.Empty(engine.Writes());
        Assert.Empty(await kit.AuditAsync("deploy."));
    }

    [Fact]
    public async Task Names_that_are_no_names_and_commits_that_are_no_commits_never_get_to_the_deployer()
    {
        await using var deployer = new FakeDeployer();
        await using var kit = await StartAsync(deployer);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        foreach (var stack in new[] { "../etc", "A", "a b", "", "-x", new string('a', 64) })
            Assert.Equal("invalid", (await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new(stack))).Error!.Code);
        Assert.Equal("invalid", (await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("web", "main"))).Error!.Code);
        Assert.Empty(deployer.Cmds());
    }

    [Fact]
    public async Task A_stack_with_a_health_row_takes_the_guarded_update_only_and_a_guarded_update_needs_the_row()
    {
        await using var deployer = new FakeDeployer(Health);
        await using var kit = await StartAsync(deployer);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        Assert.Equal("use_guarded", (await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("web"))).Error!.Code);
        Assert.Equal("no_health", (await CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(kit, owner.Token, new("other"))).Error!.Code);
        Assert.Equal("no_health", (await CallAsync<RollbackStack, StackInput, DeployStarted>(kit, owner.Token, new("other"))).Error!.Code);
        Assert.Empty(deployer.Cmds());
    }

    [Fact]
    public async Task A_guarded_update_is_signed_carries_the_health_row_and_leaves_lines_of_image_references_only()
    {
        await using var deployer = new FakeDeployer(Health);
        // the deployer's answer holds things that must never reach the history or the tool's answer
        deployer.Answer = (_, _) => Accepted(",\"env\":{\"DB_PASSWORD\":\"TOPSECRET\"},\"compose\":\"TOPSECRET\"");
        await using var kit = await StartAsync(deployer);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var result = await CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(kit, owner.Token, new("web", null, true));
        Assert.True(result.Error is null, result.Error?.Code);
        Assert.Equal(Job, result.Value!.Job);
        Assert.Equal("ghcr.io/o/web:2", result.Value.Changes.Single().New);
        var job = deployer.Jobs.Single();
        Assert.Equal("stack.guarded", job.GetProperty("cmd").GetString());
        Assert.Equal("/health", job.GetProperty("health").GetProperty("path").GetString());
        Assert.True(job.GetProperty("dump_taken").GetBoolean());
        var lines = await kit.AuditAsync("deploy.");
        Assert.Equal(["deploy.start", "deploy.accepted"], lines.Select(l => l.Event));
        Assert.Contains("ghcr.io/o/web:1 -> ghcr.io/o/web:2", lines[1].Detail);
        Assert.Contains("@0123456", lines[1].Detail);
        Assert.DoesNotContain("TOPSECRET", string.Join(" ", lines.Select(l => l.Detail)) + JsonSerializer.Serialize(result.Value));
    }

    [Fact]
    public async Task A_second_guarded_update_of_the_same_stack_within_twenty_minutes_waits_and_a_way_back_makes_it_an_hour()
    {
        await using var deployer = new FakeDeployer(Health);
        deployer.Answer = (cmd, _) => cmd == "job.status" ? "{\"ok\":true,\"code\":\"ok\",\"data\":{\"state\":\"rolled_back\",\"log\":[\"{\\\"guard\\\": \\\"rolled_back\\\"}\"]}}" : Accepted();
        await using var kit = await StartAsync(deployer);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        Assert.True((await CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(kit, owner.Token, new("web"))).Error is null);
        var again = await CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(kit, owner.Token, new("web"));
        Assert.Equal(ErrorKind.TooMany, again.Error!.Kind);
        Assert.InRange(again.Error.RetryAfter, 1100, 1200);
        var status = await CallAsync<DeployStatus, JobInput, DeployState>(kit, owner.Token, new());
        Assert.Equal("rolled_back", status.Value!.State);
        await CallAsync<DeployStatus, JobInput, DeployState>(kit, owner.Token, new(Job));                    // asked again: no second closing line
        Assert.Single(await kit.AuditAsync("deploy.rolled_back"));
        Assert.InRange((await CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(kit, owner.Token, new("web"))).Error!.RetryAfter, 3500, 3600);
    }

    [Fact]
    public async Task Ten_updates_an_hour_and_not_more()
    {
        await using var deployer = new FakeDeployer();
        deployer.Answer = (_, _) => "{\"ok\":true,\"code\":\"ok\",\"data\":{\"commit\":\"" + Commit + "\",\"changes\":[]}}";
        await using var kit = await StartAsync(deployer);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        for (var i = 0; i < 10; i++) Assert.True((await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("web"))).Error is null, "call " + i);
        var eleventh = await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("web"));
        Assert.Equal(ErrorKind.TooMany, eleventh.Error!.Kind);
        Assert.Equal(10, deployer.Cmds().Length);
    }

    [Fact]
    public async Task The_list_of_stacks_is_limited_to_six_a_minute()
    {
        await using var deployer = new FakeDeployer();
        deployer.Answer = (_, _) => "{\"ok\":true,\"code\":\"ok\",\"data\":{\"commit\":\"" + Commit + "\",\"stacks\":[\"web\"]}}";
        await using var kit = await StartAsync(deployer);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        for (var i = 0; i < 6; i++) Assert.Null((await CallAsync<ListStacks, None, StackList>(kit, owner.Token, new None())).Error);
        Assert.Equal(ErrorKind.TooMany, (await CallAsync<ListStacks, None, StackList>(kit, owner.Token, new None())).Error!.Kind);
        Assert.Equal(6, deployer.Cmds().Length);
    }

    [Fact]
    public async Task Only_one_deploy_runs_at_a_time()
    {
        await using var deployer = new FakeDeployer { Delay = TimeSpan.FromMilliseconds(600) };
        deployer.Answer = (_, _) => "{\"ok\":true,\"code\":\"ok\",\"data\":{\"commit\":\"" + Commit + "\",\"changes\":[]}}";
        await using var kit = await StartAsync(deployer);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var first = CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("web"));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal("deploy_busy", (await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("other"))).Error!.Code);
        Assert.True((await first).Error is null);
    }

    [Fact]
    public async Task A_refusal_of_the_deployer_is_a_code_with_a_text_and_a_line_in_the_history_and_an_unreachable_deployer_is_said_so()
    {
        await using var deployer = new FakeDeployer();
        deployer.Answer = (_, _) => "{\"ok\":false,\"code\":\"unsafe_compose\",\"data\":[\"web:privileged\",\"web:bind_mount\",\"<script>:x\"]}";
        await using var kit = await StartAsync(deployer);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var refused = await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("web"));
        Assert.Equal("unsafe_compose", refused.Error!.Code);
        Assert.Contains("web:privileged", refused.Error.Message);
        Assert.DoesNotContain("<script>", refused.Error.Message);
        Assert.Equal(["deploy.start", "deploy.failed"], (await kit.AuditAsync("deploy.")).Select(l => l.Event));
        deployer.Answer = (_, _) => "{\"ok\":false,\"code\":\"something_new\"}";
        Assert.Equal("deploy_failed", (await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("web"))).Error!.Code);
        await deployer.DisposeAsync();
        Assert.Equal("deploy_unreachable", (await CallAsync<UpdateStack, UpdateInput, DeployStarted>(kit, owner.Token, new("web"))).Error!.Code);
    }

    [Fact]
    public async Task The_log_tool_never_reads_a_protected_log_and_thirty_container_calls_an_hour_are_the_limit()
    {
        await using var deployer = new FakeDeployer();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(deployer, engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        engine.Clear();
        var logs = await CallAsync<ContainerLogs, LogsInput, LogLines>(kit, owner.Token, new("demo-web-1", 5));
        Assert.True(logs.Error is null, logs.Error?.Code);
        Assert.Equal("protected", (await CallAsync<ContainerLogs, LogsInput, LogLines>(kit, owner.Token, new("caddy-caddy-1", 5))).Error!.Code);       // "caddy" is on the list of DOCKER_PROTECTED
        Assert.Equal("protected", (await CallAsync<ContainerLogs, LogsInput, LogLines>(kit, owner.Token, new("docker-app-app-1", 5))).Error!.Code);   // and the app's own project protects itself
        Assert.Single(engine.Requests(), r => r.Contains("/logs"));                                                                                  // only the log of "demo-web-1" was read
        Assert.Equal("invalid", (await CallAsync<ContainerLogs, LogsInput, LogLines>(kit, owner.Token, new("demo-web-1", 201))).Error!.Code);
        for (var i = 0; i < 30; i++) await CallAsync<RestartContainer, ContainerInput, ActionId>(kit, owner.Token, new("no-such-container"));      // counted whether or not the container exists
        Assert.Equal(ErrorKind.TooMany, (await CallAsync<RestartContainer, ContainerInput, ActionId>(kit, owner.Token, new("no-such-container"))).Error!.Kind);
    }
}
