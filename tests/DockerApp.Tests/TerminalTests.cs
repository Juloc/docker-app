using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using DockerApp.Terminal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Microsoft.Extensions.Logging;

namespace DockerApp.Tests;

/// <summary>
/// Slice 9 (decision 77): the terminal of a container. The pure rules (text of a screen, the bounded buffer, the settings) need no database; the rest runs the app against the stand-in engine, whose exec starts a shell that echoes what it gets (it
/// answers a line with "got: ...", "exit" ends it, "big" writes much, "colors" writes escape sequences). Waits poll with generous limits: nothing here sleeps for a fixed time to see something happen. Needs the test database (BASE_TEST_DB).
/// </summary>
public partial class TerminalTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- the pure rules

    [Fact]
    public void A_screen_as_text_has_no_escape_sequences_and_a_carriage_return_writes_over_the_line()
    {
        Assert.Equal("red and green\nnext", TerminalRules.Plain("\u001b[31mred\u001b[0m and \u001b[1;32mgreen\u001b[0m\r\nnext"));
        Assert.Equal("done", TerminalRules.Plain("loading 10%\rdone       "));                         // the later text replaces the earlier
        Assert.Equal("abd", TerminalRules.Plain("abc\b \bd"));                                         // a backspace moves back, the next character replaces
        Assert.Equal("title ok", TerminalRules.Plain("\u001b]0;a window title\u0007title ok"));
        Assert.Equal("x", TerminalRules.Plain("\u0007x\u0001"));
        Assert.Equal("a\nb", TerminalRules.Plain("a\r\nb"));
        Assert.Equal("", TerminalRules.Plain("\u001b[2J\u001b[H"));
        Assert.Equal("a", TerminalRules.Plain("a\u001b"));
    }

    [Fact]
    public void The_buffer_keeps_the_newest_bytes_with_the_offset_of_the_first_and_never_more_than_its_cap()
    {
        var buffer = new TerminalBuffer(100);
        buffer.Append(Encoding.ASCII.GetBytes("0123456789"));
        var (bytes, from, next) = buffer.Read(0);
        Assert.Equal(("0123456789", 0L, 10L), (Encoding.ASCII.GetString(bytes), from, next));
        buffer.Append(new byte[250].Select((_, i) => (byte)('a' + i % 26)).ToArray());              // more than the cap in one piece
        Assert.Equal(100, buffer.End - buffer.Start);
        Assert.Equal(260, buffer.End);
        var late = buffer.Read(0);
        Assert.Equal((160L, 260L, 100), (late.From, late.Next, late.Bytes.Length));                    // asking from 0 gets what is left, and says where it starts
        buffer.Append([1, 2, 3]);
        Assert.Equal([1, 2, 3], buffer.Read(260).Bytes);                                              // what came since an offset
        Assert.Empty(buffer.Read(263).Bytes);
        Assert.Equal(163, buffer.Start);
        Assert.Equal(2, buffer.Read(260, 2).Bytes.Length);                                            // a read may be cut
    }

    [Fact]
    public void The_limits_come_from_the_settings_inside_their_ranges_and_default_when_missing()
    {
        var d = TerminalRules.Read(new Dictionary<string, string>());
        Assert.Equal((4, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(120), 7), (d.MaxSessions, d.Idle, d.MaxAge, d.KeepDays));
        var set = TerminalRules.Read(new Dictionary<string, string> { [TerminalRules.MaxSessionsKey] = "999", [TerminalRules.IdleMinutesKey] = "0", [TerminalRules.MaxMinutesKey] = "30", [TerminalRules.KeepDaysKey] = "not a number" });
        Assert.Equal((20, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(30), 7), (set.MaxSessions, set.Idle, set.MaxAge, set.KeepDays));
        Assert.True(TerminalRules.IsId(new string('a', 32)));
        Assert.False(TerminalRules.IsId(new string('A', 32)));
        Assert.False(TerminalRules.IsId("abc"));
        Assert.Equal(["/bin/sh", "-c", "if [ -x /bin/bash ]; then exec /bin/bash; else exec /bin/sh; fi"], DockerEngine.ShellCommand);
    }

    // ---- the app against the stand-in engine

    private sealed class World : IAsyncDisposable
    {
        public required FakeEngine Engine;
        public required AppKit Kit;
        public required Guid Person;
        public required string Session, Token;

        public static async Task<World> StartAsync()
        {
            var engine = new FakeEngine();
            var kit = await AppKit.StartAsync(background: false, more: b =>
            {
                b.Configuration["DOCKER_SOCKET"] = engine.Path;
                b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
                b.Configuration["DOCKER_PROTECTED"] = "caddy";
            });
            var owner = await kit.AddPersonAsync("Test Owner", "owner");
            await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(Ct);
            var data = kit.App.Services.GetRequiredService<DataSources>().Write;
            await using var tx = await SqlTx.BeginAsync(data, Ct);
            var made = (await new AccessTokenStore(data).CreateAsync(tx, owner.Id, owner.Id, "laptop", 30, false, DateTimeOffset.UtcNow, Ct))!;
            await tx.CommitAsync(Ct);
            engine.Clear();
            return new World { Engine = engine, Kit = kit, Person = owner.Id, Session = owner.Token, Token = made.Token };
        }

        public TerminalHub Hub => Kit.App.Services.GetRequiredService<TerminalHub>();

        /// <summary>The owner an AI's call comes as: the person's name and the client of its token. Opening a terminal is dangerous (the tool door asks the person), so a test opens as the AI at the hub, where the approval has already been given.</summary>
        public static Actor Ai(string client = "laptop") => new("ai", "Test Owner", client);

        public async Task<string> OpenAsAiAsync(string container, string client = "laptop")
        {
            var (info, code) = await Hub.OpenAsync(Ai(client), container, new TerminalLimits(4, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(120), 7), Ct);
            Assert.True(info is not null, "open as AI: " + code);
            return info!.Id;
        }

        /// <summary>What the script of the page sends: JSON, this origin, the header X-Base and the person's session.</summary>
        public async Task<(HttpStatusCode Status, JsonElement Body)> BrowserAsync(HttpMethod method, string url, object? body = null)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(DockerAppHost.AppIdValue), https: false) + "=" + Session);
            request.Headers.Add("Origin", Kit.Client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            request.Headers.Add("X-Base", "1");
            if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            var response = await Kit.Client.SendAsync(request, Ct);
            var text = await response.Content.ReadAsStringAsync(Ct);
            return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
        }

        public async Task<string> OpenAsync(string container)
        {
            var (status, body) = await BrowserAsync(HttpMethod.Post, "/api/terminal/open", new { name = container });
            Assert.True(status == HttpStatusCode.OK, status + " " + body + " " + string.Join(" | ", Engine.Requests()));
            return body.GetProperty("id").GetString()!;
        }

        public async Task<JsonElement> ReadAsync(string id, long from = 0, bool raw = false) =>
            (await BrowserAsync(HttpMethod.Get, $"/api/terminal/{id}/output?from={from}&format={(raw ? "raw" : "text")}")).Body;

        /// <summary>Reads until the text holds a word (the shell answers in its own time); returns the text and the offset after it.</summary>
        public async Task<(string Text, long Next)> UntilAsync(string id, string word, long from = 0)
        {
            var seen = "";
            for (var i = 0; i < 400; i++)
            {
                var read = await ReadAsync(id, from);
                Assert.True(read.TryGetProperty("text", out var piece), "a read answered: " + read);
                seen += piece.GetString();
                from = read.GetProperty("next").GetInt64();
                if (seen.Contains(word, StringComparison.Ordinal)) return (seen, from);
                await Task.Delay(25, Ct);
            }
            throw new TimeoutException("The terminal never said '" + word + "'; it said: " + seen);
        }

        /// <summary>A tool call through the tool door, with the access token (a token that claims nothing is "freed" for a write).</summary>
        public async Task<(bool Error, string Text)> ToolAsync(string tool, object? arguments = null)
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new { name = tool, arguments = arguments ?? new { } } });
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);
            var reply = JsonDocument.Parse(await (await Kit.Client.SendAsync(req, Ct)).Content.ReadAsStringAsync(Ct)).RootElement;
            if (reply.TryGetProperty("error", out var rpc)) return (true, rpc.ToString());
            var result = reply.GetProperty("result");
            return (result.GetProperty("isError").GetBoolean(), result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        /// <summary>The AI typing: terminal_send always asks at the door (it goes out, decision 234), so a test of what a terminal does calls the service as the token's AI would.</summary>
        public async Task<(bool Error, string Text)> SendAsync(string id, string data)
        {
            var result = await AiCall.RunAsync<DockerApp.Terminal.TerminalSend, TerminalSendIn, None>(Kit, Session, new TerminalSendIn(id, data));
            return (!result.Ok, result.Ok ? "" : result.Error!.Code);
        }

        public async Task FreeAsync(params string[] tools)
        {
            foreach (var tool in tools)
                await Kit.ScalarAsync($"insert into freed_tools (user_id, tool, mode, freed_at) values ('{Person}', '{tool}', 'free', now()) returning 1");
        }

        public async Task<List<(string Kind, string Who, string Action, string Target)>> HistoryAsync(string prefix)
        {
            var rows = new List<(string, string, string, string)>();
            for (var i = 0; ; i++)
            {
                var one = await Kit.ScalarAsync($"select who_kind || '|' || who_id || '|' || action || '|' || coalesce(target, '') from (select * from history where action like '{prefix}%' order by id offset {i} limit 1) h");
                if (one is not string line) break;
                var p = line.Split('|');
                rows.Add((p[0], p[1], p[2], p[3]));
            }
            return rows;
        }

        public async ValueTask DisposeAsync()
        {
            await Hub.CloseAllAsync();
            await Kit.DisposeAsync();
            await Engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_person_opens_types_reads_resizes_and_closes_and_the_recording_has_the_screen_and_only_the_size_of_the_input()
    {
        await using var w = await World.StartAsync();
        var id = await w.OpenAsync("demo-web-1");
        var (first, next) = await w.UntilAsync(id, "demo$");
        Assert.Equal("demo$", first.Trim());

        // the exec was made in the container with a terminal, by the shell command, with the full id of the container
        var exec = Assert.Single(w.Engine.Execs());
        Assert.Equal(("demo-web-1", true), (exec.Container, exec.Tty));
        Assert.Equal(DockerEngine.ShellCommand, exec.Cmd);

        Assert.Equal(HttpStatusCode.NoContent, (await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/input", new { data = "secret-looking-input-7 \r" })).Status);
        var (shown, after) = await w.UntilAsync(id, "got: secret-looking-input-7", next);
        Assert.Contains("demo$", shown);
        Assert.Equal(HttpStatusCode.NoContent, (await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/size", new { rows = 30, cols = 100 })).Status);
        Assert.Equal((30, 100), (w.Engine.Resizes().Last().Rows, w.Engine.Resizes().Last().Cols));

        // the browser's reading is the bytes as they are, in base64
        var raw = await w.ReadAsync(id, 0, raw: true);
        Assert.StartsWith("demo$ ", Encoding.UTF8.GetString(Convert.FromBase64String(raw.GetProperty("data").GetString()!)));
        Assert.Equal(after, raw.GetProperty("next").GetInt64());

        Assert.Equal(HttpStatusCode.NoContent, (await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/close")).Status);
        var ended = await w.ReadAsync(id);
        Assert.True(ended.GetProperty("ended").GetBoolean());
        Assert.Equal("closed", ended.GetProperty("reason").GetString());

        // the recording: output as bytes, input as a size, who, how it ended, kept for the days of the setting
        var guid = Guid.ParseExact(id, "N");
        var row = await w.Kit.ScalarAsync($"select who_kind || '|' || who_id || '|' || end_reason || '|' || input_bytes || '|' || (expires_at > ended_at + interval '6 days') from terminal_sessions where id = '{guid}'");
        Assert.Equal("person|Test Owner|closed|" + Encoding.UTF8.GetByteCount("secret-looking-input-7 \r") + "|true", row);
        Assert.Equal(true, await w.Kit.ScalarAsync($"select bool_and(data is null) from terminal_frames where session_id = '{guid}' and dir = 'i'"));
        Assert.Equal(true, await w.Kit.ScalarAsync($"select bool_or(convert_from(data, 'UTF8') like '%got: secret-looking-input-7%') from terminal_frames where session_id = '{guid}' and dir = 'o'"));
        Assert.Equal(0L, await w.Kit.ScalarAsync($"select count(*) from terminal_frames where dir = 'i' and data is not null"));
        Assert.Equal(["person|Test Owner|terminal.open|demo-web-1", "person|Test Owner|terminal.close|demo-web-1"], (await w.HistoryAsync("terminal.")).Select(h => $"{h.Kind}|{h.Who}|{h.Action}|{h.Target}"));
        Assert.Equal(2L, await w.Kit.ScalarAsync($"select count(*) from history where terminal_id = '{guid}'"));
        Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from hub_messages"));              // a person's own terminal tells nobody
    }

    [Fact]
    public async Task The_same_owner_gets_the_same_terminal_back_and_a_person_and_an_AI_have_one_each()
    {
        await using var w = await World.StartAsync();
        var first = await w.OpenAsync("demo-web-1");
        var (_, again) = await w.BrowserAsync(HttpMethod.Post, "/api/terminal/open", new { name = "demo-web-1" });
        Assert.Equal((first, true), (again.GetProperty("id").GetString(), again.GetProperty("resumed").GetBoolean()));
        Assert.Single(w.Engine.Execs());

        var ai = await w.OpenAsAiAsync("demo-web-1");
        Assert.NotEqual(first, ai);
        Assert.Equal(2, w.Engine.Execs().Length);
        Assert.Equal(2, w.Hub.Sessions("demo-web-1").Count);
        Assert.Equal(["ai", "person"], w.Hub.Sessions("demo-web-1").Select(s => s.Owner.Kind).Order());
    }

    [Fact]
    public async Task At_most_the_set_number_of_terminals_are_open_and_a_closed_one_makes_room()
    {
        await using var w = await World.StartAsync();
        await w.Kit.ScalarAsync("insert into instance_settings (key, value) values ('terminal.maxSessions', '1'::jsonb) returning 1");
        var first = await w.OpenAsync("demo-web-1");
        var (status, body) = await w.BrowserAsync(HttpMethod.Post, "/api/terminal/open", new { name = "demo-db-1" });
        Assert.Equal((HttpStatusCode.Conflict, "terminal_limit"), (status, body.GetProperty("error").GetString()));
        Assert.Single(w.Engine.Execs());
        await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{first}/close");
        await w.OpenAsync("demo-db-1");
    }

    [Fact]
    public async Task An_own_a_stopped_a_hidden_and_an_unknown_container_have_no_terminal_for_a_person_and_for_an_AI_and_the_core_has_none_for_an_AI()
    {
        await using var w = await World.StartAsync();
        foreach (var (name, status, code, hubCodes) in new[] { ("caddy-caddy-1", HttpStatusCode.Forbidden, "terminal_protected", "protected"), ("docker-app-app-1", HttpStatusCode.Forbidden, "terminal_protected", "protected self_unknown"),
                     ("shop-api-1", HttpStatusCode.Conflict, "terminal_not_running", "not_running"), ("hand-made", HttpStatusCode.NotFound, "not_found", "not_found"), ("nothing-here", HttpStatusCode.NotFound, "not_found", "not_found"), ("bad name;x", HttpStatusCode.NotFound, "not_found", "") })
        {
            if (name != "caddy-caddy-1")                                                             // the core's is closed to an AI only (decision 100)
            {
                var (got, body) = await w.BrowserAsync(HttpMethod.Post, "/api/terminal/open", new { name });
                Assert.Equal((status, code), (got, body.GetProperty("error").GetString()));
            }
            if (hubCodes.Length > 0)                                                                 // an AI: the same refusals, at the hub (the tool door asks the person first)
            {
                var (info, aiCode) = await w.Hub.OpenAsync(World.Ai(), name, new TerminalLimits(4, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(120), 7), Ct);
                Assert.Null(info);
                Assert.Contains(aiCode!, hubCodes.Split(' '));
            }
        }
        Assert.Empty(w.Engine.Execs());                                                              // nothing was made in any of them
        Assert.Empty(await w.HistoryAsync("terminal."));
        await w.OpenAsync("caddy-caddy-1");                                                          // a person in the browser may open one in the core
        Assert.Single(w.Engine.Execs());
    }

    [Fact]
    public async Task An_AI_that_opens_one_is_told_to_the_owner_by_the_history_and_the_outbox_and_uses_only_its_own_and_the_owner_may_watch_and_close_it()
    {
        await using var w = await World.StartAsync();
        await w.FreeAsync("terminal_send", "close_terminal");
        var id = await w.OpenAsAiAsync("demo-web-1");

        // told: a line of the history by an AI, and a message through the hub that links to the recording
        var open = Assert.Single(await w.HistoryAsync("terminal.open"));
        Assert.Equal(("ai", "Test Owner", "demo-web-1"), (open.Kind, open.Who, open.Target));
        Assert.Equal("terminal.ai_open|admin|/terminals/" + id + "|terminal.ai_open:" + id, await w.Kit.ScalarAsync("select kind || '|' || audience_role || '|' || href || '|' || dedupe from hub_messages"));
        Assert.Contains("demo-web-1", (string)(await w.Kit.ScalarAsync("select body from hub_messages"))!);

        // the AI types and reads: plain text, no escape sequences, from an offset, with a wait
        var read = await ReadToolAsync(w, id, 0, "demo$");
        Assert.False((await w.SendAsync(id, "colors\r")).Error);
        var colours = await ReadToolAsync(w, id, read.Next, "red and green");
        Assert.DoesNotContain('\u001b', colours.Text);
        Assert.Equal((false, true), (await w.SendAsync(id, new string('x', TerminalRules.MaxInput + 1))) is (var tooLong, var why) ? (false, why.Contains("terminal_too_long")) : (true, false));

        // the person in the browser reads it too (read only) and cannot type into it; a person's terminal is not found by the AI
        Assert.Equal(HttpStatusCode.OK, (await w.BrowserAsync(HttpMethod.Get, $"/api/terminal/{id}/output?from=0")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/input", new { data = "rm -rf /\r" })).Status);
        var mine = await w.OpenAsync("demo-db-1");
        Assert.True((await w.ToolAsync("terminal_read", new { id = mine })).Error);
        Assert.True((await w.SendAsync(mine, "x")).Error);
        Assert.True((await w.ToolAsync("close_terminal", new { id = mine })).Error);
        Assert.DoesNotContain("rm -rf", w.Engine.ExecInput());

        // the owner may end it: the AI's session is closed, recorded, and the history says it ended
        Assert.Equal(HttpStatusCode.NoContent, (await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/close")).Status);
        var close = (await w.HistoryAsync("terminal.close")).Single();
        Assert.Equal(("ai", "demo-web-1"), (close.Kind, close.Target));
        Assert.Equal(1L, await w.Kit.ScalarAsync("select count(*) from hub_messages"));              // one message for the opening, none for the end
    }

    private static async Task<(string Text, long Next)> ReadToolAsync(World w, string id, long from, string word)
    {
        var seen = "";
        for (var i = 0; i < 20; i++)
        {
            var (error, text) = await w.ToolAsync("terminal_read", new { id, from, wait = 2 });
            Assert.False(error, text);
            var read = JsonDocument.Parse(text).RootElement;
            seen += read.GetProperty("text").GetString();
            from = read.GetProperty("next").GetInt64();
            if (seen.Contains(word, StringComparison.Ordinal)) return (seen, from);
        }
        throw new TimeoutException("The AI never read '" + word + "': " + seen);
    }

    [Fact]
    public async Task Opening_a_terminal_always_asks_even_when_freed_and_only_that_one_is_marked_dangerous()
    {
        await using var w = await World.StartAsync();
        await w.FreeAsync("open_terminal");                                                          // a row does not free a dangerous tool
        for (var i = 0; i < 2; i++)
        {
            var (error, text) = await w.ToolAsync("open_terminal", new { name = "demo-web-1" });
            Assert.True(error);
            Assert.Contains("approval_needed", text);
        }
        Assert.Empty(w.Engine.Execs());
        Assert.Empty(await w.HistoryAsync("terminal."));

        // the four are listed; only the opening is marked (destructiveHint comes from the danger), the others act on what a client opened
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{\"all\":true}}", Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + w.Token);
        var tools = JsonDocument.Parse(await (await w.Kit.Client.SendAsync(request, Ct)).Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
        foreach (var name in new[] { "open_terminal", "terminal_send", "terminal_read", "close_terminal" })
        {
            Assert.Contains(name, tools.Keys);
            Assert.Equal(name == "open_terminal", tools[name].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        }
        Assert.True(tools["terminal_read"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.DoesNotContain("resize_terminal", tools.Keys);                                        // the screen's size is the browser's
        Assert.DoesNotContain("read_recording", tools.Keys);
    }

    [Fact]
    public async Task A_terminal_of_one_client_is_not_found_by_another_client_of_the_same_person_and_the_same_client_gets_its_own_back()
    {
        await using var w = await World.StartAsync();
        await w.FreeAsync("terminal_send", "close_terminal");
        var mine = await w.OpenAsAiAsync("demo-web-1", "laptop");
        var other = await w.OpenAsAiAsync("demo-web-1", "phone");
        Assert.NotEqual(mine, other);                                                                // one each, as for a person and an AI
        Assert.Equal(mine, await w.OpenAsAiAsync("demo-web-1", "laptop"));                            // the same client gets the same one back

        // the token of this world is the client "laptop": it has its own terminal and not the other's
        Assert.False((await w.ToolAsync("terminal_read", new { id = mine })).Error);
        Assert.Equal((true, "not_found"), await w.SendAsync(other, "x"));
        foreach (var (tool, args) in new (string, object)[] { ("terminal_read", new { id = other }), ("close_terminal", new { id = other }) })
        {
            var (error, text) = await w.ToolAsync(tool, args);
            Assert.True(error, tool);
            Assert.Contains("not_found", text);
        }
        Assert.Single(w.Hub.Sessions("demo-web-1"), s => s.Id == other && !s.Ended);            // the other's is still open, untouched
        Assert.DoesNotContain("x", w.Engine.ExecInput());
    }

    [Fact]
    public async Task What_an_AI_reads_from_a_terminal_has_its_secrets_hidden_and_counted_and_the_person_sees_the_text_and_raw_is_the_browsers()
    {
        await using var w = await World.StartAsync();
        var id = await w.OpenAsAiAsync("demo-web-1");
        await w.FreeAsync("terminal_send");
        await ReadToolAsync(w, id, 0, "demo$");
        Assert.False((await w.SendAsync(id, "API_TOKEN=abcdef123456\r")).Error);
        var seen = "";
        var masked = 0;
        long from = 0;
        for (var i = 0; i < 20 && !seen.Contains("got: API_TOKEN ***", StringComparison.Ordinal); i++)
        {
            var (error, text) = await w.ToolAsync("terminal_read", new { id, from, wait = 2 });
            Assert.False(error, text);
            var read = JsonDocument.Parse(text).RootElement;
            seen += read.GetProperty("text").GetString();
            from = read.GetProperty("next").GetInt64();
            masked = Math.Max(masked, read.GetProperty("masked").GetInt32());
        }
        Assert.Contains("got: API_TOKEN ***", seen);
        Assert.DoesNotContain("abcdef123456", seen);
        Assert.True(masked > 0);

        // the person's page reads the same bytes as they are; a tool may not ask for the raw bytes
        Assert.Contains("abcdef123456", (await w.BrowserAsync(HttpMethod.Get, $"/api/terminal/{id}/output?from=0")).Body.GetProperty("text").GetString());
        var (rawError, rawText) = await w.ToolAsync("terminal_read", new { id, format = "raw" });
        Assert.True(rawError, rawText);
    }

    [Fact]
    public async Task A_shell_that_ends_by_itself_closes_the_session_with_its_exit_code()
    {
        await using var w = await World.StartAsync();
        var id = await w.OpenAsync("demo-web-1");
        await w.UntilAsync(id, "demo$");
        await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/input", new { data = "exit\r" });
        JsonElement read = default;
        for (var i = 0; i < 400 && !(read.ValueKind == JsonValueKind.Object && read.GetProperty("ended").GetBoolean()); i++) { await Task.Delay(25, Ct); read = await w.ReadAsync(id); }
        Assert.Equal(("ended", 3), (read.GetProperty("reason").GetString(), read.GetProperty("exit").GetInt32()));
        Assert.Equal((HttpStatusCode.Conflict, "terminal_ended"), await StatusOf(w, HttpMethod.Post, $"/api/terminal/{id}/input", new { data = "x" }));
        Assert.Equal("ended|3", await w.Kit.ScalarAsync($"select end_reason || '|' || exit_code from terminal_sessions where id = '{Guid.ParseExact(id, "N")}'"));
        Assert.Single(await w.HistoryAsync("terminal.close"));
        Assert.Empty(w.Hub.Sessions());
    }

    private static async Task<(HttpStatusCode, string?)> StatusOf(World w, HttpMethod method, string url, object? body = null)
    {
        var (status, json) = await w.BrowserAsync(method, url, body);
        return (status, json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error", out var e) ? e.GetString() : null);
    }

    [Fact]
    public async Task Idle_time_and_the_longest_life_close_a_session_by_the_clock()
    {
        await using var w = await World.StartAsync();
        var clock = new ManualTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var sp = w.Kit.App.Services;
        var hub = new TerminalHub(sp.GetRequiredService<DockerAccess>(), sp.GetRequiredService<TerminalStore>(), sp.GetRequiredService<NpgsqlDataSource>(), sp.GetRequiredService<LiveHub>(), clock, NullLogger<TerminalHub>.Instance);
        try
        {
            var who = new Actor("person", "Test Owner", null);
            var idle = new TerminalLimits(4, TimeSpan.FromMinutes(5), TimeSpan.FromHours(10), 7);
            var (info, code) = await hub.OpenAsync(who, "demo-web-1", idle, Ct);
            Assert.Null(code);

            clock.Advance(TimeSpan.FromMinutes(4));
            await hub.SweepAsync(Ct);
            Assert.Single(hub.Sessions());                                                           // 4 minutes: still open
            Assert.Null(await hub.SendAsync(info!.Id, who, "a", Ct));                                // a key is a sign of life
            Assert.Equal("a", await UntilTextAsync(hub, info.Id, who, "a"));                         // reading is a sign of life too
            clock.Advance(TimeSpan.FromMinutes(4));
            await hub.SweepAsync(Ct);
            Assert.Single(hub.Sessions());                                                           // 4 minutes after the key
            clock.Advance(TimeSpan.FromMinutes(2));
            await hub.SweepAsync(Ct);
            Assert.Empty(hub.Sessions());                                                            // 6 minutes without a key: closed
            Assert.Equal("idle", await w.Kit.ScalarAsync($"select end_reason from terminal_sessions where id = '{Guid.ParseExact(info.Id, "N")}'"));

            // the longest life holds whatever happens: a session that is used all the time is closed too
            var long_ = new TerminalLimits(4, TimeSpan.FromHours(5), TimeSpan.FromMinutes(30), 7);
            var (busy, _) = await hub.OpenAsync(who, "demo-db-1", long_, Ct);
            for (var i = 0; i < 6; i++) { clock.Advance(TimeSpan.FromMinutes(4)); Assert.Null(await hub.SendAsync(busy!.Id, who, "x", Ct)); await hub.SweepAsync(Ct); }
            Assert.Single(hub.Sessions());                                                           // 24 minutes
            clock.Advance(TimeSpan.FromMinutes(7));
            await hub.SweepAsync(Ct);
            Assert.Empty(hub.Sessions());
            Assert.Equal("too_long", await w.Kit.ScalarAsync($"select end_reason from terminal_sessions where id = '{Guid.ParseExact(busy!.Id, "N")}'"));

            // a recording is kept for the days of the setting after its end, and then removed
            Assert.Equal(2L, await w.Kit.ScalarAsync("select count(*) from terminal_sessions"));
            clock.Advance(TimeSpan.FromDays(8));
            await hub.SweepAsync(Ct);
            Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from terminal_sessions"));
            Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from terminal_frames"));
        }
        finally { await hub.CloseAllAsync(); }
    }

    private static async Task<string> UntilTextAsync(TerminalHub hub, string id, Actor who, string word)
    {
        var seen = "";
        long from = 0;
        for (var i = 0; i < 400; i++)
        {
            var read = (await hub.ReadAsync(id, who, false, from, TimeSpan.Zero, int.MaxValue, Ct))!;
            seen = TerminalRules.Plain(Encoding.UTF8.GetString(read.Bytes));
            if (seen.Contains(word, StringComparison.Ordinal)) return word;
            await Task.Delay(25, Ct);
        }
        throw new TimeoutException(seen);
    }

    [Fact]
    public async Task The_output_a_session_keeps_is_bounded_and_so_is_its_recording()
    {
        await using var w = await World.StartAsync();
        var id = await w.OpenAsync("demo-web-1");
        await w.UntilAsync(id, "demo$");
        for (var i = 0; i < 4; i++) await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/input", new { data = "big\r" });       // about 3.7 MB in all
        long next = 0;
        for (var i = 0; i < 1200 && next < 2_600_000; i++) { await Task.Delay(25, Ct); next = (await w.ReadAsync(id, 0, raw: true)).GetProperty("next").GetInt64(); }
        Assert.True(next >= 2_600_000, "the shell wrote " + next);

        var late = await w.ReadAsync(id, 0, raw: true);                                              // a reader that comes late gets what is left, and is told
        Assert.True(late.GetProperty("lost").GetBoolean());
        Assert.True(Convert.FromBase64String(late.GetProperty("data").GetString()!).Length <= TerminalRules.MaxBuffer);
        var text = await w.ReadAsync(id, 0);                                                         // a model reads at most 32 KiB
        Assert.True(text.GetProperty("text").GetString()!.Length <= TerminalRead.TextMax);

        await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/close");
        var guid = Guid.ParseExact(id, "N");
        Assert.Equal(true, await w.Kit.ScalarAsync($"select truncated from terminal_sessions where id = '{guid}'"));
        Assert.True((long)(await w.Kit.ScalarAsync($"select output_bytes from terminal_sessions where id = '{guid}'"))! > TerminalRules.MaxRecording);
        Assert.True((long)(await w.Kit.ScalarAsync($"select sum(bytes) from terminal_frames where session_id = '{guid}' and dir = 'o'"))! <= TerminalRules.MaxRecording);
    }

    [Fact]
    public async Task The_pages_of_the_terminal_the_tab_the_recording_and_the_history_link()
    {
        await using var w = await World.StartAsync();
        string Html(HttpResponseMessage r) => r.Content.ReadAsStringAsync(Ct).Result;
        async Task<HttpResponseMessage> Get(string url) => await w.Kit.Client.SendAsync(w.Kit.Get(url, w.Session), Ct);

        var page = await Get("/containers/demo-web-1/terminal");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("terminal", page.Headers.GetValues("X-Base-Workspace").Single());
        var markup = Html(page);
        Assert.Contains("<b-terminal", markup);   // the base's LiveTerminal part, with the addresses of this app's own terminal server
        Assert.Contains("data-name=\"demo-web-1\"", markup);
        Assert.Contains("data-open=\"/api/terminal/open\"", markup);
        Assert.Contains("data-api=\"/api/terminal/\"", markup);
        Assert.Contains("data-live=\"/api/live/terminal/\"", markup);
        Assert.Contains("data-e-terminal-protected=", markup);
        Assert.DoesNotContain("dk-terminal", markup);

        Assert.DoesNotContain("<b-terminal", Html(await Get("/containers/docker-app-app-1/terminal")));   // the app itself: refused, a notice, no screen (the core's is open to a person)
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/containers/no-such-1/terminal")).StatusCode);

        Assert.Contains("/containers/demo-web-1/terminal", Html(await Get("/containers/demo-web-1")));   // the tab
        Assert.DoesNotContain("/containers/shop-api-1/terminal", Html(await Get("/containers/shop-api-1")));

        var id = await w.OpenAsync("demo-web-1");
        await w.UntilAsync(id, "demo$");
        Assert.Equal(HttpStatusCode.NoContent, (await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/input", new { data = "hello\r" })).Status);
        await w.UntilAsync(id, "got: hello");
        Assert.Equal(HttpStatusCode.NoContent, (await w.BrowserAsync(HttpMethod.Post, $"/api/terminal/{id}/close")).Status);

        var recording = Html(await Get("/terminals/" + id));
        Assert.Contains("got: hello", recording);
        Assert.Contains("Test Owner", recording);
        // the way to the recording stands in the panel of the line (the title of a row writes it without script)
        var lines = System.Text.RegularExpressions.Regex.Matches(Html(await Get("/history")), "href=\"(/history\\?panel=[0-9a-f-]+)\"").Select(m => m.Groups[1].Value).Take(6).ToList();
        var recordingLinked = false;
        foreach (var line in lines) recordingLinked |= Html(await Get(line)).Contains("/terminals/" + id, StringComparison.Ordinal);
        Assert.True(recordingLinked, "a line of the history leads to the recording");
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("/settings/terminal")).StatusCode);            // the settings are the administrator's
        var admin = await w.Kit.AddPersonAsync("Test Admin", "admin");
        Assert.Equal(HttpStatusCode.OK, (await w.Kit.Client.SendAsync(w.Kit.Get("/settings/terminal", admin.Token), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/terminals/" + new string('0', 32))).StatusCode);
    }
}
