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

namespace DockerApp.Tests;

/// <summary>
/// Slice 9 (decision 77): the terminal of a container. The pure rules (text of a screen, the bounded buffer, the settings) need no database; the rest runs the app against the stand-in engine, whose exec starts a shell that echoes what it gets (it
/// answers a line with "got: ...", "exit" ends it, "big" writes much, "colors" writes escape sequences). Waits poll with generous limits: nothing here sleeps for a fixed time to see something happen. Needs the test database (BASE_TEST_DB).
/// </summary>
public class TerminalTests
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
        Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from outbox"));                    // a person's own terminal tells nobody
    }
}
