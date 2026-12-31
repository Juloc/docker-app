#:project ../src/Base.Accounts
#:property PublishAot=false
// The fixed walkthrough of an app (TEST-04): opens the door and every place of the menu at 375, 820, 1440 and 2560 px (all but 2560 also dark),
// saves a picture of each and reports what can be measured: a page wider than its window, a table that scrolls the page, layout that jumps
// while loading, errors in the console, failed requests and the load time. Run by walkthrough.sh against a throwaway instance; never against
// an installation with real data.
//
//   dotnet run walkthrough.cs -- <address> <output folder> [setup code]
//   dotnet run walkthrough.cs -- --flows <address> <output folder> <flow file>...    (flows.sh; the flow tests of docs/FLOWS.md)
//
// An app is server pages that work without script. The tool makes its account through the door's own forms (the first-start wizard: code, Welcome, Account with the Password card, "Later" for the second factor; then an authenticator on the account page, and a sign-in in two steps with a recovery code), walks the door, every place of the menu, the paths of the pages
// file and one unknown address at 375, 820 and 1440 px, light and dark, once with script and once with script off (PAGE-01), and reads the server time and the counts of every page from its
// answer headers (PERF-01, PERF-02). A line of the pages file may hold "{{select ...}}": the query runs in the throwaway database (WALK_SQL is the command that runs it) and its answer stands there.
//
// Decision 878: after a page has loaded nothing on it changes by itself. Each light view of a phone and of a computer with script is first loaded with no script file at all (what stands at first paint) and then as ever; a visible element that appears or goes between the two (1.5 s after load, no
// input) is a fault, one that only moves or resizes by more than 1 px is reported (C-10); live regions and running media are the named exceptions.
// Step 5 of 1.0 (script only where a view is live): the pictures show the pages as they are at rest, and
// (100 ms); and a short list of behaviours that only a
// browser can show is driven for real (real mouse and key events): the click on a row, choosing rows and the bulk button, the dropdown with search (filter, arrows, Enter, Escape, type-ahead, the same room
// before and after, the sheet on a phone), and the colour that shows at once. They are listed in the summary and a failed one is a fault.
//
// No package (CODE-02): the Chromium of the machine is driven over its DevTools protocol, a WebSocket of .NET. WALK_CHROME names the binary,
// WALK_PAGES a file with more paths (one per line, "#/items/1"; "@start /path" names the page a signed-in person lands on when it is not "/", "@behaviours" asks for the behaviours of the start app's own pages), WALK_AFTER_SETUP a command that runs once the test account exists (seed data).
// WALK_PICTURES (0.5.1, DOC-04) turns it into the maker of the README pictures: "name=path name=path" are the pages, each taken at 375 px
// (sharp, twice the pixels) and 1440 px, light and dark, and at 2560 px, light, as the window shows it, in English, named <name>-<phone|wide|big>-<light|dark>.png;
// the door is not taken. WALK_FULLPAGE=1 makes each picture the whole page (up to 6000 px high, 8000 for pictures), not only the window. WALK_ACCENT=#rrggbb sets a person's colour on every picture. The checks still run and are reported.
// WALK_STYLES=<folder> (walkthrough.sh --styles <folder>, tools/style-diff.sh) turns it into the maker of the style dump: after the account is made the normal walk is skipped and, for
// every case at 375 and 1440 px, light and dark, with reduced motion, fonts loaded and the browser's clock fixed, it writes <folder>/<case>-<phone|wide>-<light|dark>.txt: one line per element
// in document order (a path of tag:nth-of-type), then its computed style as property=value, sorted by property, written only where the value differs from the parent's (the first line, html, in full),
// and the ::before and ::after that have content. Cases: every page of the catalogue (/base/catalog and its own ?only= pages), the door (setup, sign-in, the unknown address) and the real desktop
// (/base/catalog/desk: two overlapping windows and the dock, the start menu, the person menu, on a phone the launcher, its drawer and the overview of open apps). style-diff.sh compares two such folders.
// The test account is made here with a random password that is never printed or stored, and only on this machine (localhost).
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Base.Accounts;

// the page list logic alone, for a test: dotnet run walkthrough.cs -- --parse-pages <pages file> [in-base]
if (args.Length >= 2 && args[0] == "--parse-pages")
{
    var parsed = ReadPageList(File.ReadAllLines(args[1]), args.Length > 2 && args[2] == "in-base");
    Console.WriteLine($"start={parsed.Start}");
    Console.WriteLine($"behaviours={(parsed.OwnBehaviours ? "yes" : "no")}");
    foreach (var path in parsed.Paths) { var (status, rest) = SplitStatus(path); Console.WriteLine(status == 200 ? path : $"{rest} expects {status}"); }
    return 0;
}
// the choice of the page for the phone-pill check alone, for a test: a start page without a pill and a second page with one
if (args.Length >= 1 && args[0] == "--pill-page")
{
    var withPill = new Dictionary<string, string> { ["/"] = "none", ["/second"] = "pill", ["/third"] = "pill" };
    var (frame, path) = await FirstShellPage(["/", "/second", "/third"], p => Task.FromResult(withPill[p]));
    Console.WriteLine($"{frame} {path}");
    var (none, nowhere) = await FirstShellPage(["/", "/x"], _ => Task.FromResult("none"));
    Console.WriteLine($"{none} {nowhere ?? "-"}");
    return 0;
}
// The document the steps of a flow work in: the page itself, or on a desk that shows places as windows (decision 503: "open /x" leads to "/" with the page in a frame)
// the page in the front window of the desk. A frame of another origin cannot be read, so the top document stays.
// Only a window that is really in front counts: the element at the middle of its frame belongs to it (on a phone the launcher may lie over an open window); else the top document.
const string Fd = "(((d) => { try { const f = d?.querySelector('.d-work > .d-win.focus iframe, .d-work > .d-win:not(.min):last-child iframe'); if (!f || !f.checkVisibility()) return null; const r = f.getBoundingClientRect(); if (r.width < 1 || r.height < 1) return null; const at = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2); return at && (at === f || f.closest('.d-win').contains(at)) ? f.contentDocument : null; } catch { return null; } })(document.querySelector('b-desk')) || document)";
// the flow mode (flows.sh, docs/FLOWS.md): the same browser and account, but the steps of flow files instead of the walk
var flows = new List<Flow>();
var flowMode = args.Length > 0 && args[0] == "--flows";
if (flowMode)
{
    if (args.Length < 4) { Console.Error.WriteLine("usage: walkthrough.cs --flows <address> <output folder> <flow file>..."); return 2; }
    foreach (var file in args[3..])
    {
        try { flows.Add(ReadFlow(Path.GetFileNameWithoutExtension(file), File.ReadAllLines(file))); }
        catch (Exception e) when (e is FormatException or IOException) { Console.Error.WriteLine($"flow file {file}: {e.Message}"); return 2; }
    }
    args = Environment.GetEnvironmentVariable("FLOW_SETUP_CODE") is { Length: > 0 } code ? [args[1], args[2], code] : [args[1], args[2]];
}
if (args.Length < 2) { Console.Error.WriteLine("usage: walkthrough.cs <address> <output folder> [setup code]"); return 2; }
var address = args[0].TrimEnd('/');
var output = args[1];
var setupCode = args.Length > 2 ? args[2] : null;
var chrome = Environment.GetEnvironmentVariable("WALK_CHROME") is { Length: > 0 } c ? c : "chromium";
// more than this much of the window moving while a page loads is a fault (the layout shift score of the browser; 0 is a page that never jumps)
const double ShiftLimit = 0.05;
// the page side of the dump. The properties are the browser's own list of the computed style, sorted. A property is written only where its value differs from the one of the parent element (a pseudo-element: from its element);
// the first element is written in full. Whatever changes the computed style of an element therefore changes its own line, or the one of an element above it that it takes the value from.
const string StyleDumpScript = """
    (() => {
      const lines = [], vals = new Map(), seen = new Map();
      let names = null;
      const read = (cs) => { const v = []; for (const n of names) v.push(cs.getPropertyValue(n)); return v; };
      const diff = (v, base) => { let s = ''; for (let i = 0; i < names.length; i++) if (!base || v[i] !== base[i]) s += '\t' + names[i] + '=' + v[i]; return s; };
      const walk = (el, path, parent) => {
        const cs = getComputedStyle(el);
        if (!names) names = [...cs].sort();
        const v = read(cs);
        lines.push(path + diff(v, parent));
        for (const pseudo of ['::before', '::after']) {
          const ps = getComputedStyle(el, pseudo), c = ps.content;
          if (c && c !== 'none' && c !== 'normal') lines.push(path + pseudo + diff(read(ps), v));
        }
        const count = {};
        for (const child of el.children) {
          const tag = child.localName;
          if (tag === 'head' || tag === 'script' || tag === 'style' || tag === 'noscript') continue;
          count[tag] = (count[tag] || 0) + 1;
          walk(child, path + '/' + tag + ':' + count[tag], v);
        }
      };
      walk(document.documentElement, 'html', null);
      window.__styleLines = lines;
      return lines.length;
    })()
    """;
Directory.CreateDirectory(output);
// the pages file of the app: its start page and whether the behaviours of the start app's own pages run (only in the base repository, or when the file says "@behaviours")
var pageList = ReadPageList(Environment.GetEnvironmentVariable("WALK_PAGES") is { Length: > 0 } listFile && File.Exists(listFile) ? File.ReadAllLines(listFile) : [], Environment.GetEnvironmentVariable("WALK_IN_BASE") == "1");
var startPath = pageList.Start;

var pictures = (Environment.GetEnvironmentVariable("WALK_PICTURES") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(x => x.Split('=', 2)).Where(x => x.Length == 2 && x[0].Length > 0 && x[1].Length > 0).Select(x => (Name: x[0], Path: System.Text.RegularExpressions.Regex.Replace(x[1], @"\{\{[^}]*\}\}", m => m.Value.Replace('~', ' ')))).ToList();       // a query in {{...}} writes its spaces as ~ (the list is split at spaces)
// the budget of the server time of a warm page (PERF-01), and how often it is asked: some requests to warm it, then the ones whose median counts
const double ServerMsLimit = 30;
const int WarmRuns = 3, MeasuredRuns = 10;
// WALK_FULLPAGE=1 (with WALK_PICTURES): each README picture shows the whole page, not only the window (an example below the fold can be pictured)
var fullPage = Environment.GetEnvironmentVariable("WALK_FULLPAGE") == "1";
// WALK_STYLES=<folder>: the style dump (see the header) instead of the walk
var styleDir = Environment.GetEnvironmentVariable("WALK_STYLES") is { Length: > 0 } stylesFolder ? stylesFolder : null;
// WALK_WIDE=<px> (with WALK_PICTURES): the width of the wide pictures, 1440 by default
var PicWide = int.TryParse(Environment.GetEnvironmentVariable("WALK_WIDE"), out var picWide) && picWide is >= 600 and <= 3000 ? picWide : 1440;
var views = pictures.Count > 0
    ? new (string Name, int Width, int Height, bool Dark, int Scale)[] { ("phone-light", 375, 812, false, 2), ("phone-dark", 375, 812, true, 2), ("wide-light", PicWide, 900, false, 1), ("wide-dark", PicWide, 900, true, 1), ("big-light", 2560, 1440, false, 1) }
    : [("phone", 375, 812, false, 1), ("phone-dark", 375, 812, true, 1), ("tablet", 820, 1180, false, 1), ("tablet-dark", 820, 1180, true, 1), ("wide", 1440, 900, false, 1), ("wide-dark", 1440, 900, true, 1), ("big", 2560, 1440, false, 1)];     // big: the owner's screen (WQHD, 22 Dec 2026), where a page shows whether it uses the room
var timings = new List<Timing>();
var measuredParts = new HashSet<string>();
var behaviours = new List<(string Name, string? Fault)>();
string? walkPass = null;       // the password of the test account the walk made (the door behaviours of the account pages need it)
var results = new List<View>();
View? current = null;
var scriptOn = true;
var inflight = new ConcurrentDictionary<string, bool>();
var openStreams = new ConcurrentDictionary<string, string>();          // the event streams of the tab that are open now (request id -> address), for the one-stream-per-tab behaviour
var refused = new ConcurrentQueue<string>();                            // every answer of 400 or more, for a behaviour that says none may come
long lastActivity = Stopwatch.GetTimestamp();
// WALK_NODESK=1 (the start app with --desk-demo, tools/check.sh and the night): an app that shows its own places as windows (DeskOptions.OwnPlaces, decision 503) leads every
// visit from the address bar to its desk, so a wide walk would see the desk with a window instead of the page, and a behaviour that opens a page would land on the desk. With
// it, the walk's own top-level visits carry ?nodesk=1 on the way to the server only (Fetch: the page never sees it); the desk page and the windows' frames are left as they are.
var keepPages = !flowMode && Environment.GetEnvironmentVariable("WALK_NODESK") == "1";
TaskCompletionSource loaded = new();

var profile = Path.Combine(Path.GetTempPath(), "base-walk-" + Guid.NewGuid().ToString("N"));
Process? browser = null;
try
{
    string? endpoint = null;
    var said = new ConcurrentQueue<string>();        // what Chromium wrote on its error stream, the last lines shown when it opens no port
    foreach (var sandbox in new[] { true, false })
    {
        Directory.CreateDirectory(profile);
        var start = new ProcessStartInfo(chrome) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "--headless=new", "--remote-debugging-port=0", "--user-data-dir=" + profile, "--no-first-run", "--no-default-browser-check", "--disable-gpu", "--disable-dev-shm-usage", "--hide-scrollbars", "about:blank" })
            start.ArgumentList.Add(a);
        // inside a container Chromium cannot build its sandbox; the walkthrough only opens the own app on this machine
        if (!sandbox) { start.ArgumentList.Add("--no-sandbox"); Console.WriteLine("note: Chromium started without its sandbox (it did not start with it)"); }
        browser = Process.Start(start) ?? throw new InvalidOperationException("Chromium did not start: " + chrome);
        browser.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } l) { said.Enqueue(l); while (said.Count > 12) said.TryDequeue(out string? dropped); } }; browser.OutputDataReceived += (_, _) => { };
        browser.BeginErrorReadLine(); browser.BeginOutputReadLine();
        var port = Path.Combine(profile, "DevToolsActivePort");
        // up to 30 s: a runner busy with the build and the flows of the same job was seen to need more than the 15 s it had
        for (var i = 0; i < 300 && !File.Exists(port) && !browser.HasExited; i++) await Task.Delay(100);
        if (File.Exists(port))
        {
            await Task.Delay(100);
            var lines = File.ReadAllLines(port);
            endpoint = $"ws://127.0.0.1:{lines[0]}{lines[1]}";
            break;
        }
        try { browser.Kill(true); } catch (InvalidOperationException) { }
        try { Directory.Delete(profile, true); } catch (IOException) { }
    }
    if (endpoint is null) { Console.Error.WriteLine("Chromium did not open its DevTools port: " + chrome + (said.IsEmpty ? "" : "\n  it said: " + string.Join("\n  ", said))); return 2; }

    using var cdp = new Cdp();
    await cdp.ConnectAsync(endpoint);
    var target = (string)(await cdp.Send("Target.createTarget", new JsonObject { ["url"] = "about:blank" }))!["targetId"]!;
    cdp.Session = (string)(await cdp.Send("Target.attachToTarget", new JsonObject { ["targetId"] = target, ["flatten"] = true }))!["sessionId"]!;

    cdp.Event += (method, p) =>
    {
        switch (method)
        {
            case "Page.loadEventFired": loaded.TrySetResult(); Touch(); break;
            case "Network.requestWillBeSent":
                // a live feed stays open for ever: it is not part of loading
                if ((string?)p["type"] is not ("EventSource" or "WebSocket")) inflight[(string)p["requestId"]!] = true;
                if ((string?)p["type"] == "EventSource") openStreams[(string)p["requestId"]!] = (string?)p["request"]?["url"] ?? "";
                Touch(); break;
            case "Network.loadingFinished": inflight.TryRemove((string)p["requestId"]!, out _); openStreams.TryRemove((string)p["requestId"]!, out _); Touch(); break;
            case "Network.loadingFailed":
                inflight.TryRemove((string)p["requestId"]!, out _); openStreams.TryRemove((string)p["requestId"]!, out _); Touch();
                if ((bool?)p["canceled"] != true && (string?)p["errorText"] is { } why && !why.Contains("ERR_ABORTED", StringComparison.Ordinal)) current?.Requests.Add(Short(why));
                break;
            case "Network.responseReceived":
                // the page that is asked for may answer with the status it is expected to (the error card of an unknown address is a 404 by design)
                if ((int?)p["response"]?["status"] is >= 400 and var status && !((string?)p["type"] == "Document" && current is not null && status == current.Expect))
                    current?.Requests.Add(Short($"{status} {Rel((string?)p["response"]?["url"] ?? "")}"));
                // for a behaviour that says no request may be refused
                if ((int?)p["response"]?["status"] is >= 400 and var code) refused.Enqueue(Short($"{code} {Rel((string?)p["response"]?["url"] ?? "")}"));
                break;
            case "Fetch.requestPaused":
                if (keepPages && (string?)p["resourceType"] == "Document" && (string?)p["frameId"] == target && (string?)p["request"]?["method"] == "GET"
                    && Uri.TryCreate((string?)p["request"]?["url"], UriKind.Absolute, out var visit) && visit.GetLeftPart(UriPartial.Authority) == new Uri(address).GetLeftPart(UriPartial.Authority)
                    && !visit.Query.Contains("nodesk=", StringComparison.Ordinal))
                {
                    var marked = visit.AbsoluteUri.Split('#')[0] + (visit.Query.Length > 0 ? "&" : "?") + "nodesk=1";
                    _ = cdp.Send("Fetch.continueRequest", new JsonObject { ["requestId"] = (string)p["requestId"]!, ["url"] = marked });
                    break;
                }
                // an embedded app of the desk demo (an example.com address, which does not exist): a small page of its own, so a frame is a real frame without the network
                if (Uri.TryCreate((string?)p["request"]?["url"], UriKind.Absolute, out var paused) && paused.Host.EndsWith(".example.com", StringComparison.Ordinal))
                {
                    _ = cdp.Send("Fetch.fulfillRequest", new JsonObject { ["requestId"] = (string)p["requestId"]!, ["responseCode"] = 200,
                        ["responseHeaders"] = new JsonArray(new JsonObject { ["name"] = "Content-Type", ["value"] = "text/html; charset=utf-8" }),
                        ["body"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>" + paused.Host + "</title><body style=\"margin:0;font:14px sans-serif;background:#fff;color:#111;min-height:100vh\"><p style=\"padding:12px\">" + paused.Host + "</p><button id=a style=\"margin:12px\">One</button> <button id=b>Two</button>")) });
                    break;
                }
                _ = cdp.Send("Fetch.continueRequest", new JsonObject { ["requestId"] = (string)p["requestId"]! });
                break;
            case "Runtime.consoleAPICalled":
                if ((string?)p["type"] == "error")
                    current?.Console.Add(Short(string.Join(' ', p["args"]!.AsArray().Select(a => (string?)a?["description"] ?? a?["value"]?.ToString() ?? ""))));
                break;
            case "Runtime.exceptionThrown":
                current?.Console.Add(Short("page error: " + ((string?)p["exceptionDetails"]?["exception"]?["description"] ?? (string?)p["exceptionDetails"]?["text"])));
                break;
            case "Log.entryAdded":
                // a failed request is already counted as a request
                if ((string?)p["entry"]?["level"] == "error" && (string?)p["entry"]?["source"] != "network") current?.Console.Add(Short((string?)p["entry"]?["text"] ?? ""));
                break;
        }
    };
    foreach (var domain in new[] { "Page", "Runtime", "Network", "Log" }) await cdp.Send(domain + ".enable");
    // the app's worker (/sw.js) would fetch a page itself once it controls the tab, past the Fetch domain of the tab: with WALK_NODESK it is not registered in this tab
    // (its registration is refused as on a browser without workers, which pwa.js allows), so every visit is marked; bypassing it instead hung the browser
    if (keepPages) await cdp.Send("Page.addScriptToEvaluateOnNewDocument", new JsonObject { ["source"] = "if (window.ServiceWorkerContainer) ServiceWorkerContainer.prototype.register = () => Promise.reject(new Error('no worker in the walkthrough'));" });
    await FetchOff();
    // WALK_SLOWNET=<ms>: every request takes that long more and nothing is cached, as on a cold browser on a slow line (to see what moves while files arrive)
    if (int.TryParse(Environment.GetEnvironmentVariable("WALK_SLOWNET"), out var slowMs) && slowMs > 0)
    {
        await cdp.Send("Network.setCacheDisabled", new JsonObject { ["cacheDisabled"] = true });
        await cdp.Send("Network.emulateNetworkConditions", new JsonObject { ["offline"] = false, ["latency"] = slowMs, ["downloadThroughput"] = -1, ["uploadThroughput"] = -1 });
    }
    // counts how much of the window moved by itself while the page loaded (moves right after a tap or a key do not count)
    await cdp.Send("Page.addScriptToEvaluateOnNewDocument", new JsonObject
    {
        ["source"] = "window.__shift = 0; window.__shiftInfo = []; try { new PerformanceObserver((l) => { for (const e of l.getEntries()) if (!e.hadRecentInput) { window.__shift += e.value; window.__shiftInfo.push(Math.round(e.startTime) + 'ms ' + e.value.toFixed(3) + ' ' + (e.sources || []).map((s) => ((s.node && (s.node.nodeName + '.' + (s.node.className || ''))) || '?') + '(' + Math.round(s.previousRect.y) + '>' + Math.round(s.currentRect.y) + ' h' + Math.round(s.previousRect.height) + '>' + Math.round(s.currentRect.height) + ')').join(',')); } }).observe({ type: 'layout-shift', buffered: true }); } catch (e) {}",
    });

    if (flowMode) return await RunFlowsAsync();

    var note = "";
var behaviourNote = "";
var walkedPages = new List<string>();      // the paths the walk visited (the menu's and the app's pages file), so a behaviour can look for its page where the app has it
var skippedBehaviours = new List<string>();
    if (styleDir is not null)
    {
        if (await StyleWalkAsync(styleDir) is { } styleFailure) { Console.Error.WriteLine(styleFailure); return 2; }
        return 0;
    }
    if (await WalkPagesAsync() is { } failure) { Console.Error.WriteLine(failure); return 2; }

    // ---- the summary: one line per view, then the faults, then one table of what the server said ----
    var text = new StringBuilder();
    text.AppendLine("| page | view | script | load ms | wider than the window | table scrolls the page | layout shift | console errors | failed requests | note |");
    text.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
    foreach (var r in results)
        text.AppendLine($"| {r.Page} | {r.Name} {r.Width} | {(r.Script ? "on" : "off")} | {r.LoadMs?.ToString() ?? "-"} | {(r.Wide ? $"yes ({r.ScrollWidth} px)" : "no")} | {(r.Tables > 0 ? "yes" : "no")} | {(r.Script ? r.Shift.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "-")} | {r.Console.Count} | {r.Requests.Count} | {r.Note} |");
    var faults = new List<(string Page, string Text)>();
    foreach (var r in results)
    {
        var at = $"{r.Page} @{r.Name}{(r.Script ? "" : " without script")}";
        void Fault(string what) => faults.Add((r.Page, $"{at}: {what}"));
        if (r.Failed) Fault($"did not open ({r.Note})");
        if (r.Wide) Fault($"the page is {r.ScrollWidth} px wide in a window of {r.Width} px (MOBILE-02){(r.WideBy.Length > 0 ? "; furthest part: " + r.WideBy : "")}");
        if (r.Tables > 0) Fault("a table is wider than the window and no wrapper of its own holds it (MOBILE-02)");
        if (r.Script && r.Shift > ShiftLimit) Fault($"the layout jumped while loading (shift {r.Shift:0.000}, limit {ShiftLimit:0.00}; SHELL-02; what moved: {(r.ShiftInfo.Length > 700 ? r.ShiftInfo[..700] : r.ShiftInfo)})");
        if (!r.Script && !r.Failed && !r.HasContent) Fault("the page shows nothing without script (PAGE-01)");
        if (!r.Script && !r.Failed && !r.HasTitle) Fault("the page has no title and no heading without script (PAGE-01)");
        if (r.Changed.Count > 0) Fault($"a part appeared or went after the load (decision 878), {r.Changed.Count} element(s): {string.Join("; ", r.Changed.Take(6))}");
        if (r.Moved.Count > 0) Fault($"moved or resized after first paint: {string.Join("; ", r.Moved.Take(6))} ({r.Moved.Count} element(s); report only)");
        foreach (var form in r.FormsWithoutSubmit.Distinct()) Fault($"the form '{form}' has no way to be sent without script (PAGE-01)");
        if (r.FillCards > 1) Fault($"{r.FillCards} cards have the accent fill, at most one per page (decision 387)");
        foreach (var x in r.Sticking.Distinct()) Fault($"sticks out: {x} px (UI-06)");
        foreach (var x in r.TextButtons.Distinct()) Fault($"look: button {x} (report only)");
        foreach (var x in r.Clipped.Distinct()) Fault($"look: {x} px (cut or drawn over a corner; report only)");
        foreach (var x in r.Touching.Distinct()) Fault($"{x} (KIT-06)");
        if (r.BadRows.Count > 0) Fault($"{r.BadRows.Count} explorer row(s) are {string.Join("/", r.BadRows.Distinct().Order())} px high, not 32 to 36 (UI-17)");
        foreach (var b in r.ButtonsWithoutIcon.Distinct()) Fault($"the button '{b}' in an action row has no icon at its start (KIT-03)");
        foreach (var b in r.HeadKeys.Distinct()) Fault($"the button '{b}' stands in the page's head: the page's actions are one list (UI-25)");
        foreach (var b in r.Twice.Distinct()) Fault($"an action stands twice on the page (UI-25): {b}");
        foreach (var x in r.Dialog.Distinct()) Fault($"dialog: {x} (report only)");
        foreach (var x in r.Console.Distinct()) Fault("console: " + x);
        foreach (var x in r.Requests.Distinct()) Fault("request: " + x);
    }
    foreach (var t in timings)
    {
        if (t.Note is { } failed) faults.Add((t.Page, $"{t.Page}: {failed}"));
        else if (t.Status != t.Expect) faults.Add((t.Page, $"{t.Page}: asked ten times it answered {t.Status}, not {t.Expect}"));
        if (t.Median is { } ms && ms > t.Limit) faults.Add((t.Page, $"{t.Page}: the server needs {ms:0.0} ms (median of {MeasuredRuns} warm requests), over {t.Limit:0} ms (PERF-01)"));
        if (t.Budget is { } b)
        {
            if (t.Calls > b.Calls) faults.Add((t.Page, $"{t.Page}: {t.Calls} service calls, budget {b.Calls} (PERF-02)"));
            if (t.Trips > b.Trips) faults.Add((t.Page, $"{t.Page}: {t.Trips} trips to the database, budget {b.Trips} (PERF-02)"));
            if (t.Bytes > b.Kb * 1000) faults.Add((t.Page, $"{t.Page}: {t.Bytes / 1000.0:0.0} kB of HTML, budget {b.Kb} kB (PERF-04)"));
        }
    }
    foreach (var (name, fault) in behaviours) if (fault is not null) faults.Add(("behaviour", $"behaviour '{name}': {fault}"));
    var distinct = faults.Distinct().ToList();
    text.AppendLine();
    text.AppendLine($"{results.Count} views, {distinct.Count} fault(s), slowest load {(results.Count == 0 ? 0 : results.Max(r => r.LoadMs ?? 0))} ms.");
    foreach (var f in distinct) text.AppendLine("- " + f.Text);
    if (note.Length > 0) text.AppendLine(note);
    if (behaviourNote.Length > 0) text.AppendLine(behaviourNote);
    foreach (var skipped in skippedBehaviours) text.AppendLine(skipped);
    if (behaviours.Count > 0)
    {
        // what only a browser can show, driven with real mouse and key events (step 5)
        text.AppendLine();
        text.AppendLine("| behaviour (real mouse and keys) | result |");
        text.AppendLine("|---|---|");
        foreach (var (name, fault) in behaviours) text.AppendLine($"| {name} | {(fault is null ? "ok" : "FAILED: " + Short(fault))} |");
    }
    if (timings.Count > 0)
    {
        // what the server says of each page (Server-Timing and X-Base-Counts, the median of the warm requests) against its budgets
        text.AppendLine();
        text.AppendLine($"| page | ms (median of {MeasuredRuns}) | calls | trips | kB | faults |");
        text.AppendLine("|---|---|---|---|---|---|");
        foreach (var t in timings)
            text.AppendLine($"| {t.Page} | {t.Median?.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) ?? "-"} | {(t.Median is null ? "-" : t.Calls)} | {(t.Median is null ? "-" : t.Trips)} | {(t.Median is null ? "-" : (t.Bytes / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))} | {distinct.Count(f => f.Page == t.Page)} |");
        text.AppendLine($"Budgets: {ServerMsLimit:0} ms for a page and {Math.Max(ServerMsLimit, timings.Max(t => t.Limit)):0} ms for a part; calls, trips and kB as each page declares them (X-Base-Budget; default 3, 3, 100).");
    }
    text.AppendLine();
    text.AppendLine("Pictures: " + output + " (look at them: the numbers do not show a page that is merely ugly, TEST-02)");
    if (pictures.Count == 0) File.WriteAllText(Path.Combine(output, "summary.md"), text.ToString());     // the README's folder gets only its pictures
    Console.Write(text);
    return distinct.Count == 0 ? 0 : 1;

    // ---- helpers ----
    // the catalogue is one page per group (decision 816): opens the first group page that holds the selector (the groups as the bar of /base/catalog links them)
    async Task OpenCatalogWith(string selector)
    {
        await Open(address + "/base/catalog");
        var sel = System.Text.Json.JsonSerializer.Serialize(selector);
        if (await Eval($"document.querySelector({sel}) !== null") == "true") return;
        var groups = JsonNode.Parse(await Eval("JSON.stringify([...new Set([...document.querySelectorAll('a[href^=\"/base/catalog?group=\"]')].map(a => a.getAttribute('href')))])"))!.AsArray();
        foreach (var g in groups.Select(n => (string)n!).Where(g => !g.Contains('&')))
        {
            await Open(address + g);
            if (await Eval($"document.querySelector({sel}) !== null") == "true") return;
        }
    }
    // the Fetch domain pauses the requests of these patterns (a behaviour's own) and, with WALK_NODESK=1, the walk's top-level visits (keepPages); FetchOff keeps only the latter
    async Task FetchOn(params string[] patterns)
    {
        var list = new JsonArray(patterns.Select(x => (JsonNode)new JsonObject { ["urlPattern"] = x }).ToArray());
        if (keepPages) list.Add(new JsonObject { ["urlPattern"] = "*", ["resourceType"] = "Document" });
        if (list.Count == 0) await cdp.Send("Fetch.disable");
        else await cdp.Send("Fetch.enable", new JsonObject { ["patterns"] = list });
    }
    Task FetchOff() => FetchOn();

    void Touch() => Interlocked.Exchange(ref lastActivity, Stopwatch.GetTimestamp());

    async Task<string> Eval(string expression)
    {
        var r = await cdp.Send("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["awaitPromise"] = true, ["returnByValue"] = true });
        if (r?["exceptionDetails"] is { } bad) throw new InvalidOperationException((string?)bad["exception"]?["description"] ?? bad.ToJsonString());
        return r?["result"]?["value"]?.ToString() ?? "";
    }

    // opens an address and waits until the page has come to rest; an address with a place behind # is opened from an empty page, or it would
    // not load anew (any other address loads anew, even the one already open: decision 536 took the empty page away from every other view)
    async Task<int> Open(string url)
    {
        if (url.Contains('#'))
        {
            await cdp.Send("Page.navigate", new JsonObject { ["url"] = "about:blank" });
            await Task.Delay(100);
        }
        inflight.Clear();
        loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var began = Stopwatch.GetTimestamp();
        Touch();
        await cdp.Send("Page.navigate", new JsonObject { ["url"] = url });
        return await Rest(began);
    }

    // waits for the load event of the navigation that was just started, then until nothing is fetched any more
    async Task<int> Rest(long began, int quietMs = 200)
    {
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
        // at rest: nothing is being fetched and nothing was for 200 ms (10 seconds at most); a page without script has nothing that comes later.
        // the quiet time only has to cover what a script fetches right after the load
        // (it was 500 ms, decision 536: about half the time of the whole walkthrough went to fixed waits while the machine was idle)
        var quiet = TimeSpan.FromMilliseconds(scriptOn ? quietMs : 100);
        while (Stopwatch.GetElapsedTime(began) < TimeSpan.FromSeconds(10) && !(inflight.IsEmpty && Stopwatch.GetElapsedTime(Interlocked.Read(ref lastActivity)) > quiet))
            await Task.Delay(50);
        var ms = (int)Stopwatch.GetElapsedTime(began, Interlocked.Read(ref lastActivity)).TotalMilliseconds;
        await Drawn();
        return ms;
    }

    // the last change is drawn: two frames have passed (a layout shift is reported by then), at most 300 ms (it was a fixed 250 ms, decision 536).
    // With the page's script off the browser runs no timer and no frame callback, not even for the tool's own expression: a short fixed wait there
    async Task Drawn()
    {
        if (!scriptOn) { await Task.Delay(100); return; }
        var frames = Eval("new Promise((done) => { setTimeout(done, 300); requestAnimationFrame(() => requestAnimationFrame(() => done())); })");
        try { await frames.WaitAsync(TimeSpan.FromMilliseconds(500)); }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException) { _ = frames.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); }
    }

    // runs something in the page that starts a navigation (a click on a submit button) and waits for the answer to come to rest
    async Task Navigate(string expression)
    {
        inflight.Clear();
        loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var began = Stopwatch.GetTimestamp();
        Touch();
        await Eval(expression);
        // after a click the page's script may take a while before it fetches anything (a dialog, a form sent by script): the longer quiet time stays here
        await Rest(began, 500);
    }

    // the visible elements of the page with their boxes in the document; live regions, what says it is live and running media are left out (they are meant to change), and what is filled into a place that is already drawn: the row menu into the
    // "⋮" whose dots stand from the first paint (Table.css), the column grips that are not seen before the pointer is on them, and the rows an endless list added (Pager.js marks them) with its line
    async Task<List<Box>> Boxes()
    {
        var json = await Eval("""
            (() => {
              const LIVE = '[aria-live],[role=status],[role=alert],[role=log],[role=timer],video,audio,canvas,b-region,b-feed,b-log,b-terminal,b-job,b-steptimeline,b-wake,b-clock,.d-clock,.skeleton,.t-grip,.t-more details.menu-wrap,td.c-act details.menu-wrap,[data-paged],b-pager';
              const out = [];
              for (const e of document.body.querySelectorAll('*')) {
                const tag = e.tagName.toLowerCase();
                if (tag !== 'svg' && e.closest('svg')) continue;
                if (e.closest(LIVE) || !e.checkVisibility({ opacityProperty: true, visibilityProperty: true })) continue;
                const r = e.getBoundingClientRect();
                if (r.width <= 1 || r.height <= 1) continue;
                out.push([tag, tag + (e.classList.length ? '.' + [...e.classList].join('.') : ''), r.x + scrollX, r.y + scrollY, r.width, r.height]);
              }
              return JSON.stringify(out);
            })()
            """);
        return [.. JsonNode.Parse(json)!.AsArray().Select(a => new Box((string)a![0]!, (string)a[1]!, (double)a[2]!, (double)a[3]!, (double)a[4]!, (double)a[5]!))];
    }

    async Task<List<Box>> FirstPaint(string url)
    {
        await cdp.Send("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray("*.js", "*.js?*") });
        try { await Open(url); return await Boxes(); }
        finally { await cdp.Send("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray() }); }
    }

    // what differs 1.5 s after the load from the first paint: an element that only moved or changed its size is a shift (reported only, C-10); one with no counterpart appeared, went or was swapped (a fault, decision 878)
    async Task ChangedSince(List<Box> first, View r)
    {
        await Task.Delay(1300);        // Open has waited for the quiet (about 200 ms): this is 1.5 s after the load
        var left = (await Boxes()).ToList();
        var gone = first.ToList();
        static bool Near(double a, double b) => Math.Abs(a - b) <= 1;
        void Pair(Func<Box, Box, bool> same, bool moved)
        {
            for (var i = 0; i < gone.Count; i++)
            {
                var a = gone[i];
                var at = left.FindIndex(b => b.Tag == a.Tag && same(a, b));
                if (at < 0) continue;
                if (moved) r.Moved.Add($"{a} -> {left[at].X:0},{left[at].Y:0} {left[at].W:0}x{left[at].H:0}");
                left.RemoveAt(at);
                gone.RemoveAt(i--);
            }
        }
        Pair((a, b) => Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.W, b.W) && Near(a.H, b.H), moved: false);
        Pair((a, b) => a.Name == b.Name, moved: true);
        Pair((a, b) => (Near(a.W, b.W) && Near(a.H, b.H)) || (Near(a.X, b.X) && Near(a.Y, b.Y)), moved: true);
        r.Changed.AddRange(gone.Select(a => "gone " + a));
        r.Changed.AddRange(left.Select(b => "appeared " + b));
    }

    async Task Visit(string page, string path, (string Name, int Width, int Height, bool Dark, int Scale) view, bool script = true, int expect = 200)
    {
        var r = new View(page, view.Name, view.Width) { Script = script, Expect = expect };
        results.Add(r);
        // a picture of a page without script only where the look is likely to differ: the phone and the wide window, light
        var picture = Path.Combine(output, pictures.Count > 0 ? $"{page}-{view.Name}.png" : $"{page}-{view.Name}-{view.Width}{(script ? "" : "-noscript")}.png");
        var takePicture = script || view.Name is "phone" or "wide";
        try
        {
            // script off: Chromium runs no script of the page (the scripts of the tool itself, sent over the protocol, still run)
            await cdp.Send("Emulation.setScriptExecutionDisabled", new JsonObject { ["value"] = !script });
            scriptOn = script;
            // a narrow window, not the browser's phone mode: in that mode Chromium reports no layout shift at all (tried with a page that jumps on purpose)
            await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = view.Width, ["height"] = view.Height, ["deviceScaleFactor"] = view.Scale, ["mobile"] = false });
            await cdp.Send("Emulation.setEmulatedMedia", new JsonObject { ["features"] = new JsonArray(new JsonObject { ["name"] = "prefers-color-scheme", ["value"] = view.Dark ? "dark" : "light" }) });
            // decision 878: first the page without any script file (what stands at first paint: the server's HTML and the stylesheets), then as ever; light views with script only (dark has the same boxes)
            List<Box>? first = null;
            // at two widths, the phone and the computer: asking it at all four made the walk a quarter of an hour longer and found the same
            if (script && !view.Dark && view.Width is (375 or 1440)) first = await FirstPaint(address + path);
            current = r;
            r.LoadMs = await Open(address + path);
            // a page that leads on by itself (the list of the settings on a wide screen) is another page now: nothing to compare
            if (first is not null && (await Eval("location.pathname")) == path.Split('?', '#')[0]) await ChangedSince(first, r);
            var m = JsonNode.Parse(await Eval("""
                (() => {
                  const w = window.innerWidth, d = document.documentElement;
                  let loose = 0;
                  for (const t of document.querySelectorAll('table')) {
                    const r = t.getBoundingClientRect();
                    if (r.width === 0 || (r.right <= w + 1 && r.left >= -1)) continue;
                    let held = false;
                    for (let p = t.parentElement; p && p !== document.body; p = p.parentElement) {
                      if (getComputedStyle(p).overflowX === 'visible') continue;
                      const b = p.getBoundingClientRect();
                      held = b.right <= w + 1 && b.left >= -1;
                      break;
                    }
                    if (!held) loose++;
                  }
                  // what a page must still show and do without script: some text, a title, and a way to send each form (a button, or a single text field that Enter sends)
                  const main = document.querySelector('main') || document.body;
                  const heading = document.querySelector('h1');
                  const textTypes = ['text', 'search', 'url', 'tel', 'email', 'password', 'date', 'month', 'week', 'time', 'datetime-local', 'number'];
                  const unsent = [];
                  for (const f of document.forms) {
                    const els = [...f.elements];
                    if (els.some((e) => e.type === 'submit' || e.type === 'image')) continue;
                    if (els.filter((e) => e.tagName === 'INPUT' && textTypes.includes(e.type)).length === 1) continue;
                    unsent.push(f.getAttribute('action') || f.id || '?');
                  }
                  // KIT-03: a text button in an action row, a sheet's foot or a split button has an icon at its start (an icon-only button has no text and is left out, and so is a toggle: its words change when it is pressed)
                  const bare = [...document.querySelectorAll('.sheet-foot .btn, .form-actions .btn, .btn-split .btn, .action-bar .btn')]
                    .filter((b) => !b.classList.contains('icon-only') && !b.closest('.bulk-tools') && !b.hasAttribute('aria-pressed') && b.textContent.trim().length > 0 && !b.querySelector('svg.icon') && (b.getClientRects().length > 0 || b.closest('.split-pop')))
                    .map((b) => b.textContent.trim().slice(0, 30));
                  // decision 1091: a page has ONE list of actions, in the pill or the top bar: none stands in the page's head (the way back and the head's tabs are none) and none stands a second time on the page
                  const shown = (b) => b.getClientRects().length > 0 && getComputedStyle(b).visibility !== 'hidden';
                  const headKeys = [...document.querySelectorAll('.page-head .btn')].filter((b) => !b.closest('.page-back, .page-tabs, .page-acts') && shown(b)).map((b) => (b.textContent.trim() || b.getAttribute('aria-label') || '?').slice(0, 30));
                  const keyOf = (e) => e.matches('a[href]') ? (e.getAttribute('href').startsWith('#') ? '' : 'href ' + e.getAttribute('href')) : e.getAttribute('form') ? 'form ' + e.getAttribute('form') + ' ' + e.name + ' ' + e.value + ' ' + e.textContent.trim() : '';
                  // the frame's action areas: what is on show in them, and every line of the "⋮" (a closed popover)
                  const acted = [...document.querySelectorAll('.actions-dock .dock-acts > .btn, .shell-head .top-acts > .btn, .shell-head .top-acts > .top-change > .btn')].filter(shown)
                    .concat([...document.querySelectorAll(innerWidth < 900 ? '.head-more-menu > .menu-item' : '.actions-dock .dock-acts > .menu.act-menu > .menu-item')]);
                  const seenKeys = new Set(), twice = [];
                  for (const e of acted) { const k = keyOf(e); if (!k) continue; if (seenKeys.has(k)) twice.push(k); seenKeys.add(k); }
                  for (const e of document.querySelectorAll('.shell-main .page .btn')) { const k = keyOf(e); if (k && seenKeys.has(k) && shown(e) && !e.closest('.action-bar, .empty, tr, li')) twice.push(k); }
                  // decision 387: at most one card with the accent fill on a page (its own v-fill, or every plain card when the app's default is fill); the delete row is no card of this kind
                  const fills = document.documentElement.dataset.cards === 'fill' ? document.querySelectorAll('.card:not(.delrow):not([class*="v-"]), .card.v-fill').length : document.querySelectorAll('.card.v-fill').length;
                  // UI-06 (A6): nothing visibly reaches outside the nearest box that has a background, a border or round corners (a card, a row, a panel, a pill), nor outside the window;
                  // what sits in a scroller (overflow other than visible), a popover, a fixed or sticky part, a picture, the screen-reader class or a hidden part is left out
                  const boxCache = new WeakMap();
                  const isBox = (cs) => (cs.backgroundColor !== 'rgba(0, 0, 0, 0)' && cs.backgroundColor !== 'transparent') || parseFloat(cs.borderTopWidth) > 0 || parseFloat(cs.borderLeftWidth) > 0 || cs.borderTopLeftRadius !== '0px';
                  const nameOf = (e) => e.tagName.toLowerCase() + (e.id ? '#' + e.id : '') + [...e.classList].slice(0, 2).map((c) => '.' + c).join('');
                  const outside = [];
                  const reach = (e) => {
                    const q = e.getBoundingClientRect();
                    if (q.width === 0 || q.height === 0) return null;
                    const cs = getComputedStyle(e);
                    if (cs.visibility === 'hidden' || cs.display === 'none' || cs.opacity === '0' || cs.position === 'fixed' || cs.position === 'sticky' || e.classList.contains('sr-only') || e.matches(':popover-open, [hidden], [inert]')) return null;
                    let box = null;
                    for (let p = e.parentElement; p; p = p.parentElement) {
                      const ps = getComputedStyle(p);
                      if (ps.display === 'contents') continue;
                      if (ps.overflowX !== 'visible' || ps.overflowY !== 'visible' || ps.position === 'fixed' || ps.transform !== 'none' || p.matches(':popover-open, .sr-only') || (ps.display === 'none')) return null;
                      if (p === document.body || p === d) break;
                      if (!box && isBox(ps)) box = p;
                    }
                    let miss = 0;
                    if (q.right > w + 1) miss = Math.round(q.right - w); else if (q.left < -1) miss = Math.round(-q.left);
                    if (box) {
                      const b = box.getBoundingClientRect();
                      if (b.width > 0) {
                        const m = Math.max(q.right - b.right, b.left - q.left, q.bottom - b.bottom, b.top - q.top);
                        if (m > 1.5 && q.right <= w + 1) return nameOf(e) + ' out of ' + nameOf(box) + ' by ' + Math.round(m);
                      }
                    }
                    return miss > 0 ? nameOf(e) + ' out of the window by ' + miss : null;
                  };
                  for (const e of document.body.querySelectorAll('*')) {
                    if (e.closest('svg') && e.tagName.toLowerCase() !== 'svg') continue;
                    if (['SCRIPT', 'STYLE', 'TEMPLATE', 'OPTION', 'TR', 'TBODY', 'THEAD', 'COL', 'COLGROUP'].includes(e.tagName) || e.closest('template, b-switch, dialog:not([open])')) continue;
                    const x = reach(e);
                    if (x) { outside.push(x); if (outside.length >= 6) break; }
                  }
                  // which part makes a page wider than its window: the visible part that reaches furthest to the right (not in a scroller, not fixed), named so the fault can be found
                  let wideBy = '';
                  if (Math.max(d.scrollWidth, document.body ? document.body.scrollWidth : 0) > w + 1) {
                    let best = w + 1;
                    for (const e of document.body.querySelectorAll('*')) {
                      if (e.closest('svg, template, [hidden], .sr-only, [popover]:not(:popover-open)') && e.tagName.toLowerCase() !== 'svg') continue;
                      const q = e.getBoundingClientRect(); if (q.width === 0 || q.right <= best) continue;
                      let clip = false; for (let p = e; p && p !== document.body; p = p.parentElement) { const ps = getComputedStyle(p); if (p !== e && (ps.overflowX !== 'visible')) { clip = true; break; } if (ps.position === 'fixed' || ps.display === 'none') { clip = true; break; } }
                      if (!clip) { best = q.right; wideBy = nameOf(e) + (e.getAttribute('aria-label') ? ' "' + e.getAttribute('aria-label') + '"' : '') + ' in ' + nameOf(e.parentElement) + ' ends at ' + Math.round(q.right) + ' (width ' + Math.round(q.width) + ')'; }
                    }
                  }
                  // look check (owner's direction of 14 Dec): every button, chip, nav item and icon stays inside its nearest clipping parent (overflow hidden, clip, auto or scroll: on the clipped axis) and inside its nearest rounded parent;
                  // a part that sticks out is cut or drawn over a corner. Reported, never blocking (C-10).
                  const clipped = [];
                  const controls = 'button, a.btn, .btn, .chip, .tab, .nav-item, .capsule-item, .tabbar-item, [role="tab"], .person-button, .icon, svg.ic';
                  for (const e of document.body.querySelectorAll(controls)) {
                    if (clipped.length >= 8) break;
                    if (e.closest('template, dialog:not([open]), [hidden], [inert], .sr-only, svg svg, [popover], details:not([open]) > :not(summary), .menu, .dd-list, .toast, .sheet') || (e.tagName.toLowerCase() !== 'svg' && e.closest('svg'))) continue;
                    const q = e.getBoundingClientRect(); const cs = getComputedStyle(e);
                    if (q.width === 0 || q.height === 0 || cs.visibility === 'hidden' || cs.display === 'none' || cs.opacity === '0' || cs.position === 'fixed') continue;
                    let found = null;
                    for (let p = e.parentElement; p && p !== document.body && p !== d && !found; p = p.parentElement) {
                      const ps = getComputedStyle(p);
                      if (ps.display === 'contents') continue;
                      if (ps.position === 'fixed' && p.matches(':popover-open')) break;
                      const b = p.getBoundingClientRect();
                      if (b.width === 0 || b.height === 0) continue;
                      const clipX = ps.overflowX === 'hidden' || ps.overflowX === 'clip', clipY = ps.overflowY === 'hidden' || ps.overflowY === 'clip';
                      const scrollX = ps.overflowX === 'auto' || ps.overflowX === 'scroll';
                      const rounded = parseFloat(ps.borderTopLeftRadius) >= 8 && isBox(ps);
                      const mx = Math.max(q.right - b.right, b.left - q.left), my = Math.max(q.bottom - b.bottom, b.top - q.top);
                      const out = Math.max(clipX ? mx : 0, clipY || scrollX ? my : 0, rounded ? Math.max(mx, my) : 0);
                      if (out > 1.5) found = nameOf(e) + ' out of ' + nameOf(p) + (clipX || clipY || scrollX ? ' (clips)' : ' (rounded)') + ' by ' + Math.round(out);
                      if (clipX || clipY || scrollX) break;
                    }
                    if (found) clipped.push(found);
                  }
                  // the side menu (aside.side, wide only) is a scroller on the vertical axis, so the loop above does not see a part that runs out of it to the right: nothing in it is wider than it (reported, never blocking)
                  for (const side of document.querySelectorAll('aside.side')) {
                    const sb = side.getBoundingClientRect();
                    if (sb.width === 0 || clipped.length >= 8) continue;
                    const sideOut = [];
                    for (const e of side.querySelectorAll('*')) {
                      if (e.closest('svg, template, [hidden], [popover]:not(:popover-open), .sr-only')) continue;
                      const q = e.getBoundingClientRect(); if (q.width === 0 || q.height === 0) continue;
                      if (q.right - sb.right > 1.5 || sb.left - q.left > 1.5 || e.scrollWidth - e.clientWidth > 1.5 && getComputedStyle(e).overflowX === 'visible' && e.clientWidth > 0 && e.matches('a, button')) sideOut.push(nameOf(e) + ' out of aside.side by ' + Math.round(Math.max(q.right - sb.right, e.scrollWidth - e.clientWidth)));
                    }
                    if (side.scrollWidth - side.clientWidth > 1.5) sideOut.unshift('aside.side scrolls sideways by ' + Math.round(side.scrollWidth - side.clientWidth));
                    clipped.push(...sideOut.slice(0, 3));
                  }
                  // look check, buttons with a text: the text stays on ONE line and the icon sits on the line of the text (a grid made the icon stand above the text once). Reported, never blocking.
                  const textBtn = [];
                  for (const e of document.body.querySelectorAll('button, a.btn, .btn, .chip')) {
                    if (textBtn.length >= 8) break;
                    if (e.closest('template, dialog:not([open]), [hidden], [inert], .sr-only, [popover], details:not([open]) > :not(summary), .menu, .tab, .pill, .nav-item')) continue;
                    const q = e.getBoundingClientRect(); const cs = getComputedStyle(e);
                    if (q.width === 0 || q.height === 0 || cs.visibility === 'hidden' || cs.display === 'none' || cs.position === 'fixed') continue;
                    const rects = []; const walk = document.createTreeWalker(e, NodeFilter.SHOW_TEXT);
                    for (let n = walk.nextNode(); n; n = walk.nextNode()) {
                      if (!n.textContent.trim() || n.parentElement.closest('.sr-only, [hidden]')) continue;
                      const pcs = getComputedStyle(n.parentElement); if (pcs.position === 'absolute' && n.parentElement.getBoundingClientRect().width <= 1) continue;
                      const rg = document.createRange(); rg.selectNodeContents(n); for (const r of rg.getClientRects()) if (r.width > 1 && r.height > 1) rects.push(r);
                    }
                    if (rects.length === 0) continue;
                    const lines = new Set(rects.map((r) => Math.round((r.top + r.bottom) / 2 / 4)));
                    const lineH = Math.max(...rects.map((r) => r.height));
                    const ic = [...e.children].find((c) => c.matches('svg, .icon'));
                    let why = '';
                    if (lines.size > 1) why = 'its text wraps to ' + lines.size + ' lines';
                    else if (q.height > lineH * 3 + 8) why = 'it is ' + Math.round(q.height) + ' px high for a line of ' + Math.round(lineH);
                    else if (ic) { const ir = ic.getBoundingClientRect(); const tr = rects[0]; if (ir.width > 0 && Math.abs((ir.top + ir.bottom) / 2 - (tr.top + tr.bottom) / 2) > 4) why = 'its icon is not on the line of its text'; }
                    if (why) textBtn.push(nameOf(e) + ' "' + e.textContent.trim().replace(/\s+/g, ' ').slice(0, 24) + '": ' + why);
                  }
                  // KIT-06: a tag, chip, badge or pill keeps at least 3 px (a word space is 3.3 to 4.8 px at 13 to 16 px fonts; a glued one is 0 to 1 px) to the text or part next to it on its line; the kit parts write a gap themselves, so a glued one is a part that forgot it
                  const touching = [];
                  const gapOf = (a, b) => (a.right <= b.left ? b.left - a.right : b.right <= a.left ? a.left - b.right : -1);
                  const sameLine = (a, b) => Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) >= Math.min(a.height, b.height) / 2;
                  const sideRect = (n, atEnd) => {
                    if (n.nodeType === 3) {
                      if (!n.data.trim()) return null;
                      const rg = document.createRange(); rg.setStart(n, n.data.length - n.data.trimStart().length); rg.setEnd(n, n.data.trimEnd().length);   // the words only: a space at the edge is the gap itself
                      const rs = [...rg.getClientRects()].filter((q) => q.width > 0 && q.height > 0);
                      return rs.length ? rs[atEnd ? rs.length - 1 : 0] : null;
                    }
                    if (n.nodeType !== 1 || ['SCRIPT', 'STYLE', 'TEMPLATE'].includes(n.tagName)) return null;
                    const q = n.getBoundingClientRect(); const cs = getComputedStyle(n);
                    return q.width > 0 && q.height > 0 && cs.visibility !== 'hidden' && cs.position !== 'absolute' && cs.position !== 'fixed' ? q : null;
                  };
                  const wordOf = (n, atEnd) => { const x = ((n.nodeType === 3 ? n.data : n.textContent) || '').trim().replace(/\s+/g, ' '); return (atEnd ? x.slice(-12) : x.slice(0, 12)) || nameOf(n); };
                  for (const t of document.body.querySelectorAll('.badge, .chip, .schip, .nav-tag, .chip-count')) {
                    if (touching.length >= 6) break;
                    if (t.closest('svg, template, b-switch, [hidden], dialog:not([open])') || t.tagName.toLowerCase() === 'svg') continue;
                    const q = t.getBoundingClientRect(); const cs = getComputedStyle(t);
                    if (q.width === 0 || q.height === 0 || cs.visibility === 'hidden' || cs.display === 'none' || cs.opacity === '0') continue;
                    for (const side of [0, 1]) {
                      let n = side ? t.nextSibling : t.previousSibling, r = null;
                      while (n && !(r = sideRect(n, side === 0))) n = side ? n.nextSibling : n.previousSibling;
                      if (!r || !n) continue;
                      const g = gapOf(q, r);
                      if (g >= 0 && g < 3 && sameLine(q, r)) { touching.push("'" + wordOf(n, side === 0) + "' touches " + nameOf(t)); break; }
                    }
                  }
                  // UI-C1: rows of an explorer table are 32 to 36 px high on a wide window
                  const tall = w >= 1000 ? [...document.querySelectorAll('.t-explorer tr.t-row')].filter((tr) => tr.getBoundingClientRect().height > 0).filter((tr) => ![...tr.querySelectorAll('.c-title a, .c-title .t-text')].some((e) => e.getBoundingClientRect().height > parseFloat(getComputedStyle(e).fontSize) * 1.9)).map((tr) => Math.round(tr.getBoundingClientRect().height)).filter((h) => h < 32 || h > 36) : [];
                  return JSON.stringify({ width: Math.max(d.scrollWidth, document.body ? document.body.scrollWidth : 0), view: w, shift: window.__shift || 0, shiftInfo: (window.__shiftInfo || []).join(' | ') + ' || font: ' + performance.getEntriesByType('resource').filter((e) => e.name.includes('.woff2')).map((e) => Math.round(e.startTime) + '-' + Math.round(e.responseEnd)).join(',') + ' paint: ' + performance.getEntriesByType('paint').map((e) => e.name + '@' + Math.round(e.startTime)).join(','), tables: loose, height: Math.max(d.scrollHeight, window.innerHeight),
                    fills, outside, clipped, textBtn, wideBy, touching, rowHeights: tall, content: main.innerText.trim().length, title: document.title.trim().length > 0 && !!heading && heading.innerText.trim().length > 0, unsent, bare, headKeys, twice });
                })()
                """))!;
            current = null;
            r.ScrollWidth = (int)m["width"]!;
            r.Wide = r.ScrollWidth > (int)m["view"]! + 1;
            r.Tables = (int)m["tables"]!;
            r.Shift = (double)m["shift"]!;
            r.ShiftInfo = (string)m["shiftInfo"]!;
            if ((r.Shift > ShiftLimit && Environment.GetEnvironmentVariable("WALK_SHIFTINFO") == "1") || Environment.GetEnvironmentVariable("WALK_SHIFTINFO") == "all") Console.Error.WriteLine($"shift {page} {view.Name} {r.Shift:0.000}: {(string)m["shiftInfo"]!}");
            r.FillCards = (int)m["fills"]!;
            r.Sticking.AddRange(m["outside"]!.AsArray().Select(n => (string)n!));
            r.WideBy = (string)m["wideBy"]!;
            r.TextButtons.AddRange(m["textBtn"]!.AsArray().Select(n => (string)n!));
            r.Clipped.AddRange(m["clipped"]!.AsArray().Select(n => (string)n!));
            r.Touching.AddRange(m["touching"]!.AsArray().Select(n => (string)n!));
            r.BadRows.AddRange(m["rowHeights"]!.AsArray().Select(n => (int)n!));
            r.HasContent = (int)m["content"]! > 0;
            r.HasTitle = (bool)m["title"]!;
            r.FormsWithoutSubmit.AddRange(m["unsent"]!.AsArray().Select(n => (string)n!));
            r.ButtonsWithoutIcon.AddRange(m["bare"]!.AsArray().Select(n => (string)n!));
            r.HeadKeys.AddRange(m["headKeys"]!.AsArray().Select(n => (string)n!));
            r.Twice.AddRange(m["twice"]!.AsArray().Select(n => (string)n!));
            // a page that is a dialog is measured too (decision 1121, tools/dialog-measure.js): a gap below 6 px between two blocks or fields and a cut shadow are named
            var ruler = Path.Combine(Path.GetDirectoryName(SourceFile())!, "dialog-measure.js");
            if (script && File.Exists(ruler) && await Eval("!!document.querySelector('dialog.sheet[open]')") == "true")
                r.Dialog.AddRange(JsonNode.Parse(await Eval("JSON.stringify(" + File.ReadAllText(ruler).Replace("\r", "").TrimEnd().TrimEnd(';') + ")"))!.AsArray()
                    .Where(f => (string)f!["kind"]! == "cut" || ((string)f["kind"]! is "gap" or "field" && (double)f["px"]! < 6)).Select(f => (string)f!["text"]!));
            // the picture shows the whole page: the window grows to its height first, so what is fixed to the window (the bar, the pill) stands at the end;
            // a README picture shows the window as a person sees it
            if ((pictures.Count == 0 || fullPage) && takePicture)
            {
                await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = view.Width, ["height"] = Math.Clamp((int)m["height"]!, view.Height, pictures.Count > 0 ? 8000 : 6000), ["deviceScaleFactor"] = pictures.Count > 0 ? view.Scale : 1, ["mobile"] = false });
                await Drawn();
            }
            // a picture whose name ends with "select" ticks the first two rows (the top bar turns into the selection bar); "morehead" and "morepage" open the "⋮" of the head and of the page's own head (decision of 2026-12-14)
            if (pictures.Count > 0 && page.EndsWith("select")) { await Eval("for (const b of [...document.querySelectorAll('input[type=checkbox]:not([data-all])')].slice(0, 2)) { b.checked = true; b.dispatchEvent(new Event('change', { bubbles: true })); }"); await Task.Delay(400); }
            if (pictures.Count > 0 && page.EndsWith("morehead")) { await Eval("document.getElementById('page-more-head')?.showPopover() ?? document.getElementById('head-more')?.showPopover()"); await Task.Delay(400); }
            if (pictures.Count > 0 && page.EndsWith("morepage")) { await Eval("document.getElementById('page-more-page')?.showPopover()"); await Task.Delay(400); }
            // "splitopen" opens the first split button's menu; "scrolled" scrolls the page 700 px (the sticky head of a table over its rows)
            if (pictures.Count > 0 && page.EndsWith("splitopen")) { await Eval("document.querySelector('details.split-wrap')?.setAttribute('open', '')"); await Task.Delay(400); }
            if (pictures.Count > 0 && page.EndsWith("scrolled")) { await Eval("window.scrollTo(0, 700)"); await Task.Delay(500); }
            if (pictures.Count > 0 && page.EndsWith("menu")) { await Eval("document.getElementById('person-menu')?.showPopover()"); await Task.Delay(400); }
            if (takePicture)
            {
                // a bar that grows (.mfill, 1.3 s with its delay) or a page that rises is drawn whole only when its animations are over: the picture waits for them (4 s at most; an endless spinner does not count)
                for (var i = 0; i < 40 && await Eval("document.getAnimations().some((a) => a.timeline === document.timeline && a.playState === 'running' && a.effect?.getTiming().iterations !== Infinity)") == "true"; i++) await Task.Delay(100);
                // optimizeForSpeed: a quicker PNG coder, a somewhat larger file (a check's pictures are looked at once; README pictures keep the small file)
                var shot = await cdp.Send("Page.captureScreenshot", new JsonObject { ["format"] = "png", ["optimizeForSpeed"] = pictures.Count == 0 });
                File.WriteAllBytes(picture, Convert.FromBase64String((string)shot!["data"]!));
            }
        }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or JsonException or WebSocketException)
        {
            current = null;
            r.Failed = true;
            r.Note = Short(e.Message.Split('\n')[0]);
        }
    }


    // ---- the style dump (WALK_STYLES, tools/style-diff.sh): the computed style of every element of the catalogue, the door and the desktop ----

    // Returns null, or what went wrong with the walk itself. The cases need an account (the catalogue and the desk are for a session), so the walk has three parts: the door before the account
    // (the setup), the signed-in cases, the door again after signing out.
    async Task<string?> StyleWalkAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        if (new Uri(address).Host is not ("localhost" or "127.0.0.1" or "[::1]")) return "The test account is only made on this machine (localhost).";
        if (setupCode is null) return "The style dump needs the setup code of a fresh instance.";
        // what varies between two runs and is not a change of style is made equal here, and only here: the browser's clock is fixed (the clock of the taskbar and every "today" written by script),
        // and motion is reduced (prefers-reduced-motion) and awaited, so no animation is caught half way. The server's own clock is not touched; nothing in the cases depends on it between two runs minutes apart.
        await cdp.Send("Page.addScriptToEvaluateOnNewDocument", new JsonObject
        {
            ["source"] = "(() => { const T = Date.UTC(2026, 0, 5, 10, 30, 0), R = Date; class D extends R { constructor(...a) { if (a.length) super(...a); else super(T); } static now() { return T; } } window.Date = D; })();",
        });
        (string Size, int W, int H, bool Dark)[] sizes = [("phone", 375, 812, false), ("phone", 375, 812, true), ("wide", 1440, 900, false), ("wide", 1440, 900, true)];
        var who = "walker";
        var pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

        // one case at all four sizes: the prepare step brings the page to the state to be written (false: the case does not exist at this size)
        async Task Cases(List<(string Name, Func<bool, Task<bool>> Prepare)> cases)
        {
            foreach (var (size, w, h, dark) in sizes)
            {
                await cdp.Send("Emulation.setScriptExecutionDisabled", new JsonObject { ["value"] = false });
                scriptOn = true;
                await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = w, ["height"] = h, ["deviceScaleFactor"] = 1, ["mobile"] = false });
                await cdp.Send("Emulation.setEmulatedMedia", new JsonObject { ["features"] = new JsonArray(
                    new JsonObject { ["name"] = "prefers-color-scheme", ["value"] = dark ? "dark" : "light" },
                    new JsonObject { ["name"] = "prefers-reduced-motion", ["value"] = "reduce" }) });
                foreach (var (name, prepare) in cases)
                {
                    // WALK_ONLY=<text>: only the cases whose name holds it (to look at one case again and again)
                    if (Environment.GetEnvironmentVariable("WALK_ONLY") is { Length: > 0 } only && !name.Contains(only, StringComparison.Ordinal)) continue;
                    var began = Stopwatch.GetTimestamp();
                    if (!await prepare(size == "phone")) continue;
                    var prepared = Stopwatch.GetElapsedTime(began);
                    await StyleDump(Path.Combine(folder, $"{name}-{size}-{(dark ? "dark" : "light")}.txt"));
                    Console.WriteLine($"style: {name} {size} {(dark ? "dark" : "light")} (page {prepared.TotalMilliseconds:0} ms, dump {Stopwatch.GetElapsedTime(began).TotalMilliseconds - prepared.TotalMilliseconds:0} ms)");
                }
            }
        }
        Func<bool, Task<bool>> Page(string path) => async _ => { await Open(address + path); return true; };
        // the first visible one of an element that the wide desk and the phone's launcher both have
        async Task ClickVisible(string selector)
        {
            var at = await Eval($"[...document.querySelectorAll({JsonSerializer.Serialize(selector)})].findIndex((e) => {{ const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0; }})");
            if (at == "-1") throw new InvalidOperationException($"'{selector}' is not visible");
            await Click(selector, int.Parse(at));
        }
        async Task Settled()
        {
            for (var i = 0; i < 30 && await Eval("document.getAnimations().some((a) => a.timeline === document.timeline && a.playState === 'running' && a.effect?.getTiming().iterations !== Infinity)") == "true"; i++) await Task.Delay(100);
            await Drawn();
        }

        // part 1, signed out: the first setup (the code, Welcome, Account), as a person meets it
        async Task<bool> SetupTo(int step)
        {
            await Open(address + "/setup");
            if (step == 0) return true;
            await Fill(("code", setupCode));
            await Navigate("document.querySelector('main form button[type=submit]').click()");
            if (step == 1) return true;
            await Navigate("document.querySelector('main form button[type=submit]').click()");
            await Eval("document.querySelector('input[name=way][value=password]')?.click()");
            return true;
        }
        await Open(address + "/setup");
        if (await Eval("location.pathname") != "/setup") return "The instance is already set up: the style dump needs a fresh one.";
        await Cases([("door-setup-code", _ => SetupTo(0)), ("door-setup-welcome", _ => SetupTo(1)), ("door-setup-account", _ => SetupTo(2))]);

        // the account, through the door's own forms (as the normal walk does), no second factor
        await SetupTo(2);
        await Fill(("user", who), ("password", pass));
        await Navigate("document.querySelector('main form button[type=submit]').click()");
        if (await Eval("!!document.querySelector('.vals a[href^=\"/account/authenticator\"]')") != "true") return "The account was not made (" + Short(await Eval("document.body.innerText")) + ")";
        await Navigate("document.querySelector('.vals a:not([href^=\"/account/authenticator\"])').click()");
        if (await Eval("!!document.querySelector('.shell')") != "true") { await Open(address + startPath); if (await Eval("!!document.querySelector('.shell')") != "true") return "The setup did not sign the test account in."; }

        // part 2, signed in: the catalogue (its own pages, found by its links) and the desktop
        await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = 1440, ["height"] = 900, ["deviceScaleFactor"] = 1, ["mobile"] = false });
        var seen = new List<string> { "/base/catalog" };
        for (var i = 0; i < seen.Count && i < 400; i++)
        {
            await Open(address + seen[i]);
            var links = JsonNode.Parse(await Eval("JSON.stringify([...document.querySelectorAll('a[href]')].map((a) => { const u = new URL(a.href, location.href); return u.origin === location.origin ? u.pathname + u.search : ''; }).filter((p) => (p === '/base/catalog' || p.startsWith('/base/catalog?')) ))"))!.AsArray();
            foreach (var l in links.Select(n => (string)n!).Where(l => (l.StartsWith("/base/catalog?only=", StringComparison.Ordinal) || l.StartsWith("/base/catalog?group=", StringComparison.Ordinal)) && !l.Contains('&') && !seen.Contains(l))) seen.Add(l);
        }
        var cases = seen.Select(p => ((string Name, Func<bool, Task<bool>> Prepare))(p == "/base/catalog" ? "catalog" : p.StartsWith("/base/catalog?group=", StringComparison.Ordinal) ? "catalog-group-" + new string(p["/base/catalog?group=".Length..].Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_').ToArray()) : "catalog-" + new string(p["/base/catalog?only=".Length..].Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_').ToArray()), Page(p))).ToList();
        cases.Add(("calendar-page", Page("/base/catalog/calendar")));               // a whole page: the date row, the side menu, a phone's bar
        cases.Add(("calendar-page-month", Page("/base/catalog/calendar?view=month")));
        const string desk = "/base/catalog/desk";
        async Task<bool> DeskOpen()
        {
            await Open(address + desk);
            if (!await Until("customElements.get('b-desk') !== undefined && document.querySelectorAll('.d-work > .d-win').length >= 2")) throw new InvalidOperationException("the desk shows no windows");
            await Task.Delay(300);
            await Settled();
            return true;
        }
        cases.Add(("desk-windows", async _ => await DeskOpen()));          // wide: two overlapping windows and the dock; phone: the launcher's home screen
        cases.Add(("desk-start", async phone =>
        {
            await DeskOpen();
            await ClickVisible(phone ? ".l-pill" : ".d-dock .d-start-btn");              // wide: the start menu (the app grid); phone: the drawer of all apps
            if (!await Until(phone ? "document.getElementById('l-drawer')?.matches(':popover-open')" : "document.getElementById('d-start')?.matches(':popover-open')")) throw new InvalidOperationException("the start menu did not open");
            await Settled();
            return true;
        }));
        cases.Add(("desk-person-menu", async _ =>
        {
            await DeskOpen();
            await ClickVisible(".d-person");
            if (!await Until("document.getElementById('person-menu')?.matches(':popover-open')")) throw new InvalidOperationException("the person menu did not open");
            await Settled();
            return true;
        }));
        cases.Add(("desk-overview", async phone =>
        {
            if (!phone) return false;                                  // the overview of open apps is the phone's
            await DeskOpen();
            await Click(".launcher .l-fav a[data-frame]", 0);
            await Until("document.querySelector('b-desk').classList.contains('sw-app')");
            await Click("[data-switch='home']");
            await Click("button[popovertarget='l-recents']");
            if (!await Until("document.querySelector('b-desk').classList.contains('sw-cards')")) throw new InvalidOperationException("the overview did not open");
            await Settled();
            return true;
        }));
        await Cases(cases);

        // part 3, signed out again: the sign-in and an address nobody answers
        await SetView(375, 900, false);                              // the sign-out stands in the profile popover (decision 877)
        await Open(address + "/settings");
        await Navigate("document.querySelector('#prof-pop form[action=\"/sign-out\"] button').click()");
        await Cases([("door-sign-in", Page("/sign-in")), ("door-unknown-address", Page("/this-address-is-not-a-page"))]);
        return null;
    }

    // writes the style of the page as it stands: one line per element in document order ("path", then property=value separated by tabs), then its ::before and ::after that have content
    async Task StyleDump(string file)
    {
        await Eval("document.fonts.ready.then(() => true)");
        for (var i = 0; i < 30 && await Eval("document.getAnimations().some((a) => a.timeline === document.timeline && a.playState === 'running' && a.effect?.getTiming().iterations !== Infinity)") == "true"; i++) await Task.Delay(100);
        await Drawn();
        var count = int.Parse(await Eval(StyleDumpScript));
        using var w = new StreamWriter(file, false, new UTF8Encoding(false)) { NewLine = "\n" };
        for (var at = 0; at < count; at += 500) w.WriteLine(await Eval($"window.__styleLines.slice({at}, {at + 500}).join('\\n')"));
        await Eval("delete window.__styleLines; 0");
    }


    // ---- the pages of an app of 1.0 ----

    // The whole walk of server pages. Returns null, or what went wrong with the walk itself (not a fault of a page).
    async Task<string?> WalkPagesAsync()
    {
        var localhost = new Uri(address).Host is "localhost" or "127.0.0.1" or "[::1]";
        var scripts = new[] { true, false };

        // the door before there is an account: the first setup, on an instance that has none (AUTH-09)
        await Open(address + startPath);
        var recovery = new List<string>();
        string? secretOfAccount = null, who = null, pass = null;
        if (await Eval("location.pathname") == "/setup")
        {
            if (!localhost) return "The test account is only made on this machine (localhost).";
            if (setupCode is null) return "The instance has no account and the walkthrough was given no setup code.";
            if (pictures.Count == 0) await WalkAsync("setup", "/setup");
            who = "walker";
            pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
            walkPass = pass;
            // the wizard of decision 802: the setup code, step 1 Welcome (the defaults stay), step 2 Account (the Password card, one name, one password), then the offer of a second factor ("Later")
            await Behave("the setup without script: the wizard goes on from the code to the Password card, whose field is the plain password field", expect => DoorNoScript(expect, "/setup", async () => await SetupToAccountAsync(setupCode, password: true)));
            await Open(address + "/setup");
            await DoorPicture("setup-0-code", "main form", "f-code", "123456");
            await Fill(("code", setupCode));
            await Navigate("document.querySelector('main form button[type=submit]').click()");
            if (await Eval("!!document.querySelector('[name=step][value=welcome]')") != "true") return "The setup code was refused or step 1 has no form (" + Short(await Eval("document.body.innerText")) + ")";
            await DoorPicture("setup-1-welcome", "main form");
            await Navigate("document.querySelector('main form button[type=submit]').click()");
            if (await Eval("!!document.querySelector('[name=step][value=account]')") != "true") return "Step 1 did not lead to the account step (" + Short(await Eval("document.body.innerText")) + ")";
            await Eval("document.querySelector('input[name=way][value=password]')?.click()");
            await Behave("the setup, step 2: the password has an eye that shows it and hides it again", expect => DoorFields(expect, "the setup, step 2", password: true, code: false, codes: false));
            await DoorPicture("setup-2-account", "main form", "f-password", "correct horse battery");
            await Fill(("user", who), ("password", pass));
            await Navigate("document.querySelector('main form button[type=submit]').click()");
            if (await Eval("!!document.querySelector('code.secret')") == "true") return "The app requires the second factor at the setup: this walk has no step for it.";
            if (await Eval("!!document.querySelector('.vals a[href^=\"/account/authenticator\"]')") != "true") return "The account was not made: step 2 shows no offer of a second factor (" + Short(await Eval("document.body.innerText")) + ")";
            await DoorPicture("setup-3-created", ".vals");
            await Navigate("document.querySelector('.vals a:not([href^=\"/account/authenticator\"])').click()");
            if (!await Shell()) return "The setup did not sign the test account in.";
            // a second factor through the account's own authenticator page (the key as the old setup showed it): the sign-in then asks for a code, and the recovery codes are the way in
            await Open(address + "/account/authenticator");
            await Fill(("current", pass));
            await Eval("document.querySelector('[name=current]').form.requestSubmit()");
            await Until("document.querySelector('code.secret') !== null");
            secretOfAccount = (await Eval("(document.querySelector('code.secret') || { textContent: '' }).textContent")).Replace(" ", "").Trim();
            if (secretOfAccount.Length == 0) return "The account's authenticator page showed no key (" + Short(await Eval("document.body.innerText")) + ")";
            await Fill(("code", Totp.Hotp(Base32.Decode(secretOfAccount), TimeProvider.System.GetUtcNow().ToUnixTimeSeconds() / Totp.StepSeconds)));
            await Eval("document.querySelector('[name=code]').form.requestSubmit()");
            await Until("document.querySelector('.codes span') !== null");
            recovery.AddRange(JsonNode.Parse(await Eval("JSON.stringify([...document.querySelectorAll('.codes span')].map((e) => e.textContent.trim()))"))!.AsArray().Select(n => (string)n!));
            if (!await AfterSetup()) return "The step after the setup failed (WALK_AFTER_SETUP).";

            // the door with an account: sign out through the form in the profile popover (decisions 423 and 877), walk it, and sign in again through its two forms (decision 417): name and password, then a recovery code (the second factor was set on the account page above)
            await SetView(375, 900, false);
            await Open(address + "/settings");
            await Navigate("document.querySelector('#prof-pop form[action=\"/sign-out\"] button').click()");
            if (pictures.Count == 0 && recovery.Count > 0) await WalkAsync("sign-in", "/sign-in");
            await Open(address + "/sign-in");
            await Behave("the sign-in, step 1: the password has an eye and there is no code input", expect => DoorFields(expect, "the sign-in", password: true, code: false, codes: false));
            await Behave("the sign-in without script: the password field is the plain password field", expect => DoorNoScript(expect, "/sign-in"));
            if (recovery.Count == 0) return "The account page showed no recovery codes to sign in with.";
            await Open(address + "/sign-in");
            await Fill(("user", who), ("password", pass));
            await Navigate("document.querySelector('main form button[type=submit]').click()");
            // step 2: the pending step's cookie is in the browser now
            if (pictures.Count == 0) { await WalkAsync("sign-in-code", "/sign-in/code"); await WalkAsync("sign-in-recovery", "/sign-in/code?recovery=1"); }
            await Open(address + "/sign-in/code");
            await DoorPicture("sign-in-code", "#f-code", "f-code", "482913");
            await Behave("the sign-in, step 2: the code is one input that is big and in the middle and there is no password", expect => DoorFields(expect, "the second step", password: false, code: true, codes: false));
            await Open(address + "/sign-in/code?recovery=1");
            await Behave("the sign-in with a recovery code: a plain text field and no password", expect => DoorFields(expect, "the second step with a recovery code", password: false, code: false, codes: false));
            await Open(address + "/sign-in/code?recovery=1");
            await Fill(("code", recovery[0]));
            await Navigate("document.querySelector('main form button[type=submit]').click()");
            if (!await Shell()) return "The sign-in with a recovery code did not work.";
        }
        else
        {
            await Open(address + startPath);
            if (!await Shell()) return "Nobody is signed in and the instance is already set up: the pages cannot be walked.";
        }

        if (pictures.Count > 0)
        {
            // the README is in English (DOC-01): the person's language is a setting, posted as the menu's own form posts it
            await Eval("fetch('/preferences', { method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'X-Base': '1' }, body: 'lang=en&next=/' }).then((r) => r.status)");
            // WALK_ACCENT=#rrggbb: the pictures show a person's own colour (--accent-person on the root element, as base.js sets it), to see the look in another colour
            if (Environment.GetEnvironmentVariable("WALK_ACCENT") is { Length: 7 } accentPicture && accentPicture[0] == '#' && accentPicture.Skip(1).All(Uri.IsHexDigit))
                await cdp.Send("Page.addScriptToEvaluateOnNewDocument", new JsonObject { ["source"] = "(function f() { if (document.documentElement) document.documentElement.style.setProperty('--accent-person', '" + accentPicture + "'); else setTimeout(f, 0); })()" });
            foreach (var (name, path) in pictures)
                foreach (var view in views) await Visit(name, await Resolve(path), view);
            return null;
        }

        // the page a person lands on after signing in need not be "/" (an app whose home is elsewhere): the shell is looked for there when the landing page has none
        async Task<bool> Shell()
        {
            if (await Eval("!!document.querySelector('.shell')") == "true") return true;
            await Open(address + startPath);
            return await Eval("!!document.querySelector('.shell')") == "true";
        }

        // every place of the menu, then what the app lists in its pages file
        await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = 1440, ["height"] = 900, ["deviceScaleFactor"] = 1, ["mobile"] = false });
        await Open(address + startPath);
        var pages = JsonNode.Parse(await Eval("JSON.stringify([...new Set([...document.querySelectorAll('a[data-nav]')].map((a) => a.getAttribute('href')))])"))!.AsArray().Select(n => (string)n!).ToList();
        // a line may carry the status the page answers on purpose ("403 /refused": a public refusal page); without the mark a 4xx is a fault
        var expected = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in pageList.Paths)
        {
            var (status, rest) = SplitStatus(await Resolve(line));
            pages.Add(rest);
            if (status != 200) expected[rest] = status;
        }
        foreach (var path in pages.Where(p => p.StartsWith('/')).Distinct()) await WalkAsync(PageName(path), path, expected.GetValueOrDefault(path, 200), measure: !expected.ContainsKey(path));
        // an address nobody answers: the card of the 404, in the look of the others
        await WalkAsync("unknown-address", "/this-address-is-not-a-page", expect: 404, measure: false);
        walkedPages = pages.Where(p => p.StartsWith('/')).Distinct().ToList();
        if (Environment.GetEnvironmentVariable("WALK_ONLY") is not { Length: > 0 } || Environment.GetEnvironmentVariable("WALK_BEHAVE") is { Length: > 0 }) { await BehaveAsync(); await BehaveFieldsAsync(); await BehaveAppTouchAsync(); await BehaveUnderAsync(); await BehaveFilterChipAsync(); await BehaveCalendarFormsAsync(); await BehaveDoorAsync(); await BehaveJobKeyAsync(); await BehaveRowAirAsync(); await BehaveTabsFitAsync(); await BehaveFilterBackAsync(); await BehaveBoardsAsync(); }
        if (!pageList.OwnBehaviours) behaviourNote = "The behaviours of the start app's own pages (rows, the head over a long list, a filter bar) are not run: they belong to the base repository; an app that has such pages says so with @behaviours in scripts/walkthrough-pages.txt.";
        return null;

        // every view of one page, with script and without, and what the server says of it
        async Task WalkAsync(string page, string path, int expect = 200, bool measure = true)
        {
            // WALK_ONLY=<text>: only the pages whose name holds it are walked (to look at one page again and again)
            if (Environment.GetEnvironmentVariable("WALK_ONLY") is { Length: > 0 } only && !page.Contains(only, StringComparison.Ordinal)) return;
            // without script only the light views: what is checked there (text, a title, a way to send each form, the width) is the same in dark,
            // and its pictures were light anyway (decision 536)
            foreach (var script in scripts)
                foreach (var view in views.Where(v => script || !v.Dark && v.Name != "big")) await Visit(page, path, view, script, expect);
            await cdp.Send("Emulation.setScriptExecutionDisabled", new JsonObject { ["value"] = false });
            scriptOn = true;
            if (measure)
            {
                await Measure(page, path, expect);
            }
        }
    }


    // ---- the behaviours that only a browser can show (step 5) ----

    async Task SetView(int width, int height, bool dark = false)
    {
        await cdp.Send("Emulation.setScriptExecutionDisabled", new JsonObject { ["value"] = false });
        scriptOn = true;
        await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = width, ["height"] = height, ["deviceScaleFactor"] = 1, ["mobile"] = false });
        await cdp.Send("Emulation.setEmulatedMedia", new JsonObject { ["features"] = new JsonArray(new JsonObject { ["name"] = "prefers-color-scheme", ["value"] = dark ? "dark" : "light" }) });
    }

    async Task<JsonNode?> Q(string expression) => JsonNode.Parse(await Eval($"JSON.stringify({expression})"));

    async Task<(double X, double Y)> Center(string selector, int index = 0)
    {
        var r = await Q($"(() => {{ const e = document.querySelectorAll({JsonSerializer.Serialize(selector)})[{index}]; if (!e) return null; e.scrollIntoView({{ block: 'center' }}); const b = e.getBoundingClientRect(); return {{ x: b.x + b.width / 2, y: b.y + b.height / 2, w: b.width, h: b.height }}; }})()");
        if (r is null || (double)r["w"]! == 0 || (double)r["h"]! == 0) throw new InvalidOperationException($"'{selector}' [{index}] is not there or has no size");
        return ((double)r["x"]!, (double)r["y"]!);
    }

    // a real click: the mouse moves to the element, presses and releases (so a handler on the row, the button or the box sees what a person's click does)
    async Task Click(string selector, int index = 0, bool navigates = false, string button = "left", int modifiers = 0)
    {
        // a dialog page rises with a spring for 0.6 s: a click measured while it moves lands beside the button (the cause of the eye of 'f-current' that "did not hide again"): wait until nothing animates
        for (var i = 0; i < 40 && await Eval("document.getAnimations().some((a) => a.timeline === document.timeline && a.playState === 'running' && a.effect?.getTiming().iterations !== Infinity)") == "true"; i++) await Task.Delay(100);
        var (x, y) = await Center(selector, index);
        long began = 0;
        if (navigates)
        {
            inflight.Clear();
            loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            began = Stopwatch.GetTimestamp();
            Touch();
        }
        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = type, ["x"] = x, ["y"] = y, ["button"] = type == "mouseMoved" ? "none" : button, ["clickCount"] = type == "mouseMoved" ? 0 : 1, ["modifiers"] = modifiers });
        if (navigates) await Rest(began, 500); else await Task.Delay(150);
    }

    async Task Press(string key)
    {
        var code = key switch { "Tab" => 9, "Enter" => 13, "Escape" => 27, "ArrowDown" => 40, "ArrowUp" => 38, _ => 0 };
        await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "rawKeyDown", ["key"] = key, ["code"] = key, ["windowsVirtualKeyCode"] = code });
        await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyUp", ["key"] = key, ["code"] = key, ["windowsVirtualKeyCode"] = code });
        await Task.Delay(100);
    }

    async Task Type(string text)
    {
        foreach (var ch in text)
        {
            await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyDown", ["key"] = ch.ToString(), ["text"] = ch.ToString(), ["unmodifiedText"] = ch.ToString() });
            await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyUp", ["key"] = ch.ToString() });
        }
        await Task.Delay(100);
    }

    async Task<bool> Until(string condition, int ms = 3000)
    {
        var began = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(began) < TimeSpan.FromMilliseconds(ms))
        {
            if (await Eval($"!!({condition})") == "true") return true;
            await Task.Delay(50);
        }
        return false;
    }

    async Task Shot(string name)
    {
        var shot = await cdp.Send("Page.captureScreenshot", new JsonObject { ["format"] = "png" });
        File.WriteAllBytes(Path.Combine(output, $"behave-{name}.png"), Convert.FromBase64String((string)shot!["data"]!));
    }

    // runs one behaviour: the steps say what they expect with Expect(); the first thing that is not so is the fault. An exception of the protocol or a missing element is a fault too.
    async Task Behave(string name, Func<Action<bool, string>, Task> steps)
    {
        string? fault = null;
        void Expect(bool ok, string what) { if (!ok && fault is null) fault = what; }
        // WALK_BEHAVE=<text>: only the behaviours whose name holds it (with WALK_ONLY set the behaviours do not run at all, unless this is set)
        if (Environment.GetEnvironmentVariable("WALK_BEHAVE") is { Length: > 0 } only && !name.Contains(only, StringComparison.Ordinal)) return;
        try { await steps(Expect); }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or JsonException or WebSocketException) { fault ??= "the step could not be done: " + Short(e.Message.Split('\n')[0]); }
        behaviours.Add((name, fault));
    }

    // scrolled to the end, nothing in the body of a dialog page lies under its foot (a sticky foot takes its own room; a foot of two rows or a stack of four buttons too)
    async Task SheetFootClear(Action<bool, string> expect, string where)
    {
        await Eval("window.scrollTo(0, document.documentElement.scrollHeight)");
        await Task.Delay(300);
        var r = await Q("(() => { const foot = document.querySelector('.sheet.as-page .sheet-foot'), body = document.querySelector('.sheet.as-page .sheet-body'); if (!foot || !body) return null; let low = 0; for (const e of body.querySelectorAll('*')) { const b = e.getBoundingClientRect(); if (b.height > 0 && b.bottom > low) low = b.bottom; } return { low, top: foot.getBoundingClientRect().top, bottom: foot.getBoundingClientRect().bottom, vh: innerHeight }; })()");
        expect(r is not null, $"{where}: there is no dialog page with a body and a foot");
        if (r is null) return;
        expect((double)r["low"]! <= (double)r["top"]! + 0.5, $"{where}: the foot covers the end of the body (the lowest element ends at {(double)r["low"]!:0} px, the foot starts at {(double)r["top"]!:0} px)");
        expect((double)r["bottom"]! <= (double)r["vh"]! + 0.5, $"{where}: the foot reaches below the window");
    }

    // the filters of the start app's list: what the back key brings says what the address says, and on a phone a tap beside the open list keeps the choice
    async Task BehaveFilterBackAsync()
    {
        await BehaveOwn("after the back key the filter fields say what the address says, and on a phone a tap beside the open list keeps the choice, filters look (1440 and 375 px)", async expect =>
        {
            const string Said = "[...document.querySelector('.fb-form select[name=state]').selectedOptions].map((o) => o.value).join()";
            const string Asked = "new URLSearchParams(location.search).getAll('state').join()";
            async Task Tap(double x, double y)
            {
                foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
                    await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = type, ["x"] = x, ["y"] = y, ["button"] = type == "mouseMoved" ? "none" : "left", ["clickCount"] = type == "mouseMoved" ? 0 : 1 });
                await Task.Delay(150);
            }
            await SetView(1440, 900);
            await Open(address + "/");
            await Click(".fb-row b-dropdown:has(select[name=state]) .dd-button");
            await Click(".dd-list .dd-option");
            await Press("Escape");
            expect(await Until("location.search.includes('state=')"), "choosing a state did not filter the list");
            await Navigate("history.back()");
            await Task.Delay(500);
            expect(await Eval(Said) == await Eval(Asked), $"after the back key the field says '{await Eval(Said)}' and the address '{await Eval(Asked)}'");

            await SetView(375, 812);
            await Open(address + "/");
            await Click(".fb-open");
            await Task.Delay(700);      // the sheet rises
            await Click("#filter-sheet b-dropdown:has(select[name=state]) .dd-button");
            await Click(".dd-list .dd-option");
            await Tap(20, 20);
            expect(await Until("location.search.includes('state=')"), "a tap beside the open list lost the choice");
        });
    }

    // tabs on a phone (the catalogue's capsule and tab bar, filled with two, three and nine tabs): tabs that fit share the whole bar and nothing is pale; with more tabs than fit only the side where something is left is soft
    // a page with a board of cards (decision 1073): at every width from the phone to the owner's screen no text covers another, leaves its card or box, lies under a key or is cut unsaid; looked at and arranged, both devices
    async Task BehaveBoardsAsync()
    {
        var measure = File.ReadAllText(Path.Combine(Path.GetDirectoryName(SourceFile())!, "overlap.js"));
        await SetView(1440, 900);
        var boards = new List<string>();
        await OpenCatalogWith(".wb-board");
        if (await Eval("!!document.querySelector('.wb-board')") == "true") boards.Add(await Eval("location.pathname + location.search"));
        foreach (var path in walkedPages)
        {
            await Open(address + path);
            if (await Eval("!!document.querySelector('.wb-board')") == "true" && !boards.Contains(path)) boards.Add(path);
        }
        foreach (var board in boards)
            await Behave($"the board of {board}: no text covers another, leaves its card or lies under a key at any width (MOBILE-02)", async expect =>
            {
                var and = board + (board.Contains('?') ? "&" : "?") + "edit=1";
                foreach (var width in new[] { 375, 600, 760, 900, 1040, 1180, 1300, 1440, 2560 })
                {
                    await SetView(width, width == 375 ? 812 : width == 2560 ? 1440 : 900);
                    foreach (var path in new[] { board, and, and + "&device=phone" })
                    {
                        await Open(address + path);
                        var found = JsonNode.Parse(await Eval("JSON.stringify(" + measure + ")"))!.AsArray();
                        // a page of the catalogue shows many other parts: of it only the cards count
                        var lines = found.Select(x => (string)x!).Where(x => !path.StartsWith("/base/catalog", StringComparison.Ordinal) || x.StartsWith("card ", StringComparison.Ordinal)).ToList();
                        expect(lines.Count == 0, $"at {width} px, {path}: {string.Join("; ", lines.Take(4))} ({lines.Count} found)");
                    }
                }
            });
    }

    static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    async Task BehaveTabsFitAsync()
    {
        await BehaveOwn("tabs that fit fill their bar with no soft edge, and only a side with something left is soft, tabs look (375 and 390 px)", async expect =>
        {
            const string Fill = """
                window.__tabs = async (kind, n) => {
                  window.__first ??= {}; const bar = document.getElementById('probe') ?? document.querySelector(`.${kind}.swipe`); const first = window.__first[kind] ??= bar.cloneNode(true);
                  const next = first.cloneNode(false), items = first.querySelectorAll(`.${kind}-item`); next.id = 'probe';
                  for (let i = 0; i < n; i++) { const item = items[i % items.length].cloneNode(true); item.removeAttribute('aria-current'); if (i === 0) item.setAttribute('aria-current', 'page'); (item.querySelector('span') ?? item).textContent = 'Bereich ' + i; next.append(item); }
                  next.append(document.createElement('b-swipe')); bar.replaceWith(next); await new Promise((r) => setTimeout(r, 400));
                  const state = () => { const s = getComputedStyle(next), last = next.querySelector(`.${kind}-item:last-of-type`).getBoundingClientRect(); return { left: parseFloat(s.getPropertyValue('--fade-l')), right: parseFloat(s.getPropertyValue('--fade-r')), gap: Math.round(next.getBoundingClientRect().right - last.right), over: next.scrollWidth - next.clientWidth }; };
                  const rest = state(); next.scrollLeft = next.scrollWidth; await new Promise((r) => setTimeout(r, 200)); const end = state();
                  return JSON.stringify({ rest, end });
                };
                """;
            foreach (var width in new[] { 375, 390 })
                foreach (var kind in new[] { "tabbar", "capsule" })
                {
                    await SetView(width, 812);
                    foreach (var n in new[] { 2, 3, 9 })
                    {
                        await Open(address + "/base/catalog?only=capsule-and-tabs");
                        await Eval(Fill);
                        var r = JsonNode.Parse(await Eval($"__tabs('{kind}', {n})"))!;
                        var rest = r["rest"]!; var end = r["end"]!;
                        if (n < 9)
                            expect((double)rest["left"]! == 0 && (double)rest["right"]! == 0 && (int)rest["gap"]! <= 6, $"{kind} with {n} tabs at {width}: they do not fill the bar or an edge is pale: {rest.ToJsonString()}");
                        else
                        {
                            expect((int)rest["over"]! > 0 && (double)rest["left"]! == 0 && (double)rest["right"]! > 0, $"{kind} with {n} tabs at {width}: at the start only the right side is soft: {rest.ToJsonString()}");
                            expect((double)end["left"]! > 0 && (double)end["right"]! == 0, $"{kind} with {n} tabs at {width}: at the end only the left side is soft: {end.ToJsonString()}");
                        }
                    }
                }
        });
    }

    // the air inside a chosen or hovered row (decision 1011): on the catalogue's samples of lists, at phone and wide width, each row is hovered and chosen, and what stands in its painted box keeps
    // at least 6 px to the left and the right edge; a row that cannot be pressed does not change under the pointer. One row per kind and sample.
    async Task BehaveRowAirAsync()
    {
        await BehaveOwn("a row's background keeps air around what stands in it, and a row that cannot be pressed does not answer the pointer, rows look (375 and 1440 px)", async expect =>
        {
            const string Air = """
            window.__air = (() => {
              const ROWS = '.row, .menu-item, .dd-option, .nav-item, .side > a, .area-item, .tabbar-item, .capsule-item, .crow, .cp-row, .check.pick, .choice, tr.t-row, .day-row, .pm-row, .cr, .mr, .mo, .ff, .fl-row, .ftile, .tl, .frame-tab, .pr-open, .doc-rr, .wrow, .wch, .d-ml, .d-sf, .cl-row, .cl-h, .np-card, .filter-nav-item, li > a, li > button, li > label';
              const paint = (c) => !c || c === 'transparent' || /[\/,]\s*0\)$/.test(c) ? 0 : 1;
              const fills = (el) => (el.tagName === 'TR' ? [el, ...el.cells] : [el]).map((e) => { const s = getComputedStyle(e); return (paint(s.backgroundColor) ? s.backgroundColor : '') + (s.backgroundImage.includes('gradient') ? 'g' : ''); }).join('');
              const seen = (e) => { for (let n = e; n; n = n.parentElement) { const s = getComputedStyle(n); if (s.display === 'none' || s.opacity === '0' || s.clipPath.startsWith('inset(50%')) return false; } return getComputedStyle(e).visibility === 'visible'; };
              // what a person sees in the row: words, signs, fields (a check box as large as it is drawn, not as large as its touch target); no menu that lies over it
              function content(row) {
                const boxes = [], range = document.createRange();
                const add = (r, from, cut = 0) => { if (r.width <= 1 || r.height <= 1) return;
                  let left = r.left + cut, right = r.right - cut;
                  for (let n = from; n && n !== row; n = n.parentElement) if (getComputedStyle(n).overflowX !== 'visible') { const b = n.getBoundingClientRect(); left = Math.max(left, b.left); right = Math.min(right, b.right); }
                  if (right > left) boxes.push({ left, right }); };
                const walk = (node) => { for (const c of node.childNodes) {
                  if (c.nodeType === 3) { if (c.textContent.trim() && seen(node)) { range.selectNodeContents(c); for (const r of range.getClientRects()) add(r, node); } }
                  else if (c.nodeType === 1 && !c.matches('.menu, .dd-list, .dd-panel, [popover]')) {
                    if (/^(svg|img|input|select)$/i.test(c.tagName)) { if (seen(c)) add(c.getBoundingClientRect(), node, c.tagName === 'INPUT' ? Math.max(0, parseFloat(getComputedStyle(c, '::before').left) || 0) : 0); }
                    else walk(c); } } };
                walk(row);
                return boxes;
              }
              function box(el) { if (el.tagName === 'TR' && getComputedStyle(el).display === 'table-row') { const c = [...el.cells].filter((x) => x.getBoundingClientRect().width > 0); return { left: c[0].getBoundingClientRect().left, right: c[c.length - 1].getBoundingClientRect().right }; } return el.getBoundingClientRect(); }
              const sig = (el) => { const n = (e) => e ? e.tagName.toLowerCase() + [...e.classList].filter((c) => !/^(on|selected|sel|active|opened|off|cat-\d)$/.test(c)).map((c) => '.' + c).join('') : ''; return n(el.parentElement?.closest('[class]')) + ' > ' + n(el); };
              const pressable = (el) => el.matches('a, button, label, summary, .link, [tabindex], :has(.ur-name)') || (el.tagName === 'TR' && el.matches('.clickable, .selecting *, :has(td.c-title a[href], .t-fold-in, .t-under-btn)'));
              const at = (i) => document.querySelector(`[data-air="${i}"]`);
              function list() { const taken = new Set(), out = [];
                document.querySelectorAll('.menu[hidden], .dd-list[hidden]').forEach((m) => m.hidden = false);
                for (const el of document.querySelectorAll(ROWS)) { const r = el.getBoundingClientRect(); if (r.width < 90 || r.height < 20 || !seen(el) || !el.textContent.trim()) continue; const s = sig(el); if (taken.has(s)) continue; taken.add(s); el.dataset.air = out.length; out.push({ i: out.length, sig: s, plain: (el.matches('.row, tr.t-row')) && !pressable(el) }); }
                return out; }
              function measure(i) { const el = at(i); el.getAnimations({ subtree: true }).forEach((a) => { try { a.finish(); } catch {} }); if (!fills(el)) return null; const c = content(el); if (!c.length) return null; const b = box(el); return [Math.round(Math.min(...c.map((x) => x.left)) - b.left), Math.round(b.right - Math.max(...c.map((x) => x.right)))]; }
              function fill(i) { const el = at(i); el.getAnimations({ subtree: true }).forEach((a) => { try { a.finish(); } catch {} }); return fills(el); }
              // as if it were the chosen one: marked and ticked, measured, put back
              function chosen(i) { const el = at(i), tick = el.querySelector('input[type=checkbox], input[type=radio]'), was = tick?.checked, before = ['aria-selected', 'aria-current'].map((n) => [n, el.getAttribute(n)]);
                if (tick) tick.checked = true; el.setAttribute('aria-selected', 'true'); el.setAttribute('aria-current', el.matches('a') ? 'page' : 'true');
                const m = measure(i); if (tick) tick.checked = was; for (const [n, v] of before) v === null ? el.removeAttribute(n) : el.setAttribute(n, v); return m; }
              return { list, measure, fill, chosen };
            })();
            """;
            string[] samples = ["list-and-entry-side-by-side", "actions-that-fit-their-card--and-the-keys-at-a-row-s-end", "list-of-settings-areas", "profile", "side-menu", "explorer-table", "table-with-details-under-the-row", "table-with-groups", "file-lines", "country-list", "check-list-with-colours-and-sparks", "single-choice-list", "continue-reading", "update-list", "session-files", "cards-of-an-overview", "open-pages-as-tabs", "search-results-and-sources", "dropdown-with-search", "menu-with-the-person-s-own-entries"];
            await cdp.Send("DOM.enable", new JsonObject());
            await cdp.Send("CSS.enable", new JsonObject());
            var faults = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var seen = 0;
            foreach (var width in new[] { 375, 1440 })
                foreach (var sample in samples)
                {
                    await SetView(width, width < 600 ? 812 : 900);
                    await Open(address + "/base/catalog?only=" + sample);
                    await Eval(Air);
                    foreach (var row in (await Q("__air.list()"))!.AsArray())
                    {
                        var i = (int)row!["i"]!;
                        // a sample that draws itself again drops the node between the two calls: that row is asked once more, then left out
                        for (var again = 0; again < 2; again++)
                            try
                            {
                                var root = (await cdp.Send("DOM.getDocument", new JsonObject { ["depth"] = 1 }))!["root"]!["nodeId"]!.GetValue<int>();
                                var node = (await cdp.Send("DOM.querySelector", new JsonObject { ["nodeId"] = root, ["selector"] = $"[data-air=\"{i}\"]" }))!["nodeId"]!.GetValue<int>();
                                var rest = await Eval($"__air.fill({i})");
                                await cdp.Send("CSS.forcePseudoState", new JsonObject { ["nodeId"] = node, ["forcedPseudoClasses"] = new JsonArray("hover") });
                                var hovered = await Q($"__air.measure({i})");
                                var under = await Eval($"__air.fill({i})");
                                await cdp.Send("CSS.forcePseudoState", new JsonObject { ["nodeId"] = node, ["forcedPseudoClasses"] = new JsonArray() });
                                foreach (var (state, sides) in new[] { ("hovered", hovered), ("chosen", await Q($"__air.chosen({i})")) })
                                    if (sides is JsonArray two && Math.Min((int)two[0]!, (int)two[1]!) < 6) faults[$"{row["sig"]} {state}"] = $"{two[0]}/{two[1]} px in {sample} at {width}";
                                if ((bool)row["plain"]! && rest != under) faults[$"{row["sig"]}"] = $"cannot be pressed and changes under the pointer, in {sample} at {width}";
                                seen++;
                                break;
                            }
                            catch (Exception e) when (e.Message.Contains("find node", StringComparison.Ordinal)) { }
                    }
                }
            await cdp.Send("CSS.disable", new JsonObject());
            expect(seen > 100, $"only {seen} rows were looked at: the samples have changed");
            expect(faults.Count == 0, string.Join("; ", faults.Select(f => $"{f.Key}: {f.Value}")));
        });
    }

    // the key of a job (decision 995) on the catalogue's live sample (/base/catalog/jobs: made-up jobs that really run) and on its picture page of the states
    async Task BehaveJobKeyAsync()
    {
        const string Page = "/base/catalog/jobs";
        const string Watch = "window.__es = []; window.__f = []; (() => { const E = window.EventSource; if (E) window.EventSource = class extends E { constructor(u, o) { super(u, o); __es.push(String(u)); } }; const f = window.fetch; window.fetch = (u, o) => { const rec = { u: String(u), t: performance.now(), end: 0 }; __f.push(rec); return f(u, o).finally(() => { rec.end = performance.now(); }); }; })();";
        const string Places = "JSON.stringify([...document.querySelectorAll('b-jobkey, b-jobkey .jk-key, .as-app, b-region, [data-swap=job-count]')].map((e) => { const b = e.getBoundingClientRect(); return [Math.round(b.x + scrollX), Math.round(b.y + scrollY), Math.round(b.width), Math.round(b.height)].join(' '); }))";
        static string Key(string job) => $"document.querySelector('#cat-job-{job}')";
        static string State(string job) => Key(job) + "?.dataset.state";
        Task<string> Press(string job) => Eval($"(() => {{ const k = {Key(job)}, b = k.querySelector('.jk-key'); b.focus(); b.click(); return k.dataset.state; }})()");
        async Task Fresh(int width)
        {
            await SetView(width, 900);
            await Open(address + Page);
            await Eval("fetch(location.pathname, { method: 'POST', body: new URLSearchParams(new FormData(document.querySelector('input[value=reset]').form)) }).then(() => true)");
            await Task.Delay(1000);     // a job that ran ends its ticker
            await Open(address + Page);
        }
        var watch = await cdp.Send("Page.addScriptToEvaluateOnNewDocument", new JsonObject { ["source"] = Watch });
        try
        {
            await Behave("job key: a press says starting at once, then the percent, then done with its link, with no navigation and nothing moving (375 and 1440)", async expect =>
            {
                foreach (var width in new[] { 375, 1440 })
                {
                    await Fresh(width);
                    await Eval("window.__mark = 1");
                    var before = await Eval(Places);
                    expect(await Press("a") == "starting", $"{width}: the key did not say starting at the press");
                    await Shot($"jobkey-{width}-starting");
                    expect(await Until(Key("a") + ".querySelector('.jk-key').getAttribute('aria-valuenow') > 0", 8000), $"{width}: no percent came");
                    await Shot($"jobkey-{width}-running");
                    var moved = "";
                    for (var i = 0; i < 40 && await Eval(State("a")) != "done"; i++)
                    {
                        if (await Eval(Places) is var now && now != before) moved = now;
                        await Task.Delay(250);
                    }
                    expect(await Eval(State("a")) == "done", $"{width}: the job did not end as done");
                    expect(await Eval($"!!{Key("a")}.querySelector('.jk-link[href]') && getComputedStyle({Key("a")}.querySelector('.jk-link')).visibility === 'visible'") == "true", $"{width}: no link where the key was");
                    expect(await Until("document.querySelector('[data-swap=job-count]').textContent.includes('1')", 5000), $"{width}: the count of the page did not follow");
                    await Shot($"jobkey-{width}-done");
                    var after = await Eval(Places);
                    expect(moved == "" && after == before, $"{width}: something moved: {before} then {(moved == "" ? after : moved)}");
                    expect(await Eval("window.__mark === 1") == "true", $"{width}: the page was loaded again");
                }
            });
            await Behave("job key: a fault takes its own line under the key, covers no other key, and try again starts it anew", async expect =>
            {
                foreach (var width in new[] { 375, 1440 })
                {
                    await Fresh(width);
                    await Eval("window.__mark = 1");
                    await Press("c");
                    expect(await Until(State("c") + " === 'failed'", 8000), $"{width}: the job did not fail");
                    expect(await Eval($"{Key("c")}.querySelector('.jk-say').textContent.length > 0 && {Key("c")}.querySelector('.jk-say').getBoundingClientRect().height > 10") == "true", $"{width}: the sentence of the fault is not seen");
                    expect(await Eval($"(() => {{ const s = {Key("c")}.querySelector('.jk-say').getBoundingClientRect(); return s.left >= 0 && s.right <= innerWidth; }})()") == "true", $"{width}: the sentence of the fault reaches out of the window");
                    // decision 1038: the sentence takes a line of its own, so what follows moves down by it; what must hold is that it lies on no other key
                    var others = await Q($"(() => {{ const s = {Key("c")}.querySelector('.jk-say').getBoundingClientRect(); return [...document.querySelectorAll('b-jobkey .jk-key, .btn')].filter((e) => !{Key("c")}.contains(e)).filter((e) => {{ const b = e.getBoundingClientRect(); return b.width && b.left < s.right && b.right > s.left && b.top < s.bottom && b.bottom > s.top; }}).length; }})()");
                    expect((int)others! == 0, $"{width}: the sentence of the fault covers {others} other keys");
                    await Shot($"jobkey-{width}-failed");
                    await Press("c");
                    expect(await Until(State("c") + " === 'done'", 12000), $"{width}: try again did not end as done: " + await Eval(State("c")));
                    expect(await Eval("window.__mark === 1") == "true", $"{width}: the page was loaded again");
                }
            });
            await Behave("job key: two at once over one connection, one request for one piece of news, and an unknown share shows its ring", async expect =>
            {
                await Fresh(1440);
                await Press("a");
                await Press("b");
                expect(await Until(State("a") + " === 'running' && " + State("b") + " === 'running'", 4000), "the two did not run together");
                await Task.Delay(1200);
                expect(await Eval($"getComputedStyle({Key("b")}.querySelector('.jk-ring')).display !== 'none'") == "true", "no ring for an unknown share");
                await Shot("jobkey-two-at-once");
                expect(await Until(State("a") + " === 'done' && " + State("b") + " === 'done'", 12000), "the two did not both end");
                expect(await Eval("__es.filter((u) => u.includes('catalog-jobs')).length") == "1", "connections: " + await Eval("JSON.stringify(__es)"));
                var asks = (await Q("__f.filter((r) => r.u.includes('/jobs/part')).map((r) => [r.t, r.end])"))!.AsArray();
                expect(asks.Count is > 0 and <= 14, $"{asks.Count} requests for two jobs of 5 s");
                for (var i = 1; i < asks.Count; i++) expect((double)asks[i]![0]! >= (double)asks[i - 1]![1]!, "two requests to the source ran side by side");
            });
            await Behave("job key: a page opened while the job runs shows it at once and goes on", async expect =>
            {
                await Fresh(1440);
                await Press("a");
                expect(await Until(State("a") + " === 'running'", 4000), "the job did not start");
                await Open(address + Page);
                expect(await Eval(State("a")) == "running", "the new page does not show the running job: " + await Eval(State("a")));
                expect(await Until(State("a") + " === 'done'", 9000), "the new page did not follow to the end");
            });
            await Behave("job key: inside a live region written anew every 2 seconds it keeps its node and focus, does not start over and is not asked twice", async expect =>
            {
                await Fresh(1440);
                await Eval($"window.__node = {Key("region")}");
                await Press("region");
                await Eval("window.__seen = []; setInterval(() => { const k = document.querySelector('#cat-job-region'); __seen.push([k.dataset.state, Number(k.querySelector('.jk-key').getAttribute('aria-valuenow') || 0), k === __node, document.activeElement === k.querySelector('.jk-key'), document.querySelector('b-region p').textContent]); }, 100); true");
                expect(await Until(State("region") + " === 'done'", 16000), "the key in the region did not get to done: " + await Eval(State("region")));
                await Task.Delay(400);
                var seen = (await Q("__seen"))!.AsArray();
                expect(seen.All(x => (bool)x![2]!), "the key was replaced by another node");
                expect(seen.Where(x => (string)x![0]! != "done").All(x => (bool)x![3]!), "the focus was lost");
                expect(seen.Select(x => (string)x![4]!).Distinct().Count() >= 3, "the region was not written anew");
                var states = string.Join(' ', seen.Select(x => (string)x![0]!).Aggregate(new List<string>(), (l, s) => { if (l.Count == 0 || l[^1] != s) l.Add(s); return l; }));
                expect(states is "starting running done" or "running done", "the states went " + states);
                var shares = seen.Where(x => (string)x![0]! == "running").Select(x => (int)x![1]!).ToList();
                expect(shares.Zip(shares.Skip(1)).All(p => p.Second >= p.First), "the share went back: " + string.Join(' ', shares.Distinct()));
                var asks = (await Q("__f.filter((r) => r.u.includes('/jobs/region')).map((r) => [r.t, r.end])"))!.AsArray();
                expect(asks.Count <= 8, $"the region was asked {asks.Count} times");
                await Shot("jobkey-region");
            });
            await Behave("job key: after yes in the confirm dialog the dialog closes, the page stays and the key goes on", async expect =>
            {
                foreach (var width in new[] { 375, 1440 })
                {
                    await Fresh(width);
                    await Eval("window.__mark = 1");
                    await Click("#cat-job-ask a.jk-key");
                    expect(await Until("document.querySelector('dialog[open]')", 5000), $"{width}: no dialog opened");
                    await Shot($"jobkey-{width}-ask");
                    await Click("dialog[open] .sheet-foot button");
                    expect(await Until("!document.querySelector('dialog[open]') && ['running', 'done'].includes(" + State("ask") + ")", 6000), $"{width}: the key did not go on: " + await Eval(State("ask")));
                    expect(await Until(State("ask") + " === 'done'", 9000), $"{width}: the job did not end");
                    expect(await Eval("window.__mark === 1") == "true", $"{width}: the page was loaded again");
                }
            });
            await Behave("job key: a source that is away for 20 seconds shows no fault and the key goes on afterwards", async expect =>
            {
                await Fresh(1440);
                await Eval("window.__mark = 1");
                await Press("slow");
                expect(await Until(Key("slow") + ".querySelector('.jk-key').getAttribute('aria-valuenow') > 0", 6000), "the slow job did not run");
                await Eval("fetch(location.pathname, { method: 'POST', body: new URLSearchParams(new FormData(document.querySelector('input[value=gone]').form)) }).then(() => true)");
                await Task.Delay(3000);
                var held = await Eval(Key("slow") + ".querySelector('.jk-key').getAttribute('aria-valuenow')");
                await Task.Delay(12000);
                expect(await Eval(Key("slow") + ".querySelector('.jk-key').getAttribute('aria-valuenow')") == held && await Eval(State("slow")) == "running", "the last state did not stay");
                expect(await Eval($"{Key("slow")}.classList.contains('jk-gone') || {Key("slow")}.querySelector('.jk-say').textContent.length > 0") == "false", "a fault or a word showed within 15 seconds");
                await Shot("jobkey-source-away");
                expect(await Until(State("slow") + " === 'done'", 35000), "the key did not come back: " + await Eval(State("slow")));
                expect(await Eval("window.__mark === 1") == "true", "the page was loaded again");
            });
            await Behave("job key: without script the post leads back and the page shows the job", async expect =>
            {
                await Fresh(1440);
                await cdp.Send("Emulation.setScriptExecutionDisabled", new JsonObject { ["value"] = true });
                try
                {
                    await Open(address + Page);
                    await Click("#cat-job-a .jk-key", navigates: true);
                    expect(await Eval("location.pathname") == Page && await Eval(State("a")) == "running", "the post did not lead back to a running key: " + await Eval("location.pathname") + " " + await Eval(State("a")));
                    await Shot("jobkey-without-script");
                    expect(await Until(State("a") + " === 'done'", 12000), "the page did not refresh to the end");
                }
                finally { await cdp.Send("Emulation.setScriptExecutionDisabled", new JsonObject { ["value"] = false }); }
            });
            await Behave("job key: pictures of every state, 375 and 1440, light and dark", async expect =>
            {
                foreach (var (width, dark) in new[] { (375, false), (375, true), (1440, false), (1440, true) })
                {
                    await SetView(width, 1300, dark);
                    await Open(address + "/base/catalog?only=job-key");
                    expect(await Eval("document.querySelectorAll('b-jobkey').length >= 19") == "true", "the states are not all there");      // the hand-written states; the catalogue adds every form by itself (1134)
                    expect(await Eval("document.documentElement.scrollWidth <= innerWidth") == "true", $"{width}: the page is wider than the window");
                    await Eval("void document.querySelector('b-jobkey').scrollIntoView({ block: 'start' })");
                    await Shot($"jobkey-states-{width}{(dark ? "-dark" : "")}");
                }
                await SetView(1440, 900);
            });
        }
        finally { await cdp.Send("Page.removeScriptToEvaluateOnNewDocument", new JsonObject { ["identifier"] = (string)watch!["identifier"]! }); }
    }

    // an iPhone zooms into a field with text under 16 px: with a finger the words in every field are 16 px, and nothing gets higher or lower by it
    async Task BehaveFieldsAsync()
    {
        await Behave("fields with a finger: the words are at least 16 px, and fields, search bars and keys keep their height (375 px)", async expect =>
        {
            const string Fields = "input:not([type=hidden], [type=checkbox], [type=radio], [type=range], [type=color], [type=file], [type=submit], [type=button]), select, textarea, [contenteditable]:not([contenteditable=false])";
            const string Sizes = "JSON.stringify([...document.querySelectorAll('" + Fields + ", .btn, .dd-button, .bd-button')].filter((e) => e.offsetHeight).map((e) => [(e.name || e.id || e.className || e.tagName).toString().slice(0, 40), e.offsetHeight, e.matches('" + Fields + "') ? parseFloat(getComputedStyle(e).fontSize) : 99]))";
            var asked = 0;
            foreach (var path in new[] { "/", "/items/new", "/settings/appearance", "/settings/installation", "/base/catalog?only=form-with-fields", "/base/catalog?only=toolbar", "/base/catalog?only=category-picker" })
            {
                await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = false });
                await SetView(375, 812);
                await Open(address + path);
                await Task.Delay(400);
                var mouse = JsonNode.Parse(await Eval(Sizes))!.AsArray();
                await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = true, ["maxTouchPoints"] = 5 });
                try
                {
                    await Open(address + path);
                    await Task.Delay(400);
                    expect(await Eval("matchMedia('(pointer: coarse)').matches") == "true", "the browser does not say it has a finger");
                    var finger = JsonNode.Parse(await Eval(Sizes))!.AsArray();
                    await Shot("fields-finger-" + path.Trim('/').Replace('/', '-').Replace("?only=", "-"));
                    expect(mouse.Count == finger.Count, $"{path}: {mouse.Count} fields and keys with a mouse, {finger.Count} with a finger");
                    for (var i = 0; i < Math.Min(mouse.Count, finger.Count); i++)
                    {
                        asked++;
                        expect((double)finger[i]![2]! >= 16, $"{path}: {finger[i]![0]} has text of {finger[i]![2]} px");
                        expect(Math.Abs((double)finger[i]![1]! - (double)mouse[i]![1]!) <= 1, $"{path}: {finger[i]![0]} is {finger[i]![1]} px high, {mouse[i]![1]} with a mouse");
                    }
                }
                finally { await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = false }); }
            }
            expect(asked > 20, $"only {asked} fields and keys were seen");
        });
    }

    // BaseAppOptions.AppTouch (decision 996), only when the app under the walk has it (WALK_APP_ARGS=--app-touch for the start app): a finger's pinch and double tap do not zoom, a paragraph can be selected and a title cannot, scrolling and sorting work
    async Task BehaveAppTouchAsync()
    {
        await SetView(375, 812);
        await Open(address + "/settings");
        if (await Eval("document.documentElement.classList.contains('app-touch')") != "true") return;
        await Behave("app touch: no pinch and no double tap zoom, a paragraph can be selected and a title cannot, and scrolling and sorting work with a finger", async expect =>
        {
            await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = 375, ["height"] = 812, ["deviceScaleFactor"] = 2, ["mobile"] = true });
            await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = true, ["maxTouchPoints"] = 5 });
            try
            {
                await Open(address + "/base/catalog");
                Task Fingers(string type, params (double X, double Y)[] points) => cdp.Send("Input.dispatchTouchEvent", new JsonObject { ["type"] = type, ["touchPoints"] = new JsonArray([.. points.Select((p, i) => (JsonNode)new JsonObject { ["x"] = p.X, ["y"] = p.Y, ["id"] = i })]) });
                async Task<double> Scale() => (double)(await Q("visualViewport.scale"))!;
                // one finger dragging, as a person scrolls (synthesizeScrollGesture moves nothing in headless Chromium)
                async Task Swipe(double x, double y, double dx, double dy)
                {
                    await Fingers("touchStart", (x, y));
                    for (var i = 1; i <= 10; i++) { await Fingers("touchMove", (x + dx * i, y + dy * i)); await Task.Delay(16); }
                    await Fingers("touchEnd"); await Task.Delay(400);
                }
                // headless Chromium has no long press that selects (only a phone's touch selection does): a triple click asks the same question of user-select
                async Task Pick(string mark)
                {
                    var (x, y) = await Center(mark);
                    await Task.Delay(300);
                    await Eval("getSelection().removeAllRanges()");
                    for (var n = 1; n <= 3; n++)
                        foreach (var type in new[] { "mousePressed", "mouseReleased" })
                            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = type, ["x"] = x, ["y"] = y, ["button"] = "left", ["clickCount"] = n });
                    await Task.Delay(200);
                }
                await Fingers("touchStart", (160, 400), (215, 400));
                for (var i = 1; i <= 10; i++) await Fingers("touchMove", (160 - i * 12, 400), (215 + i * 12, 400));
                await Fingers("touchEnd"); await Task.Delay(400);
                expect(await Scale() == 1, $"a pinch zoomed the page to {await Scale()}");
                for (var tap = 0; tap < 2; tap++) { await Fingers("touchStart", (187, 300)); await Fingers("touchEnd"); await Task.Delay(60); }
                await Task.Delay(500);
                expect(await Scale() == 1, $"a double tap zoomed the page to {await Scale()}");
                await Open(address + "/base/catalog");
                await Eval("(() => { const seen = (e) => e.getClientRects().length && !e.closest('a, button, summary, label, nav') && e.textContent.trim().length > 20; document.querySelector('h1')?.setAttribute('data-walk', 'title'); [...document.querySelectorAll('main p')].find((e) => { if (!seen(e)) return false; e.scrollIntoView({ block: 'center' }); const b = e.getBoundingClientRect(); return e.contains(document.elementFromPoint(b.x + b.width / 2, b.y + b.height / 2)); })?.setAttribute('data-walk', 'text'); })()");
                await Pick("[data-walk='title']");
                expect(await Eval("String(getSelection()).trim()") == "", "a title can be selected");
                await Pick("[data-walk='text']");
                expect(await Eval("String(getSelection()).trim().length > 0") == "true", "a paragraph cannot be selected");
                await Open(address + "/base/catalog?only=desktop-shell--dock--window--launcher");
                expect((double)(await Q("document.documentElement.scrollHeight - innerHeight"))! > 200, "the page to scroll is not long enough");
                await Swipe(187, 600, 0, -30);
                await Task.Delay(400);
                expect((double)(await Q("window.scrollY"))! > 100, "the page did not scroll with a finger");
                await Shot("app-touch");
                // a row that goes sideways still goes sideways under a finger
                await Open(address + "/base/catalog?only=filter-chips-with-counts");
                await Eval("(() => { const row = [...document.querySelectorAll('main *')].find((e) => e.scrollWidth > e.clientWidth + 40 && /auto|scroll/.test(getComputedStyle(e).overflowX)); row?.setAttribute('data-walk', 'row'); })()");
                var (rx, ry) = await Center("[data-walk='row']");
                await Task.Delay(300);
                await Swipe(rx, ry, -15, 0);
                await Task.Delay(400);
                expect((double)(await Q("document.querySelector('[data-walk=row]').scrollLeft"))! > 20, "a sideways row did not scroll with a finger");
                // sorting by the grip with a finger
                await Open(address + "/base/catalog?only=sortable-list");
                const string Order = "[...document.querySelectorAll('b-sortable-list .sort-grip, .sortable .sort-grip')].map((g) => g.closest('li, .row, tr')?.textContent.trim().replace(/\\s+/g, ' ')).join('|')";
                var before = await Eval(Order);
                var (gx, gy) = await Center(".sortable .sort-grip");
                await Task.Delay(300);
                // Center scrolls to what it asks for, so the second grip is measured where it stands, without another scroll
                var ty = (double)(await Q("document.querySelectorAll('.sortable .sort-grip')[1].getBoundingClientRect().y + 22"))!;
                await Fingers("touchStart", (gx, gy));
                for (var i = 1; i <= 8; i++) await Fingers("touchMove", (gx, gy + (ty - gy + 20) * i / 8));
                await Fingers("touchEnd"); await Task.Delay(500);
                expect(await Eval(Order) != before, "a finger did not move a row of a sortable list by its grip");
            }
            finally
            {
                await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = false });
                await SetView(1440, 900);
            }
        });
    }

    // an active filter is a chip with an X in the table's bar; on a phone the X takes a finger on 44 px and nothing of the chip lies over it
    async Task BehaveFilterChipAsync()
    {
        await BehaveOwn("a finger taps the X of an active filter chip in a table's bar, on 44 px around it, and the filter is gone (375 px)", async expect =>
        {
            const string X = ".t-explorer .table-bar .list-bar-chip .chip-x";
            await SetView(375, 812);
            await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = true, ["maxTouchPoints"] = 5 });
            try
            {
                await Open(address + "/?state=open");
                var (x, y) = await Center(X);
                await Task.Delay(300);
                (x, y) = await Center(X);
                foreach (var (dx, dy) in new[] { (0, 0), (-21, 0), (21, 0), (0, -21), (0, 21) })
                    expect(await Eval($"!!document.elementFromPoint({x + dx}, {y + dy})?.closest('.chip-x')") == "true", $"{dx}/{dy} px from the middle of the X something else takes the tap");
                await cdp.Send("Input.dispatchTouchEvent", new JsonObject { ["type"] = "touchStart", ["touchPoints"] = new JsonArray(new JsonObject { ["x"] = x, ["y"] = y }) });
                await cdp.Send("Input.dispatchTouchEvent", new JsonObject { ["type"] = "touchEnd", ["touchPoints"] = new JsonArray() });
                expect(await Until("!location.search.includes('state=open') && !document.querySelector('.list-bar-chip')"), "the tap on the X did not take the filter away");
            }
            finally
            {
                await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = false });
                await SetView(1440, 900);
            }
        });
    }

    // details folded open under a row (TablePanel.Under, decision 882), on the catalogue's example: with the pointer and the keys, at phone and wide width, light and dark, with a picture of each state
    async Task BehaveUnderAsync()
    {
        await BehaveOwn("a table row folds its details open under itself: a click and Enter open and close it, one at a time, the speaker does not, a reload keeps it", async expect =>
        {
            const string Rows = "[...document.querySelector('b-table.has-under').querySelectorAll('tbody tr.t-row')]";
            const string State = "(() => { const t = document.querySelector('b-table.has-under'), o = t.querySelector('tr.t-under'), b = t.querySelectorAll('.t-under-btn'); return { n: t.querySelectorAll('tr.t-under').length, open: [...b].filter(x => x.getAttribute('aria-expanded') === 'true').length, controls: !!o && [...b].some(x => x.getAttribute('aria-controls') === o.id), url: new URL(location.href).searchParams.get('panel') || '', own: !!o && o.previousElementSibling.classList.contains('opened') && o.previousElementSibling.dataset.id === new URL(location.href).searchParams.get('panel'), wide: document.documentElement.scrollWidth - innerWidth, cols: [...t.querySelectorAll('thead th')].filter(x => { const c = getComputedStyle(x); return c.display !== 'none' && c.visibility !== 'hidden'; }).map(x => { const r = x.getBoundingClientRect(); return Math.round(r.left) + '+' + Math.round(r.width); }).join(' '), room: o ? Math.round(o.querySelector('.t-under-body').getBoundingClientRect().width / o.parentElement.getBoundingClientRect().width * 100) : 0 }; })()";
            async Task Click(string what) { await Eval($"void {what}.click()"); await Task.Delay(500); }
            foreach (var (width, height, dark) in new[] { (375, 812, false), (375, 812, true), (700, 900, false), (900, 900, false), (1100, 900, false), (1440, 900, false), (1440, 900, true) })
            {
                var at = width + (dark ? "-dark" : "");
                await SetView(width, height, dark);
                await Open(address + "/base/catalog?only=table-with-details-under-the-row");
                await Eval("void document.querySelector('b-table.has-under').scrollIntoView()");
                var closed = (await Q(State))!;
                await Shot($"under-{at}-closed");
                await Click(Rows + "[0].querySelector('.t-text')");
                var one = (await Q(State))!;
                await Shot($"under-{at}-open");
                expect((int)one["n"]! == 1 && (int)one["open"]! == 1 && (bool)one["controls"]! && (bool)one["own"]!, $"{at}: a click on a row did not open its details right under it: {one.ToJsonString()}");
                expect((int)one["wide"]! <= 0, $"{at}: the open row makes the page scroll sideways by {one["wide"]} px");
                expect((string)one["cols"]! == (string)closed["cols"]!, $"{at}: opening moved the columns ({closed["cols"]} to {one["cols"]})");
                expect((int)one["room"]! >= 90, $"{at}: the details take only {one["room"]} % of the table's width");
                await Click(Rows + "[1].querySelector('.t-under-btn')");
                var other = (await Q(State))!;
                expect((int)other["n"]! == 1 && (int)other["open"]! == 1 && (bool)other["own"]! && (string)other["url"]! != (string)one["url"]!, $"{at}: opening another row did not close the first: {other.ToJsonString()}");
                await Open(address + "/base/catalog?only=table-with-details-under-the-row&panel=" + (string)other["url"]!);
                var again = (await Q(State))!;
                expect((int)again["n"]! == 1 && (bool)again["controls"]! && (bool)again["own"]!, $"{at}: a reload did not keep the open row: {again.ToJsonString()}");
                expect((string)again["cols"]! == (string)closed["cols"]!, $"{at}: a row written open by the server moved the columns ({closed["cols"]} to {again["cols"]})");
                await Shot($"under-{at}-reload");
                await Click(Rows + "[1].querySelector('.t-text')");
                var shut = (await Q(State))!;
                expect((int)shut["n"]! == 0 && (int)shut["open"]! == 0 && (string)shut["url"]! == "", $"{at}: a second click did not close the row: {shut.ToJsonString()}");
                if (width != 375) { await Click(Rows + "[0].querySelector('b-speak button')"); expect((int)(await Q(State))!["n"]! == 0, $"{at}: the speaker opened the row"); }
                await Eval("void document.querySelector('b-table.has-under .t-under-btn').focus()");
                await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyDown", ["key"] = "Enter", ["code"] = "Enter", ["windowsVirtualKeyCode"] = 13, ["text"] = "\r" });
                await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyUp", ["key"] = "Enter", ["code"] = "Enter", ["windowsVirtualKeyCode"] = 13 });
                await Task.Delay(500);
                expect((int)(await Q(State))!["n"]! == 1, $"{at}: Enter on the chevron did not open the row");
            }
            // columns fold away and come back under an open row: the width changes while it is open
            foreach (var (from, to) in new[] { (1440, 900), (900, 1440), (1440, 1100), (1100, 1440) })
            {
                await SetView(to, 900);
                await Open(address + "/base/catalog?only=table-with-details-under-the-row");
                var closed = (await Q(State))!;
                await SetView(from, 900);
                await Open(address + "/base/catalog?only=table-with-details-under-the-row");
                await Click(Rows + "[0].querySelector('.t-text')");
                await SetView(to, 900);
                await Task.Delay(300);
                var resized = (await Q(State))!;
                expect((string)resized["cols"]! == (string)closed["cols"]!, $"{from} to {to} with a row open: the columns moved ({closed["cols"]} to {resized["cols"]})");
                expect((int)resized["room"]! >= 90, $"{from} to {to}: the details take only {resized["room"]} % of the table's width");
                await Shot($"under-{from}-to-{to}");
            }
            await SetView(375, 812);
        });
    }

    // a behaviour of the start app's own pages (its list of rows): only where those pages are (the base repository, or an app that names them with @behaviours)
    // the slim form rows (decision 946) and the time grid that takes a tap and a drag (decision 947), on the catalogue's examples, with real mouse events
    async Task BehaveCalendarFormsAsync()
    {
        async Task Mouse(string type, double x, double y, bool held) =>
            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = type, ["x"] = x, ["y"] = y, ["button"] = type == "mouseMoved" && !held ? "none" : "left", ["buttons"] = held ? 1 : 0, ["clickCount"] = 1 });

        await BehaveOwn("an entry row opens under its head, a wrong one is open and says so, and its head follows the field", async expect =>
        {
            await SetView(375, 812);
            await Open(address + "/base/catalog?only=entry-rows");
            var seen = (await Q("(() => { const d = [...document.querySelectorAll('details.fr')]; return { n: d.length, open: d.map((x) => x.open), low: Math.min(...d.map((x) => x.querySelector('summary').getBoundingClientRect().height)) }; })()"))!;
            expect((int)seen["n"]! >= 3 && !(bool)seen["open"]![0]! && (bool)seen["open"]![1]! && (double)seen["low"]! >= 54, $"the rows are not as written: {seen.ToJsonString()}");
            await Eval("void (() => { const d = document.querySelectorAll('details.fr')[0]; d.querySelector('summary').click(); const s = d.querySelector('select'); s.value = 'family'; s.dispatchEvent(new Event('change', { bubbles: true })); })()");
            await Task.Delay(300);
            var head = await Eval("(() => { const d = document.querySelectorAll('details.fr')[0]; return d.open + ' ' + d.querySelector('.fr-v').textContent + '|' + d.querySelector('select').selectedOptions[0].textContent; })()");
            var parts = head.Split('|');
            expect(parts.Length == 2 && parts[0] == "true " + parts[1], $"the head did not follow the field: {head}");
        });

        await BehaveOwn("a tap on an empty time opens the new entry, and a mouse drag moves and stretches a block; the server's answer decides", async expect =>
        {
            const string Url = "/base/catalog?only=move-and-new-in-a-time-grid";
            async Task<(double X, double Y, double H, double Row)> Block(string title)
            {
                var r = (await Q($"(() => {{ const e = [...document.querySelectorAll('.tg-block b')].find((b) => b.textContent === '{title}').parentElement; e.scrollIntoView({{ block: 'center' }}); const r = e.getBoundingClientRect(); return {{ x: r.left + 20, y: r.top + 6, h: r.height, row: document.querySelector('.tg-track').getBoundingClientRect().height / 40 }}; }})()"))!;
                return ((double)r["x"]!, (double)r["y"]!, (double)r["h"]!, (double)r["row"]!);
            }
            // drags from the block's upper (or lower) end by quarters of an hour and gives the words of the ghost
            async Task<string> Drag(string title, int quarters, bool stretch = false, bool escape = false)
            {
                var b = await Block(title);
                var y = stretch ? b.Y - 6 + b.H - 2 : b.Y;
                await Mouse("mouseMoved", b.X, y, false);
                await Mouse("mousePressed", b.X, y, true);
                await Mouse("mouseMoved", b.X, y + b.Row * quarters, true);
                await Task.Delay(150);
                var words = await Eval("document.querySelector('.tg-ghost-t')?.textContent || ''");
                if (escape) await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyDown", ["key"] = "Escape", ["code"] = "Escape", ["windowsVirtualKeyCode"] = 27 });
                await Mouse("mouseReleased", b.X, y + b.Row * quarters, false);
                await Task.Delay(1500);
                return words;
            }
            const string State = "({ toast: document.querySelector('.toast')?.textContent.trim() || '', card: !!document.querySelector('dialog[open] form[action*=\"hint=moved\"]'), left: document.querySelectorAll('.tg-ghost, .is-moving').length })";
            foreach (var width in new[] { 1440, 2560 })
            {
                await SetView(width, 900);
                await Open(address + Url);
                var words = await Drag("Swim", 4);
                var taken = (await Q(State))!;
                expect(words == "13:00–14:00" && ((string)taken["toast"]!).Length > 0 && (int)taken["left"]! == 0, $"{width}: a drag of an hour was not taken ('{words}', {taken.ToJsonString()})");
                await Open(address + Url);
                words = await Drag("Call", 4, stretch: true);
                expect(words == "14:00–15:30", $"{width}: the lower edge did not stretch ('{words}')");
                await Open(address + Url);
                await Drag("Swim", 4, escape: true);
                var cancelled = (await Q(State))!;
                expect(((string)cancelled["toast"]!).Length == 0 && (int)cancelled["left"]! == 0, $"{width}: Escape did not cancel the drag: {cancelled.ToJsonString()}");
                await Open(address + Url);
                await Drag("Choir", 8);
                var refused = (await Q(State))!;
                expect(((string)refused["toast"]!).Length > 0 && !(bool)refused["card"]! && (int)refused["left"]! == 0, $"{width}: a refused move left something behind: {refused.ToJsonString()}");
                await Open(address + Url);
                await Drag("Team", 8);
                var asked = (await Q(State))!;
                expect((bool)asked["card"]! && (int)asked["left"]! == 0, $"{width}: the question did not open as a dialog: {asked.ToJsonString()}");
                await Open(address + Url);
                var at = (await Q("(() => { const t = document.querySelectorAll('.tg-track')[3]; t.scrollIntoView({ block: 'start' }); const r = t.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 40 * 22 + 3 }; })()"))!;
                await Mouse("mouseMoved", (double)at["x"]!, (double)at["y"]!, false);
                await Mouse("mousePressed", (double)at["x"]!, (double)at["y"]!, true);
                await Mouse("mouseReleased", (double)at["x"]!, (double)at["y"]!, false);
                await Task.Delay(1200);
                var opened = await Eval("document.querySelector('dialog[open] .fr-v')?.textContent || ''");
                expect(opened == "2026-12-24, 13:30", $"{width}: a tap on an empty time did not open the new entry at that half hour ('{opened}')");
                await Shot($"slot-{width}");
            }
            await SetView(375, 812);
            await Open(address + Url);
            await Drag("Swim", 4);
            expect((int)(await Q(State))!["left"]! == 0 && ((string)(await Q(State))!["toast"]!).Length == 0, "375: a block is dragged on a phone");
        });
    }

    async Task BehaveOwn(string name, Func<Action<bool, string>, Task> steps) { if (pageList.OwnBehaviours) await Behave(name, steps); }

    // the pages of the account and an invitation, where the same three things must be: the eye, the code input, the download (1.3.1). Needs the test account the walkthrough made (its password); an instance that was set up before has none.
    async Task BehaveDoorAsync()
    {
        if (walkPass is null) { skippedBehaviours.Add("Skipped: the fields of the account pages and the invitation (the instance was set up before this walk, so the password of the test account is not known)."); return; }
        await Behave("the account: change password has an eye on both password fields", async expect =>
        {
            await Open(address + "/account/password");
            expect(await Eval("!!document.querySelector('input[type=password]')") == "true", "change password: at " + await Eval("location.pathname") + " the page says: " + Short(await Eval("document.body.innerText")));
            await DoorFields(expect, "change password", password: true, code: false, codes: false);
            await SheetFootClear(expect, "the password dialog");
        });
        await Behave("the account: a new authenticator has an eye, a code input, and its new recovery codes a Copy button and a download with every code", async expect =>
        {
            await Open(address + "/account/authenticator");
            await DoorFields(expect, "new authenticator, step 1", password: true, code: false, codes: false);
            await Fill(("current", walkPass));
            // the card of the account is a dialog page (decision 483): its post answers with the next card, which replaces the content in place, no navigation
            await Eval("document.querySelector('[name=current]').form.requestSubmit()");
            await Until("document.querySelector('code.secret') !== null");
            var secret = (await Eval("(document.querySelector('code.secret') || { textContent: '' }).textContent")).Replace(" ", "").Trim();
            expect(secret.Length > 0, "new authenticator: step 2 shows no key");
            if (secret.Length == 0) return;
            await DoorFields(expect, "new authenticator, step 2", password: false, code: true, codes: false);
            await Fill(("code", Totp.Hotp(Base32.Decode(secret), TimeProvider.System.GetUtcNow().ToUnixTimeSeconds() / Totp.StepSeconds)));
            await Eval("document.querySelector('[name=code]').form.requestSubmit()");
            await Until("document.querySelector('.codes span') !== null");
            await DoorFields(expect, "the new recovery codes", password: false, code: false, codes: true);
        });
        // the next three walk the base's own people pages; an app with people pages of its own leads /people there (JulOS), and its flows walk them
        if (await Eval("fetch('/people').then(r => new URL(r.url).pathname)") is { } people && people != "/people") { skippedBehaviours.Add($"Skipped: the invitation, the Really card and Done over the people page (this app shows its own people pages at {people})."); return; }
        await Behave("an invitation: the password has an eye, then a code input and recovery codes with a download that holds them all", async expect =>
        {
            await Open(address + "/people/new");
            await Fill(("name", "invited"));
            await Eval("document.querySelector('[name=name]').form.requestSubmit()");      // a dialog page answers with the next card in place, no navigation
            await Until("/\\/invite\\/[A-Za-z0-9_-]+/.test(document.body.innerText)");
            var token = (await Eval("(document.body.innerText.match(/\\/invite\\/([A-Za-z0-9_-]+)/) || [])[1] || ''"));
            expect(token.Length > 0, "an invitation: the people page showed no invitation link");
            if (token.Length == 0) return;
            await Open(address + "/invite/" + token);
            await DoorFields(expect, "the invitation, step 1", password: true, code: false, codes: false);
            await Fill(("password", walkPass + "x"));
            await Eval("document.querySelector('[name=password]').form.requestSubmit()");
            await Until("document.querySelector('input.code') !== null");
            await DoorFields(expect, "the invitation, step 2", password: false, code: true, codes: true);
        });
        // a post of a dialog page answered with "Really?" (decision 762): the answer holds the form's own card and the Really card after it; with script the Really card shows, and "Yes, do it" runs the step (the confirm field is taken off the delete form here, as a form without one)
        await Behave("a dialog form whose post is answered with Really: the Really card shows, and Yes, do it runs the step", async expect =>
        {
            await SetView(1100, 800);
            await Open(address + "/people/new");
            await Fill(("name", "reallyperson"));
            await Eval("document.querySelector('[name=name]').form.requestSubmit()");
            await Until("/\\/invite\\/[A-Za-z0-9_-]+/.test(document.body.innerText)");
            await Open(address + "/people");
            var href = (string?)(await Q("[...document.querySelectorAll('a[href^=\"/people/\"]')].find(a => a.textContent.includes('reallyperson'))?.getAttribute('href') ?? null"));
            expect(href is not null, "really: the people page has no link to the new person");
            if (href is null) return;
            await Open(address + href + "/delete");
            expect(await Until("document.querySelector('dialog.sheet.as-page form') !== null", 4000), "really: the delete dialog did not show");
            await Eval("document.querySelectorAll('dialog.sheet.as-page form [name=_confirms]').forEach(i => i.remove())");
            await Click("dialog.sheet[open] .sheet-foot button[type=submit]", 0);
            expect(await Until("document.querySelector('dialog.sheet form#really-form') !== null", 5000), "really: the press did not show the Really card: " + await Eval("location.pathname + ' ' + [...document.querySelectorAll('dialog')].map(d => d.className + '[' + d.innerText.replace(/\\s+/g, ' ').slice(0, 200) + ']').join('; ')"));
            expect(await Eval("location.pathname") == href + "/delete", "really: the press left the page");
            await Click("dialog.sheet[open] .sheet-foot button[type=submit]", 0);
            expect(await Until("location.pathname === '/people'", 6000), $"really: Yes, do it did not run the step (address {await Eval("location.pathname")})");
            expect(await Eval("document.body.innerText.includes('reallyperson')") == "false", "really: the person is still on the people page");
        });
        // a dialog over a page whose post is answered with a card (here the invitation link, shown once): Done closes it and the page under it loads again, so the list shows what the post made
        await Behave("a dialog over a page whose post came back with a card: Done closes it and the page under it shows the new entry", async expect =>
        {
            await SetView(1100, 800);
            await Open(address + "/people");
            // the add button is not a dialog link in the base; marked as one here, as an app's would be
            // (and the dialog script loaded, which a page loads only when it has a dialog link; every file has an address of its own, decision 862, so it is read from the form's page)
            await Eval("window.__walkMark = 1; [...document.querySelectorAll('a[href=\"/people/new\"]')].forEach(a => a.setAttribute('data-dialog', '')); fetch('/people/new').then(r => r.text()).then(t => import(t.match(/\\/a\\/[^\"]+\\/c\\/DialogHost\\.js/)[0])).then(() => window.__walkDialog = 1)");
            await Until("window.__walkDialog === 1", 3000);
            await Eval("[...document.querySelectorAll('a[href=\"/people/new\"]')].find(a => a.checkVisibility())?.click()");
            expect(await Until("document.querySelector('dialog.blocking[open] [name=name]') !== null", 4000), "done: the add dialog did not open over the people page: " + await Eval("location.pathname + ' ' + document.querySelectorAll('a[href=\"/people/new\"]').length + ' ' + [...document.querySelectorAll('dialog')].map(d => d.className).join(';')"));
            await Eval("document.querySelector('dialog.blocking [name=name]').value = 'doneperson'");
            await Eval("document.querySelector('dialog.blocking [name=name]').form.requestSubmit()");
            expect(await Until("/\\/invite\\/[A-Za-z0-9_-]+/.test(document.querySelector('dialog.blocking')?.innerText || '')", 5000), "done: the dialog did not show the invitation link");
            await Click("dialog.blocking[open] .sheet-foot a[href=\"/people\"]", 0);
            expect(await Until("window.__walkMark === undefined && document.readyState === 'complete' && document.body.innerText.includes('doneperson')", 6000), $"done: the people page was not loaded again with the new person (address {await Eval("location.pathname")}, dialog open: {await Eval("!!document.querySelector('dialog[open]')")})");
        });
    }

    // ---- the fields of the door and the account pages (1.3.1): none of the eye, the code input and the download may disappear without a word ----

    // Every password field on the page has a visible eye beside it that turns it to text and back (a real click); the browser still knows what the field is (autocomplete). With code=true every code field of the page is one input with the
    // attributes of a one-time code, and a typed code is big, in the middle and in the mono font (the 0.x look of a code in the door). With codes=true the recovery codes are shown: the page has a download link whose file holds every one of
    // them, and the Copy button is there (script is on).
    async Task DoorFields(Action<bool, string> expect, string where, bool password, bool code, bool codes)
    {
        await SetView(375, 812);
        var ids = (await Q("[...document.querySelectorAll('input[type=password]')].map((i) => i.id)")) as JsonArray;
        if (password) expect(ids is { Count: > 0 }, $"{where}: there is no password field");
        foreach (var id in (ids ?? []).Select(n => n!.GetValue<string>()))
        {
            var eye = $".pw-eye[aria-controls=\"{id}\"]";
            var seen = await Q($"(() => {{ const e = document.querySelector({JsonSerializer.Serialize(eye)}), f = document.getElementById({JsonSerializer.Serialize(id)}); return e ? {{ w: e.getBoundingClientRect().width, tag: e.tagName, type: e.type, name: e.getAttribute('aria-label') || '', ac: f.autocomplete, beside: e.parentElement === f.parentElement }} : null; }})()");
            expect(seen is not null && (double)seen["w"]! > 0, $"{where}: the password field '{id}' has no visible eye");
            if (seen is null || (double)seen["w"]! == 0) continue;
            expect((string)seen["tag"]! == "BUTTON" && (string)seen["type"]! == "button" && ((string)seen["name"]!).Length > 0 && (bool)seen["beside"]!, $"{where}: the eye of '{id}' is not a button with a name beside its field");
            expect((string)seen["ac"]! is "current-password" or "new-password", $"{where}: the password field '{id}' has no autocomplete for the password manager ('{seen["ac"]}')");
            // only animations of the clock are waited for: one that follows a scroll place never finishes (the soft edges of a dialog, decision 1121)
            await Eval($"(async () => {{ await Promise.all(document.getAnimations().filter((a) => a.timeline === document.timeline).map((a) => a.finished.catch(() => 0))); document.querySelector({JsonSerializer.Serialize(eye)}).scrollIntoView({{ block: 'center' }}); }})()");
            expect(await Eval($"(() => {{ const b = document.querySelector({JsonSerializer.Serialize(eye)}).getBoundingClientRect(), t = document.elementFromPoint(b.x + b.width / 2, b.y + b.height / 2); return !!t && !!t.closest('.pw-eye'); }})()") == "true", $"{where}: the middle of the eye of '{id}' is covered by something else");
            await Click(eye);
            expect(await Eval($"document.getElementById({JsonSerializer.Serialize(id)}).type") == "text", $"{where}: a click on the eye of '{id}' does not show the password");
            await Click(eye);
            expect(await Eval($"document.getElementById({JsonSerializer.Serialize(id)}).type") == "password", $"{where}: a second click on the eye of '{id}' does not hide the password again");
        }
        if (code)
        {
            var fields = (await Q("[...document.querySelectorAll('input.code')].map((i) => ({ id: i.id, ac: i.autocomplete, mode: i.inputMode, max: i.maxLength, pattern: i.getAttribute('pattern') }))")) as JsonArray;
            expect(fields is { Count: > 0 }, $"{where}: there is no code field");
            foreach (var f in fields ?? [])
            {
                var id = (string)f!["id"]!;
                expect((string)f["ac"]! == "one-time-code" && (string)f["mode"]! == "numeric" && (int)f["max"]! == 6 && (string)f["pattern"]! == "[0-9]{6}", $"{where}: the code field '{id}' is not one numeric one-time code of six digits");
                await Click("#" + id);
                await Type("123456");
                var style = await Q($"(() => {{ const i = document.getElementById({JsonSerializer.Serialize(id)}), s = getComputedStyle(i); const p = document.createElement('input'); p.className = 'input'; i.form.append(p); const n = parseFloat(getComputedStyle(p).fontSize); p.remove(); return {{ value: i.value, family: s.fontFamily, align: s.textAlign, size: parseFloat(s.fontSize), normal: n, spacing: s.letterSpacing }}; }})()");
                expect(style is not null && (string)style["value"]! == "123456", $"{where}: typing in the code field '{id}' does not give the digits");
                if (style is null) continue;
                expect(((string)style["family"]!).Contains("monospace", StringComparison.OrdinalIgnoreCase), $"{where}: a typed code is not in the mono font ({style["family"]})");
                expect((string)style["align"]! == "center", $"{where}: a typed code is not in the middle ({style["align"]})");
                expect((double)style["size"]! > (double)style["normal"]!, $"{where}: a typed code is not larger than a normal field ({style["size"]} px against {style["normal"]} px)");
                expect((string)style["spacing"]! != "normal", $"{where}: a typed code has no letter spacing");
                await Eval($"document.getElementById({JsonSerializer.Serialize(id)}).value = ''");
            }
        }
        if (codes)
        {
            var shown = (await Q("[...document.querySelectorAll('.codes span')].map((e) => e.textContent.trim())")) as JsonArray;
            expect(shown is { Count: > 0 }, $"{where}: the page shows no recovery codes");
            var file = await Q("(() => { const a = document.querySelector('a[download][href^=\"data:text/plain\"]'); return a ? { name: a.getAttribute('download'), text: decodeURIComponent(a.getAttribute('href').slice(a.getAttribute('href').indexOf(',') + 1)), w: a.getBoundingClientRect().width } : null; })()");
            expect(file is not null, $"{where}: the recovery codes have no download link");
            if (file is not null && shown is not null)
            {
                expect((double)file["w"]! > 0, $"{where}: the download link of the recovery codes is not visible");
                var lines = ((string)file["text"]!).Split('\n');
                foreach (var shownCode in shown.Select(n => n!.GetValue<string>())) expect(lines.Contains(shownCode), $"{where}: the downloaded file lacks the code {shownCode[..Math.Min(4, shownCode.Length)]}...");
            }
            var copy = await Q("(() => { const b = document.querySelector('.rc-copy'); return b ? b.getBoundingClientRect().width : -1; })()");
            expect(copy is not null && (double)copy > 0, $"{where}: the Copy button of the recovery codes is missing (with script it must be there)");
        }
    }

    // a picture of what the person sees at the door (for the owner to look at; the checks above are the numbers): the element in the middle of a phone, light and dark; a field is filled with the text first
    async Task DoorPicture(string name, string selector, string? field = null, string? text = null)
    {
        foreach (var dark in new[] { false, true })
        {
            await SetView(375, 812, dark);
            if (field is not null) { await Click("#" + field); await Eval($"document.getElementById({JsonSerializer.Serialize(field)}).value = {JsonSerializer.Serialize(text)}"); }
            await Center(selector);
            await Task.Delay(200);
            var shot = await cdp.Send("Page.captureScreenshot", new JsonObject { ["format"] = "png" });
            File.WriteAllBytes(Path.Combine(output, $"door-{name}-{(dark ? "dark" : "light")}.png"), Convert.FromBase64String((string)shot!["data"]!));
        }
        await SetView(375, 812);
        if (field is not null) await Eval($"document.getElementById({JsonSerializer.Serialize(field)}).value = ''");
    }

    // the wizard from the setup code to the account step (called with script off); the choice of the Password card is the button of a browser without script (do=way). Makes nobody.
    async Task SetupToAccountAsync(string code, bool password)
    {
        await Open(address + "/setup");
        await Fill(("code", code));
        await Navigate("document.querySelector('main form button[type=submit]').click()");
        await Navigate("document.querySelector('main form button[type=submit]').click()");
        if (password && await Eval("!!document.querySelector('input[name=way][value=password]')") == "true")
        {
            await Eval("document.querySelector('input[name=way][value=password]').checked = true");
            await Navigate("document.querySelector('button[name=do][value=way]').click()");
        }
    }

    // Without script the password field is the plain field (PAGE-01): it is there, it takes the typed text, and the eye (which needs the script) is not drawn.
    async Task DoorNoScript(Action<bool, string> expect, string path, Func<Task>? reach = null)
    {
        await cdp.Send("Emulation.setScriptExecutionDisabled", new JsonObject { ["value"] = true });
        scriptOn = false;
        try
        {
            if (reach is null) await Open(address + path); else await reach();
            var seen = await Q("(() => { const f = document.querySelector('input[type=password]'); if (!f) return null; const e = document.querySelector('.pw-eye'); return { w: f.getBoundingClientRect().width, type: f.type, ac: f.autocomplete, eye: e ? e.getBoundingClientRect().width : 0 }; })()");
            expect(seen is not null, $"{path} without script: no password field");
            if (seen is null) return;
            expect((double)seen["w"]! > 100 && (string)seen["type"]! == "password" && (string)seen["ac"]! is "current-password" or "new-password", $"{path} without script: the password field is not the plain password field");
            expect((double)seen["eye"]! == 0, $"{path} without script: the eye is drawn but cannot work");
        }
        finally { await cdp.Send("Emulation.setScriptExecutionDisabled", new JsonObject { ["value"] = false }); scriptOn = true; }
    }

    async Task BehaveAsync()
    {
        // ONE BUTTON (the catalogue's "Buttons in every place"): the same kind and size of a button looks the same in every place, at rest, hovered and pressed, in light and dark, in the accent violet and in black or white.
        // The computed background colour, shadow, border, radius, colour, weight and height of each button are compared with the first button of its kind and size on the page (the matrix); any difference is a fault.
        {
            const string Props = "['backgroundColor', 'boxShadow', 'border', 'borderRadius', 'color', 'fontWeight', 'height']";
            // the kind and the size of a button, read from its classes: the same words are the same look. A shape of its own (split, fold, wide) is part of the size, the state (busy, disabled) is left out.
            var describe = "(e) => { const c = e.classList; const kind = c.contains('solid') ? 'confirm' : c.contains('dgo') ? (c.contains('ghost') ? 'quiet-danger' : 'danger') : c.contains('go') ? 'primary' : c.contains('ghost') ? 'quiet' : c.contains('outline') ? 'outline' : c.contains('bare') ? 'bare' : c.contains('link') ? 'link' : c.contains('screen') ? 'screen' : (c.contains('chrome') || c.contains('glass')) ? 'glass' : 'white'; "
                + "const size = ['lg', 'sm', 'cmp', 'tbl', 'dot', 'field-h', 'bar-h', 'top-act', 'dock-act', 'round', 'icon-only', 'split-main', 'split-more', 'fold', 'wide', 'quiet', 'danger-ink'].filter((x) => c.contains(x)).sort().join('+') + ((e.closest('b-table')?.offsetWidth ?? 9999) < 640 ? '+in-narrow-table' : ''); return kind + ' ' + size; }";
            async Task<string> OneButtonScenario(string name, int width, bool dark, string? accent)
            {
                await SetView(width, 900, dark);
                await Open(address + "/base/catalog?only=buttons-in-every-place");
                await Eval("(() => { const s = new CSSStyleSheet(); s.replaceSync('*, *::before, *::after { transition: none !important; animation: none !important; }'); document.adoptedStyleSheets = [...document.adoptedStyleSheets, s]; " + (accent is null ? "" : "document.documentElement.style.setProperty('--accent-person', '" + accent + "');") + " })()");
                await Task.Delay(accent is null ? 400 : 1800);                 // a person's colour is mixed in over a moment
                // one button of each kind and size in each place; the matrix (the first place) is the reference
                var list = await Q("(() => { const d = " + describe + "; const seen = new Set(), out = []; document.querySelectorAll('[data-place] .btn').forEach((e) => { if (e.disabled || e.classList.contains('busy') || e.getAttribute('aria-disabled') === 'true' || e.closest('template, [hidden]') || (e.closest('details:not([open])') && !e.matches('summary'))) return; const b = e.getBoundingClientRect(); if (b.width === 0 || b.height === 0) return; const k = d(e), p = e.closest('[data-place]').dataset.place, id = p + '|' + k; if (seen.has(id)) return; seen.add(id); e.dataset.oneButton = out.length; out.push({ i: out.length, place: p, key: k }); }); return out; })()");
                var items = list!.AsArray();
                var faults = new List<string>();
                var reference = new Dictionary<string, (string Place, JsonNode Style)>();
                async Task<JsonNode?> Style(int i) => await Q("(() => { const e = document.querySelector('[data-one-button=\"" + i + "\"]'); const c = getComputedStyle(e); const o = {}; for (const p of " + Props + ") o[p] = c[p]; return o; })()");
                // numbers to one decimal: a colour that is a hair's breadth off (a mix over another ground) is not another look
                static string? Rounded(string? v) => v is null ? null : System.Text.RegularExpressions.Regex.Replace(v, @"-?\d+\.\d+", m => Math.Round(double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture), 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                async Task Compare(string state)
                {
                    foreach (var it in items)
                    {
                        int i = (int)it!["i"]!; string place = (string)it["place"]!, key = (string)it["key"]!;
                        if (state != "rest")
                        {
                            var (x, y) = await Center($"[data-one-button=\"{i}\"]");
                            await Task.Delay(80);                                                   // a sticky foot settles after the scroll: aim again
                            (x, y) = await Center($"[data-one-button=\"{i}\"]");
                            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseMoved", ["x"] = x, ["y"] = y, ["button"] = "none" });
                            if (state == "pressed") await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mousePressed", ["x"] = x, ["y"] = y, ["button"] = "left", ["buttons"] = 1, ["clickCount"] = 1 });
                            await Task.Delay(state == "pressed" ? 400 : 150);
                        }
                        var st = await Style(i);
                        if (state == "pressed")
                        {
                            // let go away from the button, so nothing is sent
                            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseMoved", ["x"] = 1, ["y"] = 1, ["button"] = "left", ["buttons"] = 1 });
                            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseReleased", ["x"] = 1, ["y"] = 1, ["button"] = "left", ["clickCount"] = 1 });
                        }
                        var id = state + "|" + key;
                        if (!reference.TryGetValue(id, out var first)) { reference[id] = (place, st!); continue; }
                        foreach (var prop in new[] { "backgroundColor", "boxShadow", "border", "borderRadius", "color", "fontWeight", "height" })
                            if (Rounded((string?)st![prop]) != Rounded((string?)first.Style[prop])) faults.Add($"{name} {state}: {key}: {prop} in '{place}' is {(string?)st[prop]}, in '{first.Place}' it is {(string?)first.Style[prop]}");
                    }
                }
                await Compare("rest");
                await Compare("hover");
                await Compare("pressed");
                return $"{items.Count} kinds and sizes\n" + string.Join("\n", faults);
            }
            var scenarios = new (string Name, int Width, bool Dark, string? Accent)[]
            {
                ("375 light violet", 375, false, null), ("375 dark violet", 375, true, null),
                ("1280 light violet", 1280, false, null), ("1280 dark violet", 1280, true, null),
                ("1280 light black", 1280, false, "#000000"), ("1280 dark white", 1280, true, "#ffffff"),
            };
            await Behave("one button: the same kind and size looks the same in every place of the catalogue entry, at rest, hovered and pressed, light and dark, violet and black or white (background, shadow, border, radius, colour, weight, height)", async expect =>
            {
                foreach (var (name, width, dark, accent) in scenarios)
                {
                    var report = (await OneButtonScenario(name, width, dark, accent)).Split('\n');
                    // the part files served on their own (Dock.css, TopBar.css, Button.css, RowTick.css) are on the entry: the matrix reads the computed look with them applied
                    var sheets = (await Q("[...document.styleSheets].map((s) => s.href || '')"))?.AsArray().Select(x => (string?)x ?? "").ToList() ?? [];
                    foreach (var file in new[] { "c/Dock.css", "c/TopBar.css" }) expect(sheets.Any(h => h.Contains("/" + file, StringComparison.Ordinal)), $"{name}: {file} is not linked on the entry, so a rule in it could change a button unseen");
                    expect(!report[0].StartsWith("0 ", StringComparison.Ordinal), $"{name}: no button was found on the entry");
                    var differences = report.Skip(1).Where(l => l.Length > 0).ToList();
                    if (differences.Count > 0) expect(false, $"{differences.Count}+ differences, e.g. " + string.Join(" | ", differences.Take(3)));
                    Console.WriteLine($"one button, {name}: {report[0]}, {differences.Count} differences");
                    foreach (var line in differences.Take(40)) Console.WriteLine("  " + line);
                }
            });
        }
        // ONE LOOK OF THE OTHER PARTS (the catalogue's "Parts in every place"): the switch, the badge, the field and the select, the segmented choice (capsule, tabs, the mini choice of a form), the chip and the pill look the same in every place,
        // Two places choose on purpose and are left out or told apart: the second line of a narrow table row (.t-sub-m) writes a badge as plain text, and a search field is rounder than a field of a form (type=search).
        // at rest and hovered, light and dark. The computed colour, background, shadow, border, radius and weight of each part are compared with the first one of its kind in the entry; a place may only place a part (OnePartOneLookTests).
        {
            const string Props = "['backgroundColor', 'boxShadow', 'borderTopColor', 'borderTopWidth', 'borderTopLeftRadius', 'color', 'fontWeight']";
            // the part and its kind, read from its classes: the same words are the same look; a size that a place chooses on purpose (the table row, the narrow strip) is part of the key
            var parts = "[['switch', '.switch'], ['badge', '.badge'], ['input', '.input'], ['select', '.select'], ['mini', '.mini'], ['capsule', '.seg'], ['tabbar', '.tabbar'], ['chip', '.chip'], ['pill', '.action-pill']]";
            async Task<string> OtherPartsScenario(string name, int width, bool dark)
            {
                await SetView(width, 900, dark);
                await Open(address + "/base/catalog?only=parts-in-every-place");
                await Eval("(() => { const s = new CSSStyleSheet(); s.replaceSync('*, *::before, *::after { transition: none !important; animation: none !important; }'); document.adoptedStyleSheets = [...document.adoptedStyleSheets, s]; })()");
                await Task.Delay(400);
                var list = await Q("(() => { const seen = new Set(), out = []; for (const [part, sel] of " + parts + ") document.querySelectorAll('[data-place] ' + sel).forEach((e) => { if (e.disabled || e.closest('template, [hidden], .t-sub-m')) return; const b = e.getBoundingClientRect(); if (b.width === 0 || b.height === 0) return; const kind = [...e.classList].filter((c) => !/^(ok|warn|danger)$/.test(c) || part === 'chip' || part === 'badge').sort().join('.') + (e.type === 'search' ? '.search' : ''), p = e.closest('[data-place]').dataset.place, id = p + '|' + part + '|' + kind; if (seen.has(id)) return; seen.add(id); e.dataset.onePart = out.length; out.push({ i: out.length, place: p, key: part + ' ' + kind }); }); return out; })()");
                var items = list!.AsArray();
                var faults = new List<string>();
                var reference = new Dictionary<string, (string Place, JsonNode Style)>();
                static string? Rounded(string? v) => v is null ? null : System.Text.RegularExpressions.Regex.Replace(v, @"-?\d+\.\d+", m => Math.Round(double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture), 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                foreach (var state in new[] { "rest", "hover" })
                    foreach (var it in items)
                    {
                        int i = (int)it!["i"]!; string place = (string)it["place"]!, key = (string)it["key"]!;
                        if (state == "hover")
                        {
                            var (x, y) = await Center($"[data-one-part=\"{i}\"]");
                            await Task.Delay(80);
                            (x, y) = await Center($"[data-one-part=\"{i}\"]");
                            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseMoved", ["x"] = x, ["y"] = y, ["button"] = "none" });
                            await Task.Delay(150);
                        }
                        var st = await Q("(() => { const e = document.querySelector('[data-one-part=\"" + i + "\"]'); const c = getComputedStyle(e); const o = {}; for (const p of " + Props + ") o[p] = c[p]; return o; })()");
                        var id = state + "|" + key;
                        if (!reference.TryGetValue(id, out var first)) { reference[id] = (place, st!); continue; }
                        foreach (var prop in new[] { "backgroundColor", "boxShadow", "borderTopColor", "borderTopWidth", "borderTopLeftRadius", "color", "fontWeight" })
                            if (Rounded((string?)st![prop]) != Rounded((string?)first.Style[prop])) faults.Add($"{name} {state}: {key}: {prop} in '{place}' is {(string?)st[prop]}, in '{first.Place}' it is {(string?)first.Style[prop]}");
                    }
                await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseMoved", ["x"] = 1, ["y"] = 1, ["button"] = "none" });
                return $"{items.Count} parts\n" + string.Join("\n", faults);
            }
            var scenarios = new (string Name, int Width, bool Dark)[] { ("375 light", 375, false), ("375 dark", 375, true), ("1280 light", 1280, false), ("1280 dark", 1280, true) };
            await Behave("one look of the other parts: a switch, badge, field, select, segmented choice, chip and pill look the same in every place of the catalogue entry, at rest and hovered, light and dark (background, shadow, border, radius, colour, weight)", async expect =>
            {
                foreach (var (name, width, dark) in scenarios)
                {
                    var report = (await OtherPartsScenario(name, width, dark)).Split('\n');
                    var sheets = (await Q("[...document.styleSheets].map((s) => s.href || '')"))?.AsArray().Select(x => (string?)x ?? "").ToList() ?? [];
                    foreach (var file in new[] { "c/Switch.css", "c/Badge.css", "c/Field.css", "c/Tabs.css", "c/ActionPill.css", "c/Chips.css" }) expect(sheets.Any(h => h.Contains("/" + file, StringComparison.Ordinal)), $"{name}: {file} is not linked on the entry");
                    expect(!report[0].StartsWith("0 ", StringComparison.Ordinal), $"{name}: no part was found on the entry");
                    var differences = report.Skip(1).Where(l => l.Length > 0).ToList();
                    if (differences.Count > 0) expect(false, $"{differences.Count}+ differences, e.g. " + string.Join(" | ", differences.Take(3)));
                    Console.WriteLine($"one look of the other parts, {name}: {report[0]}, {differences.Count} differences");
                    foreach (var line in differences.Take(40)) Console.WriteLine("  " + line);
                }
            });
        }
        // the head of a phone lies over the page's text once the page scrolled (found when looking at step 5: the app name stood on top of a row). It must be a glass surface from the first byte, with no script:
        // the check reads the colour of the head while the page is scrolled and wants it mostly opaque, and takes one more picture of a long page scrolled down. Tried against the see-through head first.
        // the pill of a phone holds every place and is swiped sideways; the dock script centres the current place in the row (decision 806, which undoes the More slot of 477; 444 had it start at the first place)
        await SetView(375, 812);
        await Behave("the pill of a phone holds every place, swipes sideways and shows the current place, on every page (decision 806)", async expect =>
        {
            // the start page may be a desk home without a pill (a launcher and a dock): the first page of the list that has one is looked at (decision 609)
            var candidates = new[] { startPath }.Concat(pageList.Paths.Select(l => SplitStatus(l)).Where(l => l.Status == 200 && l.Path.StartsWith('/') && !l.Path.Contains("{{", StringComparison.Ordinal)).Select(l => l.Path));
            var (frame, found) = await FirstShellPage(candidates, async path =>
            {
                await Open(address + path);
                // an app with the top bar (decision 438) has no places in a pill: nothing to check (decision 462)
                if (await Eval("String(!!document.querySelector('.shell.topbar'))") == "true") return "topbar";
                return await Eval("String(!!document.querySelector('.shell-tabs a.tab'))") == "true" ? "pill" : "none";
            });
            if (frame == "topbar") return;
            expect(frame == "pill", "no page of the start page and the pages list shows the pill of the phone, and the app has no top bar");
            if (frame != "pill") return;
            expect(await Eval("String(document.querySelectorAll('.tab-more, .tabs-more-menu').length)") == "0", "the pill of the phone still has a More slot");
            var hrefs = (await Q("[...document.querySelectorAll('.shell-tabs a.tab')].map(a => a.getAttribute('href'))")) as JsonArray;
            // the app has few places: to see nine, a script that runs when the page is parsed and before its deferred modules writes more slots into the row of every page, the last one the current place
            var inject = await cdp.Send("Page.addScriptToEvaluateOnNewDocument", new JsonObject { ["source"] = """
                document.addEventListener('readystatechange', () => {
                  if (document.readyState !== 'interactive' || !sessionStorage.getItem('walkNine')) return;
                  const row = document.querySelector('.shell-tabs .tabs-scroll');
                  if (!row) return;
                  const first = row.querySelector('a.tab');
                  while (row.querySelectorAll('a.tab').length < 9) { const c = first.cloneNode(true); c.removeAttribute('aria-current'); c.setAttribute('href', '/walk-more' + row.children.length); row.appendChild(c); }
                  row.querySelectorAll('a.tab').forEach(t => t.removeAttribute('aria-current'));
                  row.lastElementChild.setAttribute('aria-current', 'page');
                });
                """ });
            try
            {
                await Eval("sessionStorage.setItem('walkNine', '1')");
                await Open(address + found);
                await Task.Delay(300);
                var report = await Q("""
                    (() => {
                      const row = document.querySelector('.shell-tabs .tabs-scroll');
                      const tabs = [...row.querySelectorAll('a.tab')];
                      const cur = row.querySelector('[aria-current="page"]');
                      const r = row.getBoundingClientRect(), c = cur.getBoundingClientRect();
                      // what stands in a row that scrolls sideways is reached by swiping it, not outside the screen (the pill's row, a page's chips)
                      const inScroller = e => { for (let p = e.parentElement; p && p !== document.body; p = p.parentElement) if (/auto|scroll/.test(getComputedStyle(p).overflowX) && p.scrollWidth > p.clientWidth && p.getBoundingClientRect().right <= innerWidth + 1) return true; return false; };
                      const out = [...document.querySelectorAll('body *')].filter(e => !e.closest('[popover], dialog:not([open]), [hidden], template') && !inScroller(e) && e.getBoundingClientRect().width > 0 && e.getBoundingClientRect().right > innerWidth + 1).map(e => e.tagName + '.' + e.className);
                      return { count: tabs.length, scrolls: row.scrollWidth > row.clientWidth, current: cur === tabs[tabs.length - 1], inView: c.left >= r.left - 0.5 && c.right <= r.right + 0.5, page: document.documentElement.scrollWidth, view: innerWidth, row: row.scrollLeft, pill: document.querySelector('.pill').getBoundingClientRect().right, out };
                    })()
                    """);
                expect(report is not null && (int)report["count"]! >= 9, $"the pill shows {report?["count"]} places, fewer than nine");        // an app with more places of its own keeps them all
                if (report is null) return;
                expect((bool)report["scrolls"]!, "the row of nine places does not scroll sideways");
                expect((bool)report["current"]!, "the last place is not the current one (the test set-up)");
                expect((bool)report["inView"]!, $"the current place (the last of nine) is not fully visible in the row after load (scrollLeft {report["row"]})");
                expect((int)report["page"]! <= (int)report["view"]!, $"the page is wider than the phone ({report["page"]} px of {report["view"]} px) with nine places");
                expect((double)report["pill"]! <= (int)report["view"]! + 0.5, "the pill runs out of the screen with nine places");
                expect(((JsonArray)report["out"]!).Count == 0, "outside the screen: " + report["out"]!.ToJsonString());
                await Shot("pill-nine-phone");
            }
            finally
            {
                await cdp.Send("Page.removeScriptToEvaluateOnNewDocument", new JsonObject { ["identifier"] = (string?)inject?["identifier"] });
                await Eval("sessionStorage.removeItem('walkNine')");
            }
            // every place of the real app: the current one is in view, and the page has no sideways overflow
            var worst = "";
            foreach (var href in (hrefs ?? []).Select(h => h!.GetValue<string>()))
            {
                await Open(address + href);
                await Task.Delay(150);
                var seen = await Eval("(() => { const row = document.querySelector('.shell-tabs .tabs-scroll'); const cur = row?.querySelector('[aria-current=\"page\"]'); if (!cur) return 'ok'; const r = row.getBoundingClientRect(), c = cur.getBoundingClientRect(); return (c.left >= r.left - 0.5 && c.right <= r.right + 0.5 && document.documentElement.scrollWidth <= innerWidth) ? 'ok' : 'bad'; })()");
                if (seen != "ok") worst = $"{href}: the current place is cut off or the page is wider than the phone";
            }
            expect(worst.Length == 0, worst);
            await Shot("pill-current-phone");
        });

        // the phone bar with 2 to 8 places (decision 1028), written into the row as the page is read, names of different length, at 320 to 412 px: the stylesheet alone sizes them. No name is cut. Up to five share the
        // row when they fit in it (the row is filled), from six on each place is (width - 40 px) / 4.5, so the fifth is half in sight, and the row swipes; the last place can always be scrolled fully into view.
        foreach (var width in new[] { 320, 360, 375, 412 })
        {
            await SetView(width, 812);
            await Behave($"the pill of a phone at {width} px with 2 to 8 places: no name is cut, up to five share the row, from six on they swipe, the last is reachable", async expect =>
            {
                var candidates = new[] { startPath }.Concat(pageList.Paths.Select(l => SplitStatus(l)).Where(l => l.Status == 200 && l.Path.StartsWith('/') && !l.Path.Contains("{{", StringComparison.Ordinal)).Select(l => l.Path));
                var (frame, found) = await FirstShellPage(candidates, async path =>
                {
                    await Open(address + path);
                    if (await Eval("String(!!document.querySelector('.shell.topbar'))") == "true") return "topbar";
                    return await Eval("String(!!document.querySelector('.shell-tabs a.tab'))") == "true" ? "pill" : "none";
                });
                if (frame != "pill") { expect(false, "no page with the phone bar was found"); return; }
                var inject = await cdp.Send("Page.addScriptToEvaluateOnNewDocument", new JsonObject { ["source"] = """
                    document.addEventListener('readystatechange', () => {
                      const n = +(sessionStorage.getItem('walkBar') || 0);
                      if (document.readyState !== 'interactive' || !n) return;
                      const row = document.querySelector('.shell-tabs .tabs-scroll');
                      if (!row) return;
                      const names = ['Overview', 'List', 'Timeline', 'Ask the AI', 'Files', 'Notes', 'Mail', 'Calendar'];
                      const first = row.querySelector('a.tab');
                      while (row.children.length < n) row.appendChild(first.cloneNode(true));
                      while (row.children.length > n) row.lastElementChild.remove();
                      [...row.children].forEach((a, i) => { a.removeAttribute('aria-current'); a.setAttribute('href', '/walk-bar' + i); a.querySelector(':scope > span:last-child').textContent = names[i]; });
                      row.children[Math.min(2, n - 1)].setAttribute('aria-current', 'page');
                    });
                    """ });
                var bad = new List<string>();
                try
                {
                    for (var n = 2; n <= 8; n++)
                    {
                        await Eval($"sessionStorage.setItem('walkBar', '{n}')");
                        await Open(address + found);
                        await Task.Delay(300);
                        var r = await Q("""
                            (() => {
                              const row = document.querySelector('.shell-tabs .tabs-scroll'), tabs = [...row.children], inner = row.clientWidth;
                              const slots = tabs.map(a => a.getBoundingClientRect().width);
                              const need = tabs.map(a => Math.max(a.querySelector('.tab-pill').getBoundingClientRect().width, a.querySelector(':scope > span:last-child').scrollWidth) + 6);
                              const cut = tabs.filter(a => { const s = a.querySelector(':scope > span:last-child'); return s.scrollWidth > s.clientWidth; }).length;
                              row.scrollLeft = row.scrollWidth;
                              const last = tabs[tabs.length - 1].getBoundingClientRect(), rr = row.getBoundingClientRect();
                              row.scrollLeft = 0;
                              return { inner, sum: slots.reduce((a, b) => a + b, 0), each: (innerWidth - 40) / 4.5, same: slots.every(x => Math.abs(x - (innerWidth - 40) / 4.5) < 1), fits: need.reduce((a, b) => a + b, 0) <= inner + 0.5, scrolls: row.scrollWidth > row.clientWidth + 0.5, cut, reach: last.right <= rr.right + 0.5, slots: slots.map(x => Math.round(x)).join('/') };
                            })()
                            """);
                        if (r is null) { bad.Add($"{n}: no row"); continue; }
                        var fits = (bool)r["fits"]!;
                        Console.WriteLine($"bar-measure {width}px {n} places: slots {r["slots"]} = {r["sum"]} of {r["inner"]} px, fits {fits}, scrolls {r["scrolls"]}, cut {r["cut"]}, last reachable {r["reach"]}");
                        if ((int)r["cut"]! > 0) bad.Add($"{n} places: a name is cut ({r["slots"]})");
                        if (n <= 5 && fits && ((bool)r["scrolls"]! || Math.Abs((double)r["sum"]! - (double)r["inner"]!) > 1)) bad.Add($"{n} places fit but do not share the row ({r["slots"]} of {r["inner"]} px)");
                        if (n > 5 && (!(bool)r["same"]! || !(bool)r["scrolls"]!)) bad.Add($"{n} places are not {r["each"]} px each in a swiping row ({r["slots"]})");
                        if (!(bool)r["reach"]!) bad.Add($"{n} places: the last place cannot be scrolled fully into view");
                    }
                }
                finally
                {
                    await cdp.Send("Page.removeScriptToEvaluateOnNewDocument", new JsonObject { ["identifier"] = (string?)inject?["identifier"] });
                    await Eval("sessionStorage.removeItem('walkBar')");
                }
                expect(bad.Count == 0, string.Join("; ", bad));
            });
        }

        // the top bar of a phone leads with the page's name (decision 860): no logo, no app name, the name on one line that never pushes the buttons out, the same height when the page scrolls
        foreach (var width in new[] { 320, 375 })
        {
            await SetView(width, 812);
            await BehaveOwn($"the top bar of a phone at {width} px leads with the page's name, not the app, on one line, and keeps its height when the page scrolls", async expect =>
            {
                await Open(address + startPath);
                var r = await Q("""
                    (() => {
                      const h = document.querySelector('.shell-head'); if (!h || h.getBoundingClientRect().width === 0) return null;
                      const t = h.querySelector(':scope > .shell-title'), b = h.querySelector(':scope > .head-brand'), top = h.getBoundingClientRect().height;
                      window.scrollTo(0, 400);
                      const kids = [...h.children].filter(e => e.getBoundingClientRect().width > 0);
                      return { title: !!t && t.getBoundingClientRect().width > 0 && t.textContent.trim().length > 0, brand: !!b && b.getBoundingClientRect().width > 0, top, after: h.getBoundingClientRect().height,
                               one: !t || t.getBoundingClientRect().height < 30, out: kids.filter(e => e.getBoundingClientRect().right > innerWidth + 0.5).length };
                    })()
                    """);
                expect(r is not null, "the page has no top bar on a phone");
                if (r is null) return;
                expect((bool)r["title"]!, "the top bar shows no page name");
                expect(!(bool)r["brand"]!, "the top bar still shows the logo and the app name");
                expect((bool)r["one"]!, "the page name takes more than one line");
                expect((int)r["out"]! == 0, "a button of the top bar is pushed out of the screen");
                expect(Math.Abs((double)r["top"]! - (double)r["after"]!) < 0.5, $"the top bar changes its height when the page scrolls ({r["top"]} to {r["after"]} px)");
                await Shot($"topbar-{width}");
            });
        }
        await SetView(375, 812);
        await BehaveOwn("the head of a phone is a glass surface over scrolled content (a long page, scrolled down)", async expect =>
        {
            await Open(address + "/");
            await Eval("window.scrollTo(0, 600)");
            await Task.Delay(150);
            var head = await Q("""
                (() => {
                  const h = document.querySelector('.shell-head');
                  if (!h) return null;
                  const s = getComputedStyle(h), c = s.backgroundColor;
                  let a = 1;
                  if (c === 'transparent') a = 0;
                  else { const m = c.match(/\/\s*([\d.]+%?)\s*\)/) || c.match(/rgba\([^)]*,\s*([\d.]+)\s*\)/); if (m) a = m[1].endsWith('%') ? parseFloat(m[1]) / 100 : parseFloat(m[1]); }
                  return { alpha: a, blur: (s.backdropFilter || s.webkitBackdropFilter || 'none') !== 'none', top: h.getBoundingClientRect().top, stick: parseFloat(s.top) || 0, scrolled: scrollY };
                })()
                """);
            expect(head is not null, "the page has no head on a phone");
            if (head is null) return;
            expect((double)head["scrolled"]! >= 300, $"the page did not scroll (only {head["scrolled"]} px): it is not long enough to show the head over its content");
            // look 3D: the head is a floating plate that sticks a little below the window's edge (its own `top`, the gap above it), not flush with it
            expect(Math.Abs((double)head["top"]! - (double)head["stick"]!) < 1 && (double)head["stick"]! < 24, $"the head did not stay at the top of the window while scrolled (it is at {head["top"]} px, its sticky offset is {head["stick"]} px)");
            expect((double)head["alpha"]! >= 0.8, $"the head is see-through over scrolled content (background alpha {head["alpha"]}), so the app name stands on the page's text");
            // B2 has no glass: the head is the solid screen colour (alpha 1), so it needs no blur
            await Shot("head-scrolled-phone");
        });
        await SetView(1440, 900);

        // the bell stands at the top right of the page on a wide screen; the guided-setup banner above the page head keeps room for it (fixed: the bell lay over the banner's right end)
        var noBanner = new List<int>();
        // the bell and the picture of a wide screen stand in the row at the foot of the side list (decision 877): that row is what is checked
        await Behave("the profile row (picture and bell) on a wide screen does not touch the setup banner or anything in it, nor the ⋮ of the page head (900 and 1440 px)", async expect =>
        {
            foreach (var w in new[] { 900, 1440 })
            {
                await SetView(w, 900);
                await Open(address + startPath);
                var r = await Q("""
                    (() => {
                      const bell = [...document.querySelectorAll('.side .person-row, .shell-head .mb-av')].find(e => e.getBoundingClientRect().width > 0), banner = document.querySelector('.shell-main > .setup-banner');
                      if (!bell) return { bell: false, banner: !!banner };
                      const box = e => { const b = e.getBoundingClientRect(); return { l: b.left, r: b.right, t: b.top, b: b.bottom }; };
                      const hit = (x, y) => x.l < y.r && y.l < x.r && x.t < y.b && y.t < x.b;
                      const bb = box(bell), inside = !banner ? [] : [banner, ...banner.querySelectorAll('*')].filter(e => { const b = e.getBoundingClientRect(); return b.width > 0 && b.height > 0 && hit(bb, box(e)); }).map(e => e.tagName + '.' + e.className);
                      const more = [...document.querySelectorAll('.shell-main .page-head button, .shell-main .page-head [aria-haspopup]')].filter(e => hit(bb, box(e))).length;
                      return { bell: true, banner: !!banner, inside, more };
                    })()
                    """);
                expect(r?["bell"]?.GetValue<bool>() == true, $"{w} px: the page has no profile row or picture on show");
                // an app without guided steps shows no setup banner: then only the ⋮ of the page head is checked
                if (r?["banner"]?.GetValue<bool>() != true) noBanner.Add(w);
                if (r?["inside"] is not JsonArray inside) continue;
                expect(inside.Count == 0, $"{w} px: the profile row lies over the setup banner ({string.Join(", ", inside.Select(x => x?.ToString()))})");
                expect(r["more"]!.GetValue<int>() == 0, $"{w} px: the profile row lies over a button of the page head (the ⋮)");
            }
            await SetView(1440, 900);
        });
        if (noBanner.Count > 0) skippedBehaviours.Add($"Skipped in part: the profile row against the setup banner at {string.Join(" and ", noBanner)} px (the instance shows no setup banner); the ⋮ of the page head was checked.");

        await BehaveOwn("a click anywhere on a row opens the entry's own page (wide)", async expect =>
        {
            await Open(address + "/");
            var href = (string?)(await Q("document.querySelector('tbody tr.t-row td.c-title a')?.getAttribute('href') ?? null"));
            expect(href is not null, "the list has no row with a link");
            await Click("tbody tr.t-row td.c-col.t-from-m", 0);        // the cell of the creation time: not a link, not a button (decision 486: a row opens the item's own page, there is no side panel)
            expect(await Until($"location.pathname === {System.Text.Json.JsonSerializer.Serialize(href)}", 4000), $"the click on the row did not open the entry's page (address {await Eval("location.pathname + location.search")})");
            expect(await Eval("document.querySelector('b-panel') === null") == "true", "a side panel was opened");
        });

        // a dialog over the page (decision 483): the link opens the card over the list, Escape closes it, the list stays where it was
        await BehaveOwn("a link to a dialog opens it over the page with script; Escape closes it and the list stays (wide)", async expect =>
        {
            await Open(address + "/");
            await Click(".actions-dock a[href='/items/new']", 0);
            expect(await Until("document.querySelector('dialog.sheet.blocking[open]') !== null", 4000), "the dialog did not open over the list");
            expect(await Eval("location.pathname") == "/", "the dialog changed the page's address");
            expect(await Eval("document.querySelector('dialog.sheet.blocking .sheet-title')?.textContent?.trim() ?? ''") != "", "the dialog has no title");
            await Press("Escape");
            expect(await Until("document.querySelector('dialog.sheet.blocking') === null", 3000), "Escape did not close the dialog");
            expect(await Eval("location.pathname") == "/", "closing the dialog left the list");
        });

        // a dialog written as a page (DIALOG-01): Escape follows its cancel link like a click (1.4.1, the owner's kit point 6), and the foot never covers the last field (phone and wide)
        await BehaveOwn("a dialog page: Escape follows its cancel link; scrolled to the end the foot does not cover the last field (phone and wide)", async expect =>
        {
            await SetView(1100, 800);
            await Open(address + "/");
            var href = (string?)(await Q("document.querySelector('tbody tr.t-row td.c-title a')?.getAttribute('href') ?? null"));
            expect(href is not null, "the list has no row with a link");
            var edit = href + "/edit";
            await Open(address + edit);
            var back = (string?)(await Q("document.querySelector('.sheet.as-page > .sheet-head a[href]')?.getAttribute('href') ?? null"));
            expect(back is not null && await Eval("document.querySelector('.sheet.as-page .sheet-foot-end a[href]')?.getAttribute('href') ?? ''") == back, "the cross of the head and the cancel link of the foot do not lead to the same place");
            await Press("Escape");
            await Task.Delay(400);
            expect(back is not null && await Eval("location.pathname + location.search") == back, $"Escape on the edit dialog went to {await Eval("location.pathname")}, not to its cancel link {back}");
            foreach (var (w, h) in new[] { (375, 812), (1100, 700) })
            {
                await SetView(w, h);
                await Open(address + edit);
                await SheetFootClear(expect, $"the edit dialog at {w} px");
                await Open(address + "/items/new");
                await SheetFootClear(expect, $"the new dialog at {w} px");
            }
        });

        // a dialog opened from a page that has forms of its own saves to the dialog's form, not to the page under it (DialogHost.js posted to the submitter's formAction, which is the address of the page when the button has no formaction)
        await BehaveOwn("a dialog over a page with its own forms: Save posts to the dialog's form and the title changes (wide)", async expect =>
        {
            await SetView(1100, 800);
            await Open(address + "/");
            var href = (string?)(await Q("document.querySelector('tbody tr.t-row td.c-title a')?.getAttribute('href') ?? null"));
            expect(href is not null, "the list has no row with a link");
            await Open(address + href);
            // the page under the dialog has a form with the id of the dialog's form too (the card is put into the page, and form="x" finds the first #x): the host makes the card's id unique
            var formId = await Eval($"fetch({JsonSerializer.Serialize(href + "/edit")}, {{ credentials: 'same-origin' }}).then((r) => r.text()).then((t) => new DOMParser().parseFromString(t, 'text/html').querySelector('dialog.sheet form[id]')?.id ?? '')");
            expect(formId.Length > 0, "the edit dialog has no form with an id");
            await Eval($"(() => {{ const d = document.createElement('form'); d.id = {JsonSerializer.Serialize(formId)}; d.action = '/nowhere'; d.method = 'post'; d.hidden = true; document.body.prepend(d); return 'ok'; }})()");
            await Click(".actions-dock a[href$='/edit'][data-dialog]", 0);     // the page's actions stand in the dock; the head holds a hidden copy
            expect(await Until("document.querySelector('dialog.sheet.blocking[open] form [name=title]') !== null", 4000), "the edit dialog did not open over the entry's page");
            var title = "Changed in the dialog " + Environment.TickCount64;
            await Eval($"(() => {{ const f = document.querySelector('dialog.sheet.blocking[open] form [name=title]'); f.value = {JsonSerializer.Serialize(title)}; f.dispatchEvent(new Event('input', {{ bubbles: true }})); return 'ok'; }})()");
            await Click("dialog.sheet.blocking[open] .sheet-foot-end button[type=submit]", 0);
            expect(await Until($"document.body.innerText.includes({JsonSerializer.Serialize(title)}) && document.querySelector('dialog[open]') === null", 5000), "Save in the dialog did not change the title (the post went to the page under it?)");
        });

        await SetView(1440, 900);          // the dialog behaviour above leaves the window at 1100 px, where the table is too narrow for its wide columns
        await BehaveOwn("choosing rows: the explorer shows the boxes on wide, the action pill shows the count (wide)", async expect =>
        {
            // decisions 399, 424: an explorer has its boxes always (Select only on a phone), the page's action pill counts the choice (no selection bar)
            await Open(address + "/");
            expect(await Eval("getComputedStyle(document.querySelector('tbody td.c-sel')).display") != "none", "the check boxes are not visible on wide");
            await Click("tbody input.t-check", 0);
            await Click("tbody input.t-check", 1);
            expect(await Eval("document.querySelectorAll('tbody input.t-check:checked').length") == "2", "two clicks did not check two boxes");
            expect(await Until("(document.querySelector('b-pillsel .pill-sel-n')?.textContent ?? '').includes('2')", 3000), "the action pill does not show the count 2");
            expect(await Eval("document.querySelector('.selection-bar') === null") == "true", "a selection bar shows beside the action pill");
            expect(await Eval("document.querySelectorAll('tbody tr.selected').length") == "2", "the chosen rows are not marked");
            await Shot("select-wide");
            // Escape clears the choice only in Select mode (Table.js adds its key handler there); the explorer's pill takes none, so it is not checked here
        });

await BehaveOwn("the bar's button sends the chosen rows to the confirmation, a dialog over the list (decisions 483, 485)", async expect =>
        {
            await Open(address + "/");
            if (await Eval("(document.querySelector('[data-select]')?.getBoundingClientRect().height ?? 0) > 0") == "true") await Click("[data-select]");      // an explorer's boxes are always there
            await Click("tbody input.t-check", 0);
            await Click("tbody input.t-check", 2);
            var chosen = JsonNode.Parse(await Eval("JSON.stringify([...document.querySelectorAll('tbody input.t-check:checked')].map((b) => b.value).sort())"))!.AsArray().Select(n => (string)n!).ToArray();
            await Click(".action-pill b-pillsel button[name=do][value=delete]", 0);
            expect(await Until("document.querySelector('dialog.sheet.blocking[open] input[name=confirm]') !== null", 5000), $"the bar's button opened no confirm dialog (address {await Eval("location.pathname")})");
            expect(await Eval("location.pathname") == "/", "the confirm left the list page");
            var sent = JsonNode.Parse(await Eval("JSON.stringify([...document.querySelectorAll('dialog.sheet input[name=id]')].map((b) => b.value).sort())"))!.AsArray().Select(n => (string)n!).ToArray();
            expect(chosen.Length == 2 && sent.SequenceEqual(chosen), "the confirmation page does not hold exactly the chosen rows");
            expect(await Eval("document.querySelector('input[name=confirm]') !== null") == "true", "the confirmation page asks nothing (no confirm field)");
        });

        await BehaveOwn("several rows: shift and a click chooses the range, a right click on a chosen row opens the menu of the selection (wide)", async expect =>
        {
            // decision 439
            await Open(address + "/");
            if (await Eval("(document.querySelector('[data-select]')?.getBoundingClientRect().height ?? 0) > 0") == "true") await Click("[data-select]");      // an explorer's boxes are always there
            await Click("tbody input.t-check", 0);
            await Click("tbody input.t-check", 2, modifiers: 8);
            expect(await Eval("document.querySelectorAll('tbody input.t-check:checked').length") == "3", "shift and a click did not choose the three rows of the range");
            await Click("tbody tr.t-row td.c-title", 1, button: "right");
            expect(await Eval("document.querySelector('.t-bulk-menu .menu')?.getBoundingClientRect().height > 0") == "true", "a right click on a chosen row did not open the menu of the selection");
            expect(await Eval("document.querySelector('.t-bulk-menu .menu button[name=do][value=delete]')?.getAttribute('form') === document.querySelector('tbody input.t-check').getAttribute('form')") == "true", "the menu of the selection does not hold the bulk button of the selection's form");
            await Press("Escape");
            expect(await Eval("document.querySelector('.t-bulk-menu details[open]') === null") == "true", "Escape did not close the menu of the selection");
            await Click("tbody input.t-check", 1);
            await Click("tbody input.t-check", 2);
            await Click("tbody tr.t-row td.c-title", 0, button: "right");
            expect(await Eval("document.querySelector('.t-bulk-menu details[open]') === null") == "true", "with one row chosen the right click opened the menu of the selection");
            await Press("Escape");
        });

        await BehaveOwn("a right click on a table's header hides and shows a column the person may hide (wide)", async expect =>
        {
            // decision 445: the catalogue's explorer table marks its target and state columns Hideable
            await OpenCatalogWith("b-table[data-cols]");
            const string table = "b-table[data-cols]";
            expect(await Eval($"document.querySelectorAll('{table} thead th[data-col]').length >= 2") == "true", "the explorer of the catalogue has no column the person may hide");
            await Click($"{table} thead th.c-title", 0, button: "right");
            expect(await Eval("document.querySelectorAll('.t-cols-menu .menu [role=menuitemcheckbox][aria-checked=true]').length >= 2") == "true", "a right click on the header did not open the menu of the columns with a tick each");
            await Click(".t-cols-menu .menu [role=menuitemcheckbox]", 0);
            expect(await Eval($"getComputedStyle(document.querySelector('{table} thead th[data-col]')).display === 'none' && [...document.querySelectorAll('{table} tbody tr.t-row')].every((r) => getComputedStyle(r.children[[...r.closest('table').querySelectorAll('thead th')].indexOf(r.closest('table').querySelector('thead th[data-col]'))]).display === 'none')") == "true", "the column is not hidden in the header and every row");
            expect(await Eval($"[...document.querySelectorAll('{table} table')].every((t) => t.scrollWidth <= t.parentElement.clientWidth + 1)") == "true", "the table is wider than its card after a column was hidden");
            await Click($"{table} thead th.c-title", 0, button: "right");
            expect(await Eval("document.querySelector('.t-cols-menu .menu [role=menuitemcheckbox]')?.getAttribute('aria-checked')") == "false", "the hidden column has a tick in the menu");
            await Click(".t-cols-menu .menu [role=menuitemcheckbox]", 0);
            expect(await Eval($"getComputedStyle(document.querySelector('{table} thead th[data-col]')).display !== 'none'") == "true", "the column did not come back");
            await Shot("table-columns-wide");
        });

        await SetView(375, 812);
        await BehaveOwn("choosing rows on a phone: the boxes appear on two-line rows after Select", async expect =>
        {
            await Open(address + "/");
            expect(await Eval("getComputedStyle(document.querySelector('tbody td.c-sel')).display") == "none", "the check boxes are visible on a phone before Select was pressed");
            await Click("[data-select]");
            expect(await Eval("getComputedStyle(document.querySelector('tbody td.c-sel')).display") != "none", "the check boxes did not appear on a phone after Select");
            await Click("tbody input.t-check", 0);
            await Click("tbody input.t-check", 1);
            expect(await Until("(document.querySelector('b-pillsel .pill-sel-n')?.textContent ?? '').includes('2')", 3000), "the action pill does not show the count 2 on a phone");
            expect(await Eval("(() => { const b = document.querySelector('.action-pill').getBoundingClientRect(); return b.left >= 0 && b.right <= innerWidth; })()") == "true", "the action pill does not fit the phone");
            await Shot("select-phone");
            await Press("Escape");
        });

        await BehaveOwn("the desk on a phone: the home screen has icons and a dock, Back shows home and keeps the app in the overview, close all ends on home, a swipe up from the edge opens the apps", async expect =>
        {
            await Open(address + "/base/catalog/desk?live=1");
            const string desk = "document.querySelector('b-desk')";
            expect(await Eval("document.querySelectorAll('.launcher .l-fav .tl').length >= 3 && document.querySelectorAll('.launcher .l-dock .tl').length >= 1") == "true", "the home screen of a phone shows no icons or no dock");
            await Shot("desk-phone-home");
            async Task Back()
            {
                var history = await cdp.Send("Page.getNavigationHistory", new JsonObject());
                var at = (int)history!["currentIndex"]!;
                await cdp.Send("Page.navigateToHistoryEntry", new JsonObject { ["entryId"] = (int)history["entries"]![at - 1]!["id"]! });
                await Task.Delay(400);
            }
            const string calendarTile = ".launcher .l-fav a[data-frame][data-app=calendar]", mailTile = ".launcher .l-fav a[data-frame][data-app=mail]";      // two apps the demo does not have open
            await Click(calendarTile);
            expect(await Until($"{desk}.classList.contains('sw-app')"), "a tap on an app did not open it full screen");
            await Shot("desk-phone-app");
            await Back();
            expect(await Until($"!{desk}.classList.contains('sw-app')"), "Back left the app open");
            expect(await Eval("document.querySelector(\".d-work > .d-win[data-app='calendar']\") !== null") == "true", "Back closed the app: it must stay in the overview");
            expect(await Eval("location.pathname") == "/base/catalog/desk", "Back left the page");
            await Back();
            expect(await Eval("location.pathname") == "/base/catalog/desk", "Back on the home screen left the page");
            await Click(calendarTile);
            await Click("[data-switch='home']");
            await Click(mailTile);
            await Click("[data-switch='home']");
            await Click("button[popovertarget='l-recents']");
            expect(await Until($"{desk}.classList.contains('sw-cards')"), "the recents button did not open the apps");
            await Shot("desk-phone-overview");
            await Back();
            expect(await Until($"!{desk}.classList.contains('sw-cards')"), "Back did not close the overview");
            await Click("button[popovertarget='l-recents']");
            expect(await Until($"{desk}.classList.contains('sw-cards')"), "the recents button did not open the apps again");
            await Click("[data-switch='clear']");
            expect(await Until($"!{desk}.classList.contains('sw-cards') && !{desk}.classList.contains('sw-app') && {desk}.querySelectorAll('.d-work > .d-win').length === 0", 4000), "close all left the overview open or an app open");
            // a swipe up from the bottom edge opens the overview
            foreach (var (type, y) in new[] { ("mouseMoved", 805), ("mousePressed", 805), ("mouseMoved", 740), ("mouseMoved", 690), ("mouseReleased", 690) })
                await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = type, ["x"] = 187, ["y"] = y, ["button"] = type == "mouseMoved" ? "none" : "left", ["clickCount"] = type == "mouseMoved" ? 0 : 1 });
            expect(await Until($"{desk}.classList.contains('sw-cards')"), "a swipe up from the bottom edge did not open the overview");
            // a desk nobody has set up: every app on the home screen and four in the dock, never an empty screen
            await Open(address + "/base/catalog/desk?empty=1");
            expect(await Eval("document.querySelectorAll('.launcher .l-fav .tl').length >= 6 && document.querySelectorAll('.launcher .l-dock .tl').length === 4") == "true", "an empty desk shows an empty home screen on a phone");
            await Shot("desk-phone-empty");
            await SetView(375, 812, dark: true);
            await Open(address + "/base/catalog/desk?empty=1");
            await Shot("desk-phone-empty-dark");
            await SetView(375, 812);
        });

        await SetView(1440, 900);
        // the windows of the desktop snap like Windows 11 (drag to a corner, hover the maximise button for the picker of layouts)
        var pressed = false;
        async Task Mouse(string type, double x, double y)
        {
            if (type == "mousePressed") pressed = true;
            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = type, ["x"] = x, ["y"] = y, ["button"] = type != "mouseMoved" || pressed ? "left" : "none", ["buttons"] = type != "mouseReleased" && pressed || type == "mousePressed" ? 1 : 0, ["clickCount"] = type == "mouseMoved" ? 0 : 1 });
            if (type == "mouseReleased") pressed = false;
        }
        await BehaveOwn("the desk snaps a window to a quarter when it is dragged to a corner, and into a zone of the picker under the maximise button", async expect =>
        {
            await Open(address + "/base/catalog/desk");
            const string win = ".d-work > .d-win[data-app=todo]";
            expect(await Until($"document.querySelector('{win}') !== null && customElements.get('b-desk') !== undefined"), "the desk has no window of the todo app");
            await Task.Delay(500);
            expect(await Eval("[...document.querySelectorAll('.d-work > .d-win')].every((w) => getComputedStyle(w).opacity === '1' && w.getAnimations().length === 0)") == "true", "a window is still faded or moving half a second after the page was loaded (the first paint of a layout is not animated)");
            var work = await Q("(() => { const r = document.querySelector('.d-work').getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; })()");
            double wl = (double)work![0]!, wt = (double)work[1]!, ww = (double)work[2]!, wh = (double)work[3]!;
            var (bx, by) = await Center($"{win} .d-wbar b");
            await Mouse("mouseMoved", bx, by);
            await Mouse("mousePressed", bx, by);
            for (var i = 1; i <= 8; i++) { await Mouse("mouseMoved", bx + (wl + 4 - bx) * i / 8, by + (wt + 4 - by) * i / 8); await Task.Delay(30); }
            expect(await Eval("document.querySelector('.d-snap')?.classList.contains('tl') ?? false") == "true", "the preview of a quarter does not show in the corner");
            await Mouse("mouseReleased", wl + 4, wt + 4);
            expect(await Until($"document.querySelector('{win}').classList.contains('st-tl')"), "the window did not snap to the top left quarter");
            await Task.Delay(400);
            var q = await Q($"(() => {{ const r = document.querySelector('{win}').getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; }})()");
            // the work area grows when the taskbar joins the lower edge under a snapped window (decision 961): it is measured again
            var snapped = double.Parse(await Eval("document.querySelector('.d-work').getBoundingClientRect().height"), System.Globalization.CultureInfo.InvariantCulture);
            expect(snapped > wh, $"the work area did not grow under the lower taskbar ({snapped} against {wh})");
            expect(Math.Abs((double)q![2]! - ww / 2) < 3 && Math.Abs((double)q[3]! - snapped / 2) < 3, $"the quarter is not half the width and height of the work area ({q}, work area {ww} x {snapped})");
            await Shot("desk-snap-quarter");
            // the picker: the pointer rests on the maximise button, the layouts show, a click on the right third snaps the window there
            var (mx, my) = await Center($"{win} .d-wc[data-act=max]");
            await Mouse("mouseMoved", mx, my);
            expect(await Until("document.querySelector('.d-snaps') && !document.querySelector('.d-snaps').hidden", 2500), "the picker of layouts did not show under the maximise button");
            await Shot("desk-snap-picker");
            var (zx, zy) = await Center(".d-snaps button[data-zone=third3]");
            await Mouse("mouseMoved", zx, zy);
            await Mouse("mousePressed", zx, zy);
            await Mouse("mouseReleased", zx, zy);
            expect(await Until($"document.querySelector('{win}').classList.contains('st-third3')"), "a click on the right third of the picker did not snap the window there");
            expect(await Until("document.querySelector('.d-snaps').hidden"), "the picker stayed open after a zone was chosen");
            await Task.Delay(400);
            var t = await Q($"(() => {{ const r = document.querySelector('{win}').getBoundingClientRect(); return [r.left, r.width]; }})()");
            expect(Math.Abs((double)t![1]! - ww / 3) < 3 && Math.Abs((double)t[0]! - (wl + ww * 2 / 3)) < 3, $"the third is not the right third of the work area ({t})");
            // the same in the dark: a snapped window and the picker
            await SetView(1440, 900, dark: true);
            await Open(address + "/base/catalog/desk");
            await Until($"document.querySelector('{win}') !== null");
            await Task.Delay(500);
            var (dx, dy) = await Center($"{win} .d-wbar b");
            await Mouse("mouseMoved", dx, dy);
            await Mouse("mousePressed", dx, dy);
            for (var i = 1; i <= 8; i++) { await Mouse("mouseMoved", dx + (wl + 4 - dx) * i / 8, dy + (wt + 4 - dy) * i / 8); await Task.Delay(30); }
            await Mouse("mouseReleased", wl + 4, wt + 4);
            await Until($"document.querySelector('{win}').classList.contains('st-tl')");
            await Task.Delay(400);
            var (dmx, dmy) = await Center($"{win} .d-wc[data-act=max]");
            await Mouse("mouseMoved", dmx, dmy);
            await Until("document.querySelector('.d-snaps') && !document.querySelector('.d-snaps').hidden", 2500);
            await Shot("desk-snap-picker-dark");
            await SetView(1440, 900);
        });

        await BehaveOwn("an icon on the desktop wall is dragged to a free cell and keeps it after a reload", async expect =>
        {
            await Open(address + "/base/catalog/desk?save=1");
            const string icon = ".d-icons a.tl[data-app=mail]";
            expect(await Until($"document.querySelector('{icon}') !== null && document.querySelector('b-icons') !== null"), "the wall has no icon of mail");
            // the demo's two windows cover most of the wall: they are made small, so the free cells are there
            foreach (var app in new[] { "todo", "files" }) await Click($".d-work > .d-win[data-app={app}] .d-wc[data-act=min]");
            // the mouse presses the icon, carries it (Drag.js) over the cell in column 1, row 7 and lets go
            var g = await Q("(() => { const r = document.querySelector('.d-icons').getBoundingClientRect(); return [r.left, r.top]; })()");
            var (ix, iy) = await Center(icon);
            double tx = (double)g![0]! + 96 + 46, ty = (double)g[1]! + 7 * 96 + 46;
            expect(await Eval($"(() => {{ const at = document.elementFromPoint({tx.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {ty.ToString(System.Globalization.CultureInfo.InvariantCulture)}); return !at || at.closest('.d-win, .d-icons .tl') ? 'covered' : 'free'; }})()") == "free", "the cell the icon is dropped on is covered");
            refused.Clear();
            await Mouse("mouseMoved", ix, iy);
            await Mouse("mousePressed", ix, iy);
            for (var i = 1; i <= 10; i++) { await Mouse("mouseMoved", ix + (tx - ix) * i / 10, iy + (ty - iy) * i / 10); await Task.Delay(40); }
            expect(await Until("document.querySelector('.d-cell') !== null"), "no cell is marked while the icon is over a free cell");
            await Mouse("mouseReleased", tx, ty);
            expect(await Eval("location.pathname + location.search") == "/base/catalog/desk?save=1", "the drop left the page (the browser followed the icon's link)");
            // what a person sees: the icon's place on the screen, after the server answered (a refused drop reloads the page and the icon jumps back)
            await Task.Delay(1200);
            expect(refused.IsEmpty, "a request was refused: " + string.Join(", ", refused));
            var (ax, ay) = await Center(icon);
            expect(Math.Abs(ax - tx) <= 48 && Math.Abs(ay - ty) <= 48, $"the icon is not where it was dropped (dropped at {tx:0},{ty:0}, it is at {ax:0},{ay:0})");
            await Shot("desk-icon-cell");
            await Open(address + "/base/catalog/desk?save=1");
            expect(await Until($"document.querySelector('{icon}') !== null && document.querySelector('b-icons') !== null"), "the wall has no icon of mail after a reload");
            await Task.Delay(500);
            var (bx, by) = await Center(icon);
            expect(Math.Abs(bx - ax) <= 2 && Math.Abs(by - ay) <= 2, $"the icon did not stay over a reload (it was at {ax:0},{ay:0}, now at {bx:0},{by:0})");
            expect(refused.IsEmpty, "a request was refused: " + string.Join(", ", refused));
        });

        await BehaveOwn("an icon a finger lets go at the right edge of a phone's home screen stays on the page that shows, and after a reload", async expect =>
        {
            await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = true, ["maxTouchPoints"] = 5 });
            await SetView(375, 812);
            // this browser carries what the desk behaviours before it left: the wall's cells of a desktop (the icon would start on top of a widget) and the program that stood in front, which the desk draws over the home screen
            // (cookie b_front, decision 1132). Away from the desk first, so that the page left behind cannot write it again
            await Open(address + "/base/catalog?only=entry-rows");
            await cdp.Send("Network.deleteCookies", new JsonObject { ["name"] = "b_front", ["url"] = address });
            await Sql("delete from user_settings where key = 'desk.icons'");
            await Open(address + "/base/catalog/desk?save=1");
            const string tile = ".launcher .l-fav a.tl[data-app=mail]";
            expect(await Until($"document.querySelector('{tile}') !== null && document.querySelector('.launcher .l-fav.l-paged') !== null"), "the home screen has no icon of mail");
            refused.Clear();
            async Task Touch1(string type, double x, double y) =>
                await cdp.Send("Input.dispatchTouchEvent", new JsonObject { ["type"] = type, ["touchPoints"] = type == "touchEnd" ? new JsonArray() : new JsonArray(new JsonObject { ["x"] = x, ["y"] = y }) });
            var (ix, iy) = await Center(tile);
            await Touch1("touchStart", ix, iy);
            await Task.Delay(800);
            await Touch1("touchMove", 300, iy + 90);
            await Touch1("touchMove", 368, iy + 90);        // and lets go before the edge turns the page
            await Touch1("touchEnd", 368, iy + 90);
            await Task.Delay(1500);
            var (ax, ay) = await Center(tile);
            expect(ax is > 280 and < 375, $"the icon left the screen (dropped at x 368, it is at {ax:0},{ay:0})");
            await Open(address + "/base/catalog/desk?save=1");
            await Until($"document.querySelector('.launcher .l-fav.l-paged') !== null");
            await Task.Delay(500);
            var (bx, by) = await Center(tile);
            expect(Math.Abs(bx - ax) <= 8 && Math.Abs(by - ay) <= 8, $"the icon did not stay over a reload (it was at {ax:0},{ay:0}, now at {bx:0},{by:0})");
            expect(refused.IsEmpty, "a request was refused: " + string.Join(", ", refused));
            await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = false, ["maxTouchPoints"] = 1 });
            await SetView(1440, 900);
        });

        // the windows of the desk with real mouse, finger and key events (plan UI layer, step 1: what a style dump cannot see). The demo opens Files and To-Do side by side; with ?live=1 Files shows its
        // program in a frame, and the calendar is opened from its key in the taskbar as the second window with a frame, over the other two. The frames' addresses (example.com, which does not exist) are
        // answered with a small page of their own by the Fetch handler above, so each frame is a real frame. Each behaviour runs with the mouse on a wide screen and with a finger on a tablet.
        var finger = false;
        async Task Finger(bool on)
        {
            finger = on;
            await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = on, ["maxTouchPoints"] = on ? 5 : 1 });
            await SetView(on ? 1024 : 1440, on ? 768 : 900);
        }
        async Task Touched(string type, double x, double y) =>
            await cdp.Send("Input.dispatchTouchEvent", new JsonObject { ["type"] = type, ["touchPoints"] = type == "touchEnd" ? new JsonArray() : new JsonArray(new JsonObject { ["x"] = x, ["y"] = y }) });
        // the press of a drag (a finger has to rest first: a long press takes the window), its moves and its release
        async Task Down(double x, double y)
        {
            if (finger) { await Touched("touchStart", x, y); await Task.Delay(700); return; }
            await Mouse("mouseMoved", x, y);
            await Mouse("mousePressed", x, y);
        }
        async Task Slide(double x, double y) { if (finger) await Touched("touchMove", x, y); else await Mouse("mouseMoved", x, y); }
        async Task Up(double x, double y) { if (finger) await Touched("touchEnd", x, y); else await Mouse("mouseReleased", x, y); }
        // a click, or a short tap
        async Task ClickAt(double x, double y)
        {
            if (finger) { await Touched("touchStart", x, y); await Task.Delay(60); await Touched("touchEnd", x, y); await Task.Delay(400); return; }
            await Mouse("mouseMoved", x, y); await Mouse("mousePressed", x, y); await Mouse("mouseReleased", x, y); await Task.Delay(150);
        }
        async Task Hit(string selector) { var (x, y) = await Center(selector); await ClickAt(x, y); }
        // one behaviour, twice: with the mouse (wide) and with a finger (tablet)
        async Task BehaveBoth(string name, Func<Action<bool, string>, Task> steps)
        {
            await BehaveOwn(name + " (wide)", steps);
            await BehaveOwn(name + " (tablet, touch)", async expect =>
            {
                await Finger(true);
                try { await steps(expect); }
                finally { await Finger(false); }
            });
        }
        async Task DeskLive()
        {
            await FetchOn("https://*.example.com/*");
            await Open(address + "/base/catalog/desk?live=1");
            if (!await Until("customElements.get('b-desk') !== undefined && document.querySelectorAll('.d-work > .d-win iframe').length === 1 && document.querySelectorAll('.d-work > .d-win').length === 2", 5000)) throw new InvalidOperationException("the live desk does not show its two windows, one with a frame");
            await Task.Delay(800);
            var start = await DeskWins();
            if (!IsFront(start, "todo")) throw new InvalidOperationException("the demo desk does not start with the todo window in front (active: " + Active(start) + ")");
            await Hit(".d-keys a.d-dk[data-app=calendar]");
            if (!await Until("document.querySelectorAll('.d-work > .d-win iframe').length === 2 && document.querySelectorAll('.d-work > .d-win').length === 3", 5000)) throw new InvalidOperationException("the calendar did not open in a window with a frame from its key in the taskbar");
            await Task.Delay(800);
            await Eval("document.activeElement?.blur?.(); 0");
        }
        async Task<JsonNode?> DeskWins() => await Q("[...document.querySelectorAll('.d-work > .d-win')].map((w) => { const r = w.getBoundingClientRect(); return { app: w.dataset.app, focus: w.classList.contains('focus'), z: parseInt(w.style.zIndex, 10) || 0, left: r.left, top: r.top, right: r.right, bottom: r.bottom }; })");
        // a point inside the element where it is what the pointer would hit (not covered by another window, not a button or link of it); null when there is none
        async Task<(double X, double Y)?> FreePoint(string selector, string rows = "0.5, 0.3, 0.7, 0.85, 0.15")
        {
            var r = await Q($"(() => {{ const el = document.querySelector({JsonSerializer.Serialize(selector)}); if (!el) return null; const b = el.getBoundingClientRect(); for (const fy of [{rows}]) for (let fx = 0.05; fx < 1; fx += 0.05) {{ const x = b.left + b.width * fx, y = b.top + b.height * fy; const t = document.elementFromPoint(x, y); if (t && el.contains(t) && !t.closest('button, a, summary, input')) return [x, y]; }} return null; }})()");
            return r is null ? null : ((double)r[0]!, (double)r[1]!);
        }
        async Task<(double X, double Y)> TitleOf(string app) => await FreePoint($".d-work > .d-win[data-app={app}] .d-wbar") ?? throw new InvalidOperationException($"the title bar of the {app} window is covered everywhere");
        async Task<string> Rects() => await Eval("JSON.stringify([...document.querySelectorAll('.d-work > .d-win, .d-work > .d-win iframe')].map((e) => (e.dataset?.app || 'frame') + ' ' + [...Object.values(e.getBoundingClientRect().toJSON())].slice(0, 4).map(Math.round).join(',')))");
        string Active(JsonNode? wins) => string.Join(", ", wins!.AsArray().Where(w => (bool)w!["focus"]!).Select(w => (string)w!["app"]!)) is { Length: > 0 } a ? a : "none";
        // the window that is active and has the highest z-index, as the only one
        bool IsFront(JsonNode? wins, string app) => wins!.AsArray().Count(w => (bool)w!["focus"]!) == 1 && (bool)wins.AsArray().First(w => (string)w!["app"]! == app)!["focus"]! && wins.AsArray().All(w => (int)w!["z"]! <= (int)wins.AsArray().First(x => (string)x!["app"]! == app)!["z"]!);
        bool Overlap(JsonNode? wins, string one, string two)
        {
            JsonNode p = wins!.AsArray().First(w => (string)w!["app"]! == one)!, q = wins.AsArray().First(w => (string)w!["app"]! == two)!;
            return (double)p["left"]! < (double)q["right"]! && (double)q["left"]! < (double)p["right"]! && (double)p["top"]! < (double)q["bottom"]! && (double)q["top"]! < (double)p["bottom"]!;
        }

        await BehaveBoth("a window dragged by its title bar across another window's embedded app keeps following the pointer and ends where it is released, within 4 px", async expect =>
        {
            await DeskLive();
            var before = await DeskWins();
            expect(Overlap(before, "calendar", "files"), "the calendar window does not lie over the files window: " + await Rects());
            var (gx, gy) = await TitleOf("calendar");
            var moved0 = before!.AsArray().First(w => (string)w!["app"]! == "calendar")!;
            // the pointer jumps onto the frame of the files window, at a place that no other window covers
            var spot = await FreePoint(".d-work > .d-win[data-app=files] .d-wbody", "0.3, 0.15, 0.5");       // high up, so the window dragged there stays inside the work area; the body of a window behind is its frame under a shield (the first press brings the window forward)
            expect(spot is not null, "no part of the files frame is uncovered by the other windows: " + await Rects());
            if (spot is null) return;
            var (tx, ty) = spot.Value;
            expect(await Eval($"document.elementFromPoint({tx.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {ty.ToString(System.Globalization.CultureInfo.InvariantCulture)})?.closest('.d-win.live[data-app=files]') !== null") == "true", "the point over the files window is not on its embedded app");
            await Down(gx, gy);
            await Slide(gx - 12, gy + 12);                 // over the slop: the drag starts
            await Slide(tx, ty);                           // one jump onto the frame: nothing of the window is under the pointer yet
            await Task.Delay(200);
            double Off(JsonNode? w, string k, double from) => (double)w!.AsArray().First(x => (string)x!["app"]! == "calendar")![k]! - from;
            var mid = await DeskWins();
            expect(Math.Abs(Off(mid, "left", (double)moved0["left"]!) - (tx - gx)) <= 4 && Math.Abs(Off(mid, "top", (double)moved0["top"]!) - (ty - gy)) <= 4,
                $"the window did not follow the pointer onto the frame (moved {Off(mid, "left", (double)moved0["left"]!):0}, {Off(mid, "top", (double)moved0["top"]!):0} px for a pointer that moved {tx - gx:0}, {ty - gy:0})");
            // on along the frame, then released there
            double fx = tx, fy = ty;
            for (var i = 1; i <= 4; i++) { fx = tx + i * 6; fy = ty + i * 8; await Slide(fx, fy); await Task.Delay(40); }
            await Up(fx, fy);
            await Task.Delay(500);
            var end = await DeskWins();
            expect(Math.Abs(Off(end, "left", (double)moved0["left"]!) - (fx - gx)) <= 4 && Math.Abs(Off(end, "top", (double)moved0["top"]!) - (fy - gy)) <= 4,
                $"the window does not end where it was released (moved {Off(end, "left", (double)moved0["left"]!):0}, {Off(end, "top", (double)moved0["top"]!):0} px for a pointer that moved {fx - gx:0}, {fy - gy:0})");
            expect(await Eval("document.querySelector('b-desk').classList.contains('dragging') || document.querySelector('.d-win.moving') !== null") == "false", "the desk is still in a drag after the release");
            await Shot("desk-drag-over-frame" + (finger ? "-touch" : ""));
            await FetchOff();
        });

        await BehaveBoth("a click into a window makes it the active one and brings it to the front: its title bar, its own content", async expect =>
        {
            await DeskLive();
            var w = await DeskWins();
            expect(IsFront(w, "calendar"), "the window opened from the taskbar is not in front (active: " + Active(w) + ")");
            // the title bar of a window at the back
            var (bx, by) = await TitleOf("files");
            await ClickAt(bx, by);
            w = await DeskWins();
            expect(IsFront(w, "files"), "a click on the title bar of the files window did not make it the active window in front (active: " + Active(w) + ")");
            // the content of a window whose body is text (todo), at a place that no window in front covers
            var text = await FreePoint(".d-work > .d-win[data-app=todo] .d-wbody");
            expect(text is not null, "no part of the todo window's content is uncovered: " + await Rects());
            if (text is { } t) { await ClickAt(t.X, t.Y); w = await DeskWins(); expect(IsFront(w, "todo"), "a click into the content of the todo window did not make it the active window in front (active: " + Active(w) + ")"); }
            await FetchOff();
        });

        await BehaveBoth("a click into an embedded app's frame makes its window the active one and brings it to the front", async expect =>
        {
            await DeskLive();
            var inFrame = await FreePoint(".d-work > .d-win[data-app=files] .d-wbody");
            expect(inFrame is not null, "no part of the files frame is uncovered: " + await Rects());
            if (inFrame is { } f)
            {
                var w = await DeskWins();
                expect(!IsFront(w, "files") && Overlap(w, "calendar", "files"), "the files window is in front before the click, or no window lies over it");
                await ClickAt(f.X, f.Y);
                w = await DeskWins();
                expect(IsFront(w, "files"), "a click into the frame of the files window did not make it the active window in front (active: " + Active(w) + ")");
            }
            await FetchOff();
        });

        await BehaveBoth("with a window active, Tab keeps the keyboard focus inside that window", async expect =>
        {
            await DeskLive();
            var (bx, by) = await TitleOf("todo");
            await ClickAt(bx, by);
            var where = new List<string>();
            var left = -1;
            for (var i = 1; i <= 16; i++)
            {
                await Press("Tab");
                var at = await Eval("(() => { const a = document.activeElement; if (!a || a === document.body) return 'the page'; const w = a.closest('.d-win'); return (w ? w.dataset.app : 'outside the windows') + ' ' + a.localName + (a.className && typeof a.className === 'string' ? '.' + a.className.split(' ')[0] : ''); })()");
                where.Add(at);
                if (left < 0 && !at.StartsWith("todo ", StringComparison.Ordinal)) left = i;
            }
            expect(left < 0, $"Tab number {left} moved the focus out of the todo window; the first 16 stops: {string.Join(" > ", where)}");
            await FetchOff();
        });

        await BehaveBoth("closing the active window gives the focus to the window below", async expect =>
        {
            await DeskLive();
            var (bx, by) = await TitleOf("todo");
            await ClickAt(bx, by);
            var w = await DeskWins();
            var below = w!.AsArray().Where(x => (string)x!["app"]! != "todo").OrderByDescending(x => (int)x!["z"]!).Select(x => (string)x!["app"]!).First();
            await Hit(".d-work > .d-win[data-app=todo] .d-wc[data-act=close]");
            await Task.Delay(300);
            w = await DeskWins();
            var faults = new List<string>();
            if (w!.AsArray().Count != 2) faults.Add($"the window was not closed ({w.AsArray().Count} windows left)");
            if (!IsFront(w, below)) faults.Add($"the window below ({below}) is not the active one in front (active: {Active(w)})");
            var key = await Eval($"(() => {{ const a = document.activeElement, w = a?.closest?.('.d-win'); return w && w.dataset.app === {JsonSerializer.Serialize(below)} ? 'inside' : (a && a !== document.body ? 'elsewhere: ' + a.localName : 'on the page'); }})()");
            if (key != "inside") faults.Add($"the keyboard focus is not in the window below ({key})");
            expect(faults.Count == 0, string.Join("; ", faults));
            await FetchOff();
        });

        // ---- the taskbar that joins the lower edge (decision 961, DeskFlush.css) ----
        const string todoWin = ".d-work > .d-win[data-app=todo]";
        async Task<JsonNode> TaskBar() => (await Q("(() => { const d = document.querySelector('.d-desk > .d-dock'), r = d.getBoundingClientRect(); return { left: r.left, right: document.documentElement.clientWidth - r.right, bottom: innerHeight - r.bottom, top: r.top, height: r.height, radius: getComputedStyle(d).borderTopLeftRadius, pictures: [...d.querySelectorAll('.ico')].map((i) => { const b = i.getBoundingClientRect(); return Math.round(b.width) + 'x' + Math.round(b.height); }).join(' ') }; })()"))!;
        // the bar and the window move there: wait out their glide
        async Task Flush(Action<bool, string> expect, JsonNode floating, string when)
        {
            await Task.Delay(700);
            var bar = await TaskBar();
            expect(Math.Abs((double)bar["left"]!) < 0.6 && Math.Abs((double)bar["right"]!) < 0.6 && Math.Abs((double)bar["bottom"]!) < 0.6, $"{when}: the bar does not join the lower edge ({bar.ToJsonString()})");
            expect((string)bar["radius"]! == "0px", $"{when}: the bar is not square (radius {bar["radius"]})");
            expect((double)bar["height"]! < (double)floating["height"]! - 1, $"{when}: the bar is not lower than before ({bar["height"]} against {floating["height"]})");
            expect((string)bar["pictures"]! == (string)floating["pictures"]!, $"{when}: the pictures in the bar changed their size ({bar["pictures"]} against {floating["pictures"]})");
            var gap = double.Parse(await Eval($"document.querySelector('{todoWin}').getBoundingClientRect().bottom"), System.Globalization.CultureInfo.InvariantCulture) - (double)bar["top"]!;
            expect(Math.Abs(gap) <= 1, $"{when}: the window's lower edge does not touch the bar ({gap:0.0} px)");
        }
        async Task Floats(Action<bool, string> expect, JsonNode floating, string when)
        {
            await Task.Delay(700);
            var bar = await TaskBar();
            expect(new[] { "left", "right", "bottom", "height" }.All(k => Math.Abs((double)bar[k]! - (double)floating[k]!) < 0.6) && (string)bar["radius"]! == (string)floating["radius"]!, $"{when}: the bar does not float again as before ({bar.ToJsonString()} against {floating.ToJsonString()})");
            expect((string)bar["pictures"]! == (string)floating["pictures"]!, $"{when}: the pictures in the bar changed their size ({bar["pictures"]} against {floating["pictures"]})");
        }
        async Task<JsonNode> FloatingDesk(Action<bool, string> expect)
        {
            await Open(address + "/base/catalog/desk");
            if (!await Until($"customElements.get('b-desk') !== undefined && document.querySelector('{todoWin}') !== null", 5000)) throw new InvalidOperationException("the desk has no window of the todo app");
            await Task.Delay(800);
            var bar = await TaskBar();
            expect((double)bar["left"]! > 1 && (double)bar["right"]! > 1 && (double)bar["bottom"]! > 1 && (string)bar["radius"]! != "0px" && ((string)bar["pictures"]!).Length > 0, $"the bar does not float on the desk as it starts ({bar.ToJsonString()})");
            return bar;
        }
        // the title bar is dragged to the left edge of the work area, half way down
        async Task SnapLeft(Action<bool, string> expect)
        {
            var work = await Q("(() => { const r = document.querySelector('.d-work').getBoundingClientRect(); return [r.left, r.top, r.height]; })()");
            var (bx, by) = await Center($"{todoWin} .d-wbar b");
            double x = (double)work![0]! + 4, y = (double)work[1]! + (double)work[2]! / 2;
            await Down(bx, by);
            for (var i = 1; i <= 8; i++) { await Slide(bx + (x - bx) * i / 8, by + (y - by) * i / 8); await Task.Delay(30); }
            await Up(x, y);
            expect(await Until($"document.querySelector('{todoWin}').classList.contains('st-left')"), "the window did not snap to the left half");
        }

        await BehaveOwn("the taskbar joins the lower edge while a window is large or snapped, and floats again when the window is made small, minimised or closed (wide)", async expect =>
        {
            var floating = await FloatingDesk(expect);
            await Hit($"{todoWin} .d-wc[data-act=max]");
            await Mouse("mouseMoved", 5, 5);
            await Flush(expect, floating, "maximised by the button");
            await Shot("desk-bar-flush-max");
            await Hit($"{todoWin} .d-wc[data-act=max]");
            await Mouse("mouseMoved", 5, 5);
            await Floats(expect, floating, "made small again");
            var (bx, by) = await Center($"{todoWin} .d-wbar b");
            await Mouse("mouseMoved", bx, by);
            foreach (var clicks in new[] { 1, 2 })
                foreach (var type in new[] { "mousePressed", "mouseReleased" })
                    await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = type, ["x"] = bx, ["y"] = by, ["button"] = "left", ["buttons"] = type == "mousePressed" ? 1 : 0, ["clickCount"] = clicks });
            expect(await Until($"document.querySelector('{todoWin}').classList.contains('st-max')"), "a double click on the title bar did not maximise the window");
            await Flush(expect, floating, "maximised by a double click on the title bar");
            await Hit($"{todoWin} .d-wc[data-act=min]");
            await Mouse("mouseMoved", 5, 5);
            await Floats(expect, floating, "minimised");
            // pressed in the taskbar, the window comes back as it went: large
            await Hit(".d-keys a.d-dk[data-app=todo]");
            await Mouse("mouseMoved", 5, 5);
            expect(await Until($"document.querySelector('{todoWin}').classList.contains('st-max')"), "the window that was minimised while large did not come back large from its key in the taskbar");
            await Flush(expect, floating, "back from the taskbar");
            await Hit($"{todoWin} .d-wc[data-act=max]");
            await Mouse("mouseMoved", 5, 5);
            await Floats(expect, floating, "made small after it came back");
            await SnapLeft(expect);
            await Flush(expect, floating, "snapped to the left edge");
            await Shot("desk-bar-flush-left");
            await Hit($"{todoWin} .d-wc[data-act=close]");
            await Mouse("mouseMoved", 5, 5);
            await Floats(expect, floating, "closed");
        });

        await BehaveOwn("a finger drags a window to the left edge: it snaps, the taskbar joins the lower edge, and floats again when the window is closed (tablet, touch)", async expect =>
        {
            await Finger(true);
            try
            {
                var floating = await FloatingDesk(expect);
                await SnapLeft(expect);
                await Flush(expect, floating, "snapped by a finger");
                await Shot("desk-bar-flush-touch");
                await Hit($"{todoWin} .d-wc[data-act=close]");
                await Floats(expect, floating, "closed");
            }
            finally { await Finger(false); }
        });

        await Behave("the title of a flush card is seen above the card, not clipped by it (21 Dec: a card with a table lost its title and its link)", async expect =>
        {
            await OpenCatalogWith("#c-card .card.flush > .ct");
            var r = await Q("(() => { const t = document.querySelector('#c-card .card.flush > .ct'); if (!t) return null; t.scrollIntoView({ block: 'center' }); const w = document.createRange(); w.selectNodeContents(t); const b = w.getBoundingClientRect(); const at = document.elementFromPoint(b.left + b.width / 2, b.top + b.height / 2); return { seen: b.height > 0 && at !== null && t.contains(at) }; })()");
            expect(r is not null, "the catalogue has no flush card with a title");
            if (r is not null) expect((bool)r["seen"]!, "the title of the flush card is clipped or covered");
        });
        await Behave("dropdown with search: same room, filter as you type, arrows, Enter, Escape, nothing found (wide)", async expect =>
        {
            // the months, by name: any list from eight choices on has a search (decision 1062), so the first one on the page may be another
            await OpenCatalogWith("b-dropdown[data-search]:has(select[name=month])");
            const string dd = "b-dropdown[data-search]:has(select[name=month])";
            expect(await Eval($"document.querySelector('{dd} .dd-button') !== null") == "true", "no dropdown button was made over the select");
            var room = await Q($"(() => {{ const a = document.querySelector('{dd} select').getBoundingClientRect(), b = document.querySelector('{dd} .dd-button').getBoundingClientRect(); return [a.width, a.height, b.width, b.height]; }})()");
            expect(Math.Abs((double)room![0]! - (double)room[2]!) < 1.5 && Math.Abs((double)room[1]! - (double)room[3]!) < 1.5, $"the button is not the size of the select ({room})");
            expect(await Eval($"document.querySelector('{dd} .dd-value').textContent") == "June", "the button does not show the chosen month");
            await Click($"{dd} .dd-button");
            expect(await Eval("document.querySelector('.dd-list [role=listbox]') !== null && document.querySelectorAll('.dd-list [role=option]').length === 12") == "true", "the list does not have 12 options with the roles listbox and option");
            expect(await Eval("document.activeElement.matches('.dd-search input')") == "true", "the search field has no focus when the list opens");
            await Shot("dropdown-wide");
            await Type("ju");
            expect(await Eval("document.querySelectorAll('.dd-option:not([hidden])').length") == "2", "typing 'ju' does not leave exactly June and July");
            await Press("ArrowDown");
            await Press("Enter");
            expect(await Eval($"document.querySelector('{dd} select').value") == "7" && await Eval($"document.querySelector('{dd} .dd-value').textContent") == "July", "Enter did not choose July (select and button)");
            expect(await Eval("document.querySelector('.dd-list') === null") == "true" && await Eval("document.activeElement.classList.contains('dd-button')") == "true", "the list did not close and give the focus back to the button");
            await Click($"{dd} .dd-button");
            await Type("zzz");
            expect(await Eval("document.querySelector('.dd-none') !== null && !document.querySelector('.dd-none').hidden") == "true", "no 'nothing found' line for a search without a hit");
            await Press("Escape");
            expect(await Eval("document.querySelector('.dd-list') === null") == "true" && await Eval($"document.querySelector('{dd} select').value") == "7", "Escape did not close the list and keep the value");
            expect(await Eval("document.activeElement.classList.contains('dd-button')") == "true", "Escape did not give the focus back to the button");
            // the select is still the form's value: it holds the value the script set
            expect(await Eval($"new FormData(document.querySelector('{dd} select').form).get('month')") == "7", "the form does not post the chosen month");
        });

        await Behave("dropdown without search: type-ahead opens the list and jumps (wide)", async expect =>
        {
            // the "View" dropdown of the Parts with script (the filter strip's dropdowns come first on other pages and have other entries)
            await OpenCatalogWith("b-dropdown:not([data-search]):has(select[name=view])");
            const string dd = "b-dropdown:not([data-search]):has(select[name=view])";
            await Eval($"document.querySelector('{dd} .dd-button').focus()");
            await Type("t");
            expect(await Eval("document.querySelector('.dd-list') !== null") == "true", "a letter did not open the list");
            expect(await Eval("document.querySelector('.dd-option.active .dd-label')?.textContent") == "Tiles", "type-ahead did not move to the entry that starts with the letter");
            await Press("Enter");
            expect(await Eval($"document.querySelector('{dd} select').value") == "grid", "Enter did not choose the entry type-ahead found");
        });

        await SetView(375, 812);
        await Behave("dropdown on a phone is a sheet from below with a scrim", async expect =>
        {
            await OpenCatalogWith("b-dropdown[data-search]:has(select[name=month])");
            await Click("b-dropdown[data-search]:has(select[name=month]) .dd-button");
            // the sheet slides up 24 px (sheet-in); under load it was measured mid-slide, 2 px below the edge, so wait for it to rest
            await Eval("Promise.all((document.querySelector('.dd-list')?.getAnimations() ?? []).map(a => a.finished)).then(() => 1)");
            var sheet = await Q("(() => { const l = document.querySelector('.dd-list'); if (!l) return null; const b = l.getBoundingClientRect(); return [getComputedStyle(l).position, b.bottom, innerHeight, b.width, innerWidth, document.querySelector('.dd-scrim') !== null, !!l.querySelector('.dd-title')]; })()");
            expect(sheet is not null, "the list did not open");
            expect((string)sheet![0]! == "fixed" && Math.Abs((double)sheet[1]! - (double)sheet[2]!) < 2 && Math.Abs((double)sheet[3]! - (double)sheet[4]!) < 2, $"the list is not a sheet at the bottom of the window ({sheet})");
            expect((bool)sheet[5]! && (bool)sheet[6]!, "the sheet has no scrim or no title");
            await Shot("dropdown-phone");
            await Press("Escape");
        });

        await SetView(1440, 900);
        // the card of the person's own colour is where the app has put it: on a settings page of its own, or on the base's page /settings/appearance. It is looked for among the pages this walk visited;
        // an app whose pages list holds none of them skips the behaviour, and the summary names that (it is no fault of the app)
        string? appearance = null;
        foreach (var candidate in walkedPages.Where(p => p == "/settings" || p.StartsWith("/settings/", StringComparison.Ordinal)).Take(6))
        {
            await Open(address + candidate);
            if (await Eval("!!document.querySelector('input[name=accent]')") == "true") { appearance = candidate; break; }
        }
        if (appearance is null) skippedBehaviours.Add("Skipped: the behaviour of the colour swatches (no page of the pages walked under /settings holds the appearance card; /settings/appearance is the base's own page: put it in scripts/walkthrough-pages.txt, or the card on a settings page of the menu).");
        else await Behave("the colour of a swatch shows at once on the page, the app's own colour takes it away, the free colour follows the picker", async expect =>
        {
            await Open(address + appearance);
            string Accent() => "document.documentElement.style.getPropertyValue('--accent-person')";
            await Click("input[name=accent][value='#2e7d32']");
            expect(await Eval(Accent()) == "#2e7d32", "choosing a swatch did not set --accent-person");
            await Click("input[name=accent][value='']");
            expect(await Eval(Accent()) == "", "choosing the app's colour did not take --accent-person away");
            // the device's own picker cannot be opened by a script: its answer is what is simulated (the value changes and an input event follows)
            await Eval("(() => { const c = document.querySelector('input[name=accent_custom]'); c.value = '#aa11bb'; c.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()");
            expect(await Eval(Accent()) == "#aa11bb" && await Eval("document.querySelectorAll('input[name=accent]:checked').length") == "0", "the free colour did not show at once or left a swatch chosen");
            await Click("input[name=accent][value='#1e6fd9']");
            expect(await Eval(Accent()) == "#1e6fd9" && await Eval("document.querySelector('input[name=accent_custom]').value") == await Eval("document.querySelector('input[name=accent_custom_was]').value"), "a swatch chosen after the free colour did not put the free colour back");
            expect(await Eval("location.pathname") == appearance.Split('?')[0], "choosing a colour left the page");
            await Click("input[name=accent][value='']");        // the test account keeps the app's colour for the pictures that follow
        });

        // ---- step 7b: the chart, the day list, the category picker and the file drop of the catalogue (the live feed needs a stream of an app; its markup is tested, not walked) ----
        // ---- the media parts on the catalogue's demo page (decision 924) ----
        await BehaveOwn("media hero: the arrows go one slide on, round in a circle and the way they point, also from the last to the first; three fast clicks land three slides on; a finger too; it stays where it came to and the page keeps its place (wide)", async expect =>
        {
            await SetView(1440, 900);
            await Open(address + "/base/catalog/media");
            const string shown = "[...document.querySelectorAll('.hero-slides > li')].findIndex((li) => Math.abs(li.getBoundingClientRect().left - document.querySelector('.hero-slides').getBoundingClientRect().left) < 2)";
            const string dot = "[...document.querySelectorAll('.hero-dot')].findIndex((d) => d.getAttribute('aria-current') === 'true')";
            const string next = ".hero-controls > a:last-child", back = ".hero-controls > a:first-child";
            if (!await Until("customElements.get('b-hero') !== undefined && document.querySelectorAll('.hero-slides > li').length === 4")) { expect(false, "the hero of four slides is not there"); return; }
            // watches how the slide that is left moves: to the left for "next", to the right for "previous", in every frame
            async Task<double> Way(string arrow)
            {
                await Eval($"(() => {{ const from = document.querySelectorAll('.hero-slides > li')[{shown}], at = from.getBoundingClientRect().left; window.__way = 0; const look = () => {{ const d = from.getBoundingClientRect().left - at; if (Math.abs(d) > 4 && window.__way === 0) window.__way = Math.sign(d); if (window.__way === 0) requestAnimationFrame(look); }}; requestAnimationFrame(look); return 1; }})()");
                await Click(arrow);
                return await Until("window.__way !== 0") ? double.Parse(await Eval("window.__way"), System.Globalization.CultureInfo.InvariantCulture) : 0;
            }
            for (var i = 1; i <= 5; i++)
            {
                expect(await Way(next) == -1, $"'next' number {i} did not move the slides to the left");
                expect(await Until($"{shown} === {i % 4} && {dot} === {i % 4}"), $"'next' number {i} did not end on slide {i % 4 + 1}");
                await Task.Delay(200);
            }
            for (var i = 0; i >= -2; i--)
            {
                expect(await Way(back) == 1, $"'previous' to slide {(i + 4) % 4 + 1} did not move the slides to the right");
                expect(await Until($"{shown} === {(i + 4) % 4}"), $"'previous' did not end on slide {(i + 4) % 4 + 1}");
                await Task.Delay(200);
            }
            await Eval($"(() => {{ const a = document.querySelector('{next}'); a.click(); a.click(); a.click(); return 1; }})()");       // from slide 3: 4, 1, 2
            expect(await Until($"{shown} === 1 && {dot} === 1"), "three fast clicks did not land three slides on");
            expect(await Eval("scrollY === 0 && location.hash === ''") == "true", "the page or its address moved with the arrows");
            // Click first centres what it clicks, which may scroll the page by itself (the dots stand under the middle of this window): the dot must not move the page on from there
            await Center(".hero-dot", 3);
            var scrolled = await Eval("scrollY");
            await Click(".hero-dot", 3);
            expect(await Until($"{shown} === 3 && {dot} === 3"), "the last dot did not lead to the last slide");
            expect(await Eval($"scrollY === {scrolled} && location.hash === ''") == "true", "the page or its address moved with the hero");
            await Task.Delay(1500);
            expect(await Eval($"{shown} === 3 && {dot} === 3") == "true", "the hero did not stay on the slide it had come to");
            // a finger: from the last slide on to the first, and back again
            async Task Swipe(int way)
            {
                async Task Touch(string type, double x) => await cdp.Send("Input.dispatchTouchEvent", new JsonObject { ["type"] = type, ["touchPoints"] = type == "touchEnd" ? new JsonArray() : new JsonArray(new JsonObject { ["x"] = x, ["y"] = 230 }) });
                await Touch("touchStart", 800);
                for (var i = 1; i <= 10; i++) { await Touch("touchMove", 800 - way * i * 45); await Task.Delay(16); }
                await Touch("touchEnd", 0);
            }
            await Swipe(1);
            expect(await Until($"{shown} === 0 && {dot} === 0"), "a swipe on from the last slide did not come to the first");
            await Task.Delay(1500);
            expect(await Eval($"{shown} === 0") == "true", "the hero did not stay on the slide the finger brought");
            await Swipe(-1);
            expect(await Until($"{shown} === 3 && {dot} === 3"), "a swipe back from the first slide did not come to the last");
            await SetView(700, 900);
            await Task.Delay(400);
            expect(await Until($"{shown} === 3 && {dot} === 3"), "another width of the window changed the slide");
        });

        await BehaveOwn("media size: the slider changes every card live, keeps the size in the cookie, and the next page is written with it (wide)", async expect =>
        {
            await SetView(1440, 900);
            await Open(address + "/base/catalog/media?size=5");       // the address of before: a step from 1 to 7
            const string width = "document.querySelector('.media-scroll .media-list > li').getBoundingClientRect().width";
            expect(await Eval("document.getElementById('media-view-size').value") == "53", "the old address size=5 is not the size 53");
            var before = double.Parse(await Eval(width), System.Globalization.CultureInfo.InvariantCulture);
            await Eval("(() => { window.__same = 1; const s = document.getElementById('media-view-size'); s.value = 90; s.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()");
            await Until($"{width} > {before.ToString(System.Globalization.CultureInfo.InvariantCulture)} + 60");        // the slider writes once per frame
            var after = double.Parse(await Eval(width), System.Globalization.CultureInfo.InvariantCulture);
            expect(after > before + 60, $"the cards did not grow while the slider moved ({before:0} to {after:0} px)");
            await Eval("(() => { document.getElementById('media-view-size').dispatchEvent(new Event('change', { bubbles: true })); return 1; })()");
            expect(await Eval("window.__same === 1 && location.search === '' && document.cookie.includes('media_zoom=90')") == "true", "the size is not in the cookie, or the address still names the old one, or the page was loaded again");
            await Open(address + "/base/catalog/media");
            expect(await Eval("document.querySelector('.media-row').classList.contains('pt-9') && document.getElementById('media-view-size').value === '90' && document.documentElement.style.getPropertyValue('--media-size') === ''") == "true", "the server did not write the kept size into the page");
            expect(Math.Abs(double.Parse(await Eval(width), System.Globalization.CultureInfo.InvariantCulture) - after) < 1, "the cards are not as wide after loading as they were");
            await Eval("(() => { document.cookie = 'media_zoom=; Path=/; Max-Age=0'; return 1; })()");
        });

        await Behave("chart: the tip with every value follows the pointer and the keys, and goes away (wide)", async expect =>
        {
            await OpenCatalogWith("#c-chart-with-legend");
            expect(await Eval("document.querySelector('#c-chart-with-legend .ch-layers .ch-layer') !== null") == "true", "the server drew no layer");
            await Eval("document.querySelector('#c-chart-with-legend').scrollIntoView()");
            await Eval("(() => { const p = document.querySelector('#c-chart-with-legend b-chart .ch-plot'), r = p.getBoundingClientRect(); p.dispatchEvent(new PointerEvent('pointermove', { bubbles: true, clientX: r.left + r.width / 2, clientY: r.top + 20, pointerType: 'mouse' })); return 1; })()");
            expect(await Eval("document.querySelector('#c-chart-with-legend .ch-tip') && !document.querySelector('#c-chart-with-legend .ch-tip').hidden") == "true", "the tip did not show on pointer move");
            expect(await Eval("document.querySelectorAll('#c-chart-with-legend .ch-tip .ch-tip-row').length") == "5", "the tip has not four series and the total");
            await Shot("chart-tip");
            await Eval("document.querySelector('#c-chart-with-legend b-chart .ch-plot').dispatchEvent(new PointerEvent('pointerleave', { bubbles: true, pointerType: 'mouse' }))");
            expect(await Eval("document.querySelector('#c-chart-with-legend .ch-tip').hidden") == "true", "the tip stayed after the pointer left");
            await Eval("document.querySelector('#c-chart-with-legend b-chart .ch-plot').focus()");
            await Press("ArrowLeft");
            expect(await Eval("document.querySelector('#c-chart-with-legend .ch-tip').hidden") == "false", "the arrow key did not show the tip");
        });

        await Behave("chart: the legend keys are buttons that hide and show a layer, the scale and the table stay (wide)", async expect =>
        {
            await OpenCatalogWith("#c-chart-with-legend");
            // the script makes the keys buttons after the page loaded: wait for it, a busy machine is slow (the AI app's check, 13 Dec)
            expect(await Until("document.querySelectorAll('#c-chart-with-legend .ch-legend .ch-key[aria-pressed=true]').length === 4", 8000), "the four legend keys are not buttons that are pressed");
            var scale = await Eval("[...document.querySelectorAll('#c-chart-with-legend .ch-y span')].map((s) => s.textContent).join('|')");
            var cells = await Eval("document.querySelectorAll('#c-chart-with-legend table.ch-data td').length.toString()");
            var plot = await Eval("Math.round(document.querySelector('#c-chart-with-legend .ch-plot').getBoundingClientRect().height).toString()");
            // the keys are made buttons by the script after the load; on a busy runner a click that came before its listener was lost (one app a night, 20 Dec):
            // the click is given once more when the first changed nothing, and the key must then be unpressed
            const string key1 = "document.querySelectorAll('#c-chart-with-legend .ch-legend .ch-key')[1].getAttribute('aria-pressed') === 'false'";
            await Click("#c-chart-with-legend .ch-legend .ch-key", 1);
            if (!await Until(key1, 1500)) await Click("#c-chart-with-legend .ch-legend .ch-key", 1);
            expect(await Until(key1, 2000), "the key is not unpressed after a click");
            expect(await Eval("getComputedStyle(document.querySelector('#c-chart-with-legend .ch-layer[data-k=\"1\"]')).display") == "none", "the layer is still drawn");
            expect(await Eval("document.querySelectorAll('#c-chart-with-legend .ch-layer').length - [...document.querySelectorAll('#c-chart-with-legend .ch-layer')].filter((l) => getComputedStyle(l).display === 'none').length") == "3", "more than one layer is hidden");
            expect(await Eval("[...document.querySelectorAll('#c-chart-with-legend .ch-y span')].map((s) => s.textContent).join('|')") == scale, "the scale changed when a layer was hidden");
            expect(await Eval("document.querySelectorAll('#c-chart-with-legend table.ch-data td').length.toString()") == cells, "the table lost cells");
            expect(await Eval("Math.round(document.querySelector('#c-chart-with-legend .ch-plot').getBoundingClientRect().height).toString()") == plot, "the plot changed its height");
            // decision 534: the layers that stay are stacked again from 0: layer 2 now starts (first point) at the height of layers 0 and 2 together, layer 0 did not move
            // a layer is a plate: its face starts below the first point by the round shoulder (data-r of the chart)
            var top0 = "(l) => Math.round((Number(l.querySelector('.ch-face').getAttribute('d').match(/^M[\\d.\\-]+ ([\\d.\\-]+)/)[1]) - Number(document.querySelector('#c-chart-with-legend svg.ch-svg').dataset.r)) * 100) / 100";
            var want = await Eval("(() => { const v = (k) => document.querySelector('#c-chart-with-legend .ch-layer[data-k=\"' + k + '\"] .ch-face').dataset.v.split(',').map(Number)[0], top = Number(document.querySelector('#c-chart-with-legend svg.ch-svg').dataset.top); return String(Math.round((100 - (v(0) + v(2)) / top * 100) * 100) / 100); })()");
            var got = await Eval("String((" + top0 + ")(document.querySelector('#c-chart-with-legend .ch-layer[data-k=\"2\"]')))");
            expect(got == want, "after hiding key 1 the top of layer 2 at the first point is " + got + ", it should be " + want + " (the rest must sit on 0 with no gap)");
            var keep = await Eval("String(Math.round((100 - Number(document.querySelector('#c-chart-with-legend .ch-layer[data-k=\"0\"] .ch-face').dataset.v.split(',')[0]) / Number(document.querySelector('#c-chart-with-legend svg.ch-svg').dataset.top) * 100) * 100) / 100 == (" + top0 + ")(document.querySelector('#c-chart-with-legend .ch-layer[data-k=\"0\"]')))");
            expect(keep == "true", "the layer under the hidden one moved");
            await Shot("chart-legend-off");
            // a second click shows the layer again
            await Click("#c-chart-with-legend .ch-legend .ch-key", 1);
            expect(await Eval("getComputedStyle(document.querySelector('#c-chart-with-legend .ch-layer[data-k=\"1\"]')).display") != "none", "a second click did not show the layer again");
            var back = await Eval("String((" + top0 + ")(document.querySelector('#c-chart-with-legend .ch-layer[data-k=\"2\"]')))");
            expect(back != want, "showing the layer again did not stack the layers above it back");
            // the same element the server wrote works as a button (878): it says so, the keyboard reaches it, Enter and Space press it
            expect(await Eval("(() => { const k = document.querySelector('#c-chart-with-legend .ch-legend .ch-key'); return k.getAttribute('role') + ' ' + k.tabIndex; })()") == "button 0", "a legend key does not say that it is a button, or the keyboard does not reach it");
            foreach (var key in new[] { "Enter", " " })
            {
                await Eval("void document.querySelectorAll('#c-chart-with-legend .ch-legend .ch-key')[1].focus()");
                await Press(key);
                expect(await Until(key1, 2000), $"the key '{key}' does not hide the layer");
                await Click("#c-chart-with-legend .ch-legend .ch-key", 1);
                expect(!await Until(key1, 300), "the layer does not come back");
            }
        });

        await Behave("day list: select lives in the action bar, the group without a date is last (wide)", async expect =>
        {
            await OpenCatalogWith("#c-day-list-without-a-date");
            var list = "#c-day-list-without-a-date b-days";
            expect(await Eval("document.querySelector('" + list + " .day-tools') === null") == "true", "the list kept its own Select button");
            expect(await Eval("document.querySelector('" + list + " section.day:last-child')?.dataset.day") == "none", "the group without a date is not the last one");
            expect(await Eval("getComputedStyle(document.querySelector('" + list + " .day-check')).display") == "none", "the check boxes are shown before Select");
            await Click("[data-select-for]");
            expect(await Eval("document.querySelector('" + list + "').classList.contains('selecting')") == "true", "the button of the bar did not start choosing");
            expect(await Eval("getComputedStyle(document.querySelector('" + list + " .day-check')).display") != "none", "the boxes did not appear");
            expect(await Eval("document.querySelector('[data-select-for]').getAttribute('aria-pressed')") == "true", "the button is not pressed");
            await Shot("day-list-bar-select");
            await Click("[data-select-for]");
            expect(await Eval("document.querySelector('" + list + "').classList.contains('selecting')") == "false", "the second click did not end choosing");
        });

        await Behave("day list: the earlier days load in place through the part, the address stays, the link goes (wide)", async expect =>
        {
            await OpenCatalogWith("#c-day-list");
            var before = int.Parse(await Eval("document.querySelectorAll('#c-day-list section.day').length"));
            await Eval("document.querySelector('#c-day-list .day-earlier').scrollIntoView()");
            expect(await Until("document.querySelectorAll('#c-day-list section.day').length > " + before, 6000), "no earlier days came in place");
            expect(await Eval("location.pathname") == "/base/catalog", "loading in place left the page");
            expect(await Eval("document.querySelector('#c-day-list .day-earlier a') === null") == "true", "the link stayed although the part had no further page");
            expect(await Eval("document.querySelectorAll('#c-day-list section.day').length") == (before + 4).ToString(), "the part did not bring its four days");
        });

        const string LongRows = "document.querySelectorAll('#long-area > li').length";
        const string LongBox = "document.querySelector('#c-long-list-in-an-area .list-area')";
        await Behave("long list, endless: rows come by scrolling in an area, the page stays, no link is seen, and the row at the end keeps its height (wide)", async expect =>
        {
            await SetView(1440, 900);
            await Open(address + "/base/catalog?only=long-list-in-an-area");
            await Task.Delay(600);
            expect(await Eval(LongRows) == "25", "rows were loaded before the end of the area came near");
            expect(await Eval("getComputedStyle(document.querySelector('#c-long-list-in-an-area a.pager-go')).display") == "none", "the link 'Load more' is seen");
            var height = await Eval("Math.round(" + LongBox + ".querySelector('.pager').getBoundingClientRect().height)");
            var at = await Eval("String(scrollY)");
            await Eval(LongBox + ".scrollTop = " + LongBox + ".scrollHeight");
            expect(await Until(LongRows + " >= 50", 6000), "scrolling the area brought no rows");
            expect(await Eval("String(scrollY)") == at, "loading in the area scrolled the page");
            expect(await Eval("Math.round(" + LongBox + ".querySelector('.pager').getBoundingClientRect().height)") == height, "the row at the end changed its height");
            for (var i = 0; i < 14 && await Eval(LongRows) != "240"; i++) { await Eval(LongBox + ".scrollTop = " + LongBox + ".scrollHeight"); await Task.Delay(250); }
            expect(await Eval(LongRows) == "240", "not every row came");
            expect(await Eval("document.querySelectorAll('#long-area > li[id]').length === new Set([...document.querySelectorAll('#long-area > li[id]')].map((e) => e.id)).size") == "true", "a row came twice");
            expect(await Eval("document.querySelector('#c-long-list-in-an-area b-pager').dataset.state === 'end' && document.querySelector('#c-long-list-in-an-area b-pager .pager') === null") == "true", "the line at the end stayed after the last rows");
            await Shot("endless-area");
        });

        await Behave("long list, endless: an area never swallows the page's scrolling: at its end the wheel and a finger go on with the page, and on a phone the list is in the page", async expect =>
        {
            const string Box = "document.querySelector('#c-long-list-in-an-area .list-area')";
            await SetView(1440, 900);
            await Open(address + "/base/catalog?only=long-list-in-an-area");
            for (var i = 0; i < 16 && await Eval(LongRows) != "240"; i++) { await Eval(Box + ".scrollTop = " + Box + ".scrollHeight"); await Task.Delay(250); }
            foreach (var finger in new[] { false, true })
            {
                await Eval("window.scrollTo(0, 0); " + Box + ".scrollIntoView({ block: 'start' }); " + Box + ".scrollTop = " + Box + ".scrollHeight");
                await Task.Delay(300);
                var was = double.Parse(await Eval("String(scrollY)"), System.Globalization.CultureInfo.InvariantCulture);
                var x = int.Parse(await Eval("String(Math.round(" + Box + ".getBoundingClientRect().x + 100))"));
                var y = int.Parse(await Eval("String(Math.round(" + Box + ".getBoundingClientRect().y + 200))"));
                if (finger)
                {
                    await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = true });
                    // a drag of real touch points: a synthesized scroll gesture does not scroll in headless Chromium at all
                    JsonObject Touch(string type, int at) => new() { ["type"] = type, ["touchPoints"] = type == "touchEnd" ? new JsonArray() : new JsonArray { new JsonObject { ["x"] = x, ["y"] = at } } };
                    await cdp.Send("Input.dispatchTouchEvent", Touch("touchStart", y + 100));
                    for (var at = y + 90; at >= y - 150; at -= 10) { await cdp.Send("Input.dispatchTouchEvent", Touch("touchMove", at)); await Task.Delay(16); }
                    await cdp.Send("Input.dispatchTouchEvent", Touch("touchEnd", y));
                    await cdp.Send("Emulation.setTouchEmulationEnabled", new JsonObject { ["enabled"] = false });
                }
                else await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseWheel", ["x"] = x, ["y"] = y, ["deltaX"] = 0, ["deltaY"] = 300 });
                await Task.Delay(700);
                var now = double.Parse(await Eval("String(scrollY)"), System.Globalization.CultureInfo.InvariantCulture);
                expect(now > was + 50, $"{(finger ? "a finger" : "the wheel")} at the end of the area did not scroll the page on (from {was:0} to {now:0})");
            }
            await SetView(375, 812);
            await Open(address + "/base/catalog?only=long-list-in-an-area");
            expect(await Eval("getComputedStyle(" + Box + ").overflowY") == "visible", "on a phone the list is still in a box");
            var first = int.Parse(await Eval("String(" + LongRows + ")"));
            // the page goes on under the list, so its end moves away with every load: scroll to the list's end again, as a person does
            for (var i = 0; i < 12 && int.Parse(await Eval("String(" + LongRows + ")")) < first * 3; i++) { await Eval(Box + ".scrollIntoView({ block: 'end' })"); await Task.Delay(300); }
            var got = int.Parse(await Eval("String(" + LongRows + ")"));
            expect(got >= first * 3, $"on a phone scrolling the page brought no rows ({first} before, {got} after)");
        });

        await Behave("long list, endless: a load that fails says so with 'Try again' in the same row, and trying again brings the rows (wide)", async expect =>
        {
            await SetView(1440, 900);
            await cdp.Send("Network.enable");
            await cdp.Send("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray { "*/base/catalog/long/rows*" } });
            try
            {
                await Open(address + "/base/catalog?only=long-list-in-an-area");
                await Eval(LongBox + ".scrollTop = " + LongBox + ".scrollHeight");
                expect(await Until("document.querySelector('#c-long-list-in-an-area b-pager').dataset.state === 'failed'", 8000), "a failed load was not noticed");
                expect(await Eval("getComputedStyle(document.querySelector('#c-long-list-in-an-area .pager-fail')).display") != "none", "'could not load' is not seen");
                expect(await Eval(LongRows) == "25", "rows came although the load failed");
                await Eval(LongBox + ".scrollTop = " + LongBox + ".scrollHeight");
                await Shot("endless-failed");
            }
            finally { await cdp.Send("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray() }); }
            await Click("#c-long-list-in-an-area a.pager-retry");
            expect(await Until(LongRows + " >= 50", 6000), "'Try again' brought no rows");
        });

        await Behave("long list, endless: a ListPage goes on by scrolling the page, from the next whole pages (375 and wide)", async expect =>
        {
            const string Rows = "document.querySelectorAll('#list-rows > li').length";
            foreach (var (width, height) in new[] { (375, 812), (1440, 900) })
            {
                await SetView(width, height);
                await Open(address + "/base/catalog/long-list");
                await Task.Delay(500);
                expect(await Eval(Rows) == "25", $"{width}: rows were loaded before the end came near");
                await Eval("window.scrollTo(0, document.documentElement.scrollHeight)");
                expect(await Until(Rows + " >= 50", 6000), $"{width}: scrolling the page brought no rows");
                await Eval("window.scrollTo(0, document.documentElement.scrollHeight)");
                expect(await Until(Rows + " >= 75", 6000), $"{width}: the next page after that did not come");
                expect(await Eval("location.pathname + location.search") == "/base/catalog/long-list", $"{width}: the address changed");
                await Shot($"endless-page-{width}");
            }
        });

        await Behave("long list, endless: the side of a SplitView goes on by scrolling its own side (wide)", async expect =>
        {
            const string Rows = "document.querySelectorAll('.split-list > li').length";
            await SetView(1440, 900);
            await Open(address + "/base/catalog/long-split");
            await Task.Delay(500);
            var before = int.Parse(await Eval(Rows));
            for (var i = 0; i < 3; i++) { await Eval("document.querySelector('.split-side .split-scroll').scrollTop = 100000"); await Task.Delay(400); }
            expect(int.Parse(await Eval(Rows)) >= before + 50, "scrolling the side brought no rows");
            expect(await Eval("scrollY") == "0", "the page scrolled");
            expect(await Eval("new Set([...document.querySelectorAll('.split-list > li')].map((e) => e.querySelector('[id]')?.id || e.id)).size === " + Rows) == "true", "a row came twice");
            await Shot("endless-split");
        });

        // tables and day lists go on as lists do (decision 879). The rows are made for the case and taken away again
        async Task Sql(string statement)
        {
            var command = Environment.GetEnvironmentVariable("WALK_SQL");
            if (string.IsNullOrEmpty(command)) throw new InvalidOperationException("WALK_SQL is not set");
            using var psql = Process.Start(new ProcessStartInfo(Bash()) { ArgumentList = { "-c", command }, RedirectStandardInput = true, RedirectStandardOutput = true })!;
            await psql.StandardInput.WriteAsync(statement);
            psql.StandardInput.Close();
            await psql.StandardOutput.ReadToEndAsync();
            await psql.WaitForExitAsync();
            if (psql.ExitCode != 0) throw new InvalidOperationException("the database did not take: " + statement);
        }
        static double Num(string text) => double.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : double.NaN;
        const string TableRows = "document.querySelectorAll('tbody tr.t-row').length";
        const string ToEnd = "window.scrollTo(0, document.documentElement.scrollHeight)";
        async Task ScrollFor(string count, int want)
        {
            for (var i = 0; i < 14 && int.Parse(await Eval("String(" + count + ")")) < want; i++) { await Eval(ToEnd); await Task.Delay(350); }
        }

        await BehaveOwn("long list, tables: the start app's list goes on by itself, an added row ticks and has its menu, the foot counts, and from an entry of page 3 the way back finds the row (1440 and 375)", async expect =>
        {
            await Sql("insert into sk_items (id, user_id, title, note, done, created_at) select ('00000000-0000-7000-8000-ffff' || lpad(n::text, 8, '0'))::uuid, u.id, 'Long ' || n, '', false, now() from generate_series(1, 130) n, (select id from users order by created_at limit 1) u");
            try
            {
                foreach (var (width, height) in new[] { (1440, 900), (375, 812) })
                {
                    await SetView(width, height);
                    await Open(address + "/");
                    await Task.Delay(500);
                    var all = int.Parse(await Eval("document.querySelector('b-pager').dataset.total"));
                    expect(await Eval(TableRows) == "50", $"{width}: rows were loaded before the end came near");
                    expect(await Eval("getComputedStyle(document.querySelector('a.pager-go')).display") == "none", $"{width}: a link 'Next' is seen");
                    await ScrollFor(TableRows, all);
                    expect(await Eval(TableRows) == all.ToString(), $"{width}: not every row came by scrolling");
                    expect(await Eval("document.querySelectorAll('tbody').length + document.querySelectorAll('thead').length") == "2", $"{width}: a second head or body");
                    expect(await Eval("new Set([...document.querySelectorAll('tbody tr.t-row')].map((r) => r.dataset.id)).size === " + TableRows) == "true", $"{width}: a row came twice");
                    expect(await Eval("document.querySelector('.table-foot [data-shown]').textContent.startsWith('" + all + " ')") == "true", $"{width}: the foot does not count the added rows");
                    expect(await Eval("[...document.querySelectorAll('tbody tr.t-row')].every((r) => r.querySelector('.t-more b-menu, td.c-act b-menu'))") == "true", $"{width}: an added row has no menu");
                    await Eval("document.querySelectorAll('tbody tr.t-row')[110].querySelector('input.t-check').click()");
                    expect(await Eval("document.querySelectorAll('tbody tr.t-row')[110].classList.contains('selected')") == "true", $"{width}: an added row cannot be ticked");
                    expect(await Eval("document.querySelector('thead th.c-sel input').indeterminate") == "true", $"{width}: 'select all' does not see the added row");
                    await Eval("document.querySelector('thead th.c-sel input').click()");
                    expect(await Eval("document.querySelectorAll('tbody input.t-check:checked').length === " + TableRows) == "true", $"{width}: 'select all' did not tick every loaded row");
                    await Eval("document.querySelector('thead th.c-sel input').click()");
                    if (width >= 900)
                    {
                        await Eval("(() => { const r = document.querySelectorAll('tbody tr.t-row')[110]; r.scrollIntoView({ block: 'center' }); r.querySelector('td.c-act summary').click(); return 1; })()");
                        await Task.Delay(300);
                        expect(await Eval("document.querySelectorAll('tbody tr.t-row')[110].querySelector('td.c-act details').open") == "true", $"{width}: the menu of an added row did not open");
                        await Shot("endless-items-menu");
                        await Eval("document.querySelectorAll('tbody tr.t-row')[110].querySelector('td.c-act details').open = false");
                    }
                    // an entry of the third page, and back to its row
                    await Eval("document.querySelectorAll('tbody tr.t-row')[110].scrollIntoView({ block: 'center' })");
                    await Task.Delay(500);
                    var id = await Eval("document.querySelectorAll('tbody tr.t-row')[110].dataset.id");
                    var top = "String(document.querySelector('tbody tr.t-row[data-id=\"" + id + "\"]')?.getBoundingClientRect().top ?? 'none')";
                    var was = Num(await Eval(top));
                    expect(await Eval("location.search") == "?page=3", $"{width}: the address did not follow to page 3");
                    await Eval("document.querySelector('tbody tr.t-row[data-id=\"" + id + "\"] td.c-title a').click()");
                    expect(await Until("location.pathname.startsWith('/items/') && document.readyState === 'complete'", 6000), $"{width}: the entry did not open");
                    await Task.Delay(400);
                    await Eval("history.back()");
                    // a list with page numbers begins again at the page its first row in place was on, so the page of the address is loaded first
                    expect(await Until("location.pathname === '/' && document.readyState === 'complete' && document.querySelector('b-pager')?.dataset.lo === '1' && !document.documentElement.classList.contains('b-returning') && " + top + " !== 'none'", 10000), $"{width}: the list did not come back with the row");
                    await Task.Delay(1000);
                    var now = Num(await Eval(top));
                    expect(Math.Abs(now - was) <= 2, $"{width}: the row stood at {was:0} px and stands at {now:0} px");
                    await Shot($"endless-items-{width}");
                    await Eval("sessionStorage.clear()");
                }
            }
            finally { await Sql("delete from sk_items where title like 'Long %'"); }
        });

        await BehaveOwn("long list, tables: a load that fails says so in the foot with 'Try again', and trying again brings the rows (wide)", async expect =>
        {
            await Sql("insert into sk_items (id, user_id, title, note, done, created_at) select ('00000000-0000-7000-8000-ffff' || lpad(n::text, 8, '0'))::uuid, u.id, 'Long ' || n, '', false, now() from generate_series(1, 60) n, (select id from users order by created_at limit 1) u");
            await SetView(1440, 900);
            await cdp.Send("Network.enable");
            try
            {
                await cdp.Send("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray { "*page=2*" } });
                await Open(address + "/");
                await Eval(ToEnd);
                expect(await Until("document.querySelector('b-pager').dataset.state === 'failed'", 8000), "a failed load was not noticed");
                expect(await Eval("getComputedStyle(document.querySelector('.table-foot .pager-fail')).display") != "none", "'could not load' is not seen");
                await Eval(ToEnd);
                await Shot("endless-items-failed");
                await cdp.Send("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray() });
                await Click(".table-foot a.pager-retry");
                expect(await Until(TableRows + " > 50", 6000), "'Try again' brought no rows");
            }
            finally
            {
                await cdp.Send("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray() });
                await Sql("delete from sk_items where title like 'Long %'");
            }
        });

        await BehaveOwn("long list, tables: the people, a table with the pager after it, go on by themselves (375 and wide)", async expect =>
        {
            await Sql("insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state) select ('00000000-0000-7000-8000-ffff' || lpad(n::text, 8, '0'))::uuid, 'long' || lpad(n::text, 3, '0'), '', '', true, array['member'], 'active' from generate_series(1, 120) n");
            try
            {
                foreach (var (width, height) in new[] { (375, 812), (1440, 900) })
                {
                    await SetView(width, height);
                    await Open(address + "/people");
                    await Task.Delay(500);
                    await ScrollFor(TableRows, 120);
                    expect(int.Parse(await Eval("String(" + TableRows + ")")) >= 120, $"{width}: the people did not go on");
                    expect(await Eval("document.querySelectorAll('.table-panel').length") == "1", $"{width}: a second table");
                }
            }
            finally { await Sql("delete from users where name like 'long%'"); }
        });

        await Behave("long list, tables: a table with groups goes on without beginning a group twice, added rows tick, fold, stand under their heads and have their menu, a hidden column stays hidden (375 and wide)", async expect =>
        {
            foreach (var (width, height) in new[] { (1440, 900), (375, 812) })
            {
                await SetView(width, height);
                await Open(address + "/base/catalog/long-groups");
                await Eval("localStorage.setItem('b-table-cols:catalog-groups', '{\"1\":true}')");
                await Open(address + "/base/catalog/long-groups");
                await Task.Delay(500);
                await ScrollFor(TableRows, 120);
                expect(await Eval(TableRows) == "120", $"{width}: not every row came");
                // the rows stand under their heads, as wide as these, from the first to the last (a phone's rows are cards without a head)
                expect(width < 640 || await Eval("(() => { const heads = [...document.querySelectorAll('thead th')]; return ['1', '100'].every((at) => [...document.querySelectorAll('tbody tr.t-row')][at].getClientRects().length > 0 && heads.every((th, i) => { const td = [...document.querySelectorAll('tbody tr.t-row')][at].children[i]; return !th.offsetWidth || !td?.offsetWidth || Math.abs(td.getBoundingClientRect().left - th.getBoundingClientRect().left) < 1; })); })()") == "true", $"{width}: an added row does not stand under the heads");
                expect(await Eval("[...document.querySelectorAll('tbody.t-grp .t-gname')].map((e) => e.textContent).join()") == "Group 1,Group 2,Group 3", $"{width}: a group was begun twice");
                expect(await Eval("[...document.querySelectorAll('tbody.t-grp')].map((g) => g.querySelectorAll('tr.t-row').length).join()") == "40,40,40", $"{width}: a row stands in the wrong group");
                expect(await Eval("document.querySelectorAll('tbody tr.t-detail').length") == "120", $"{width}: the details of the rows did not come with them");
                expect(await Eval("[...document.querySelectorAll('tbody tr.t-row > td.c-col')].every((td) => td.classList.contains('t-hid'))") == "true", $"{width}: an added row shows the hidden column");
                expect(await Eval("new Set([...document.querySelectorAll('tbody td.c-gname')].map((td) => td.colSpan)).size") == "1", $"{width}: the group heads span differently");
                expect(await Eval("document.querySelector('.table-foot [data-shown]').textContent.startsWith('120 ')") == "true", $"{width}: the foot does not count");
                expect(await Eval("[...document.querySelectorAll('tbody tr.t-row')].every((r) => r.querySelector('td.c-act b-menu'))") == "true", $"{width}: an added row has no menu");
                await Eval("document.querySelectorAll('tbody tr.t-row')[100].querySelector('input.t-check').click()");
                expect(await Eval("document.querySelectorAll('tbody tr.t-row')[100].classList.contains('selected')") == "true", $"{width}: an added row cannot be ticked");
                await Eval("document.querySelectorAll('tbody tr.t-row')[100].querySelector('input.t-fold-in').click()");
                expect(await Eval("document.querySelectorAll('tbody tr.t-row')[100].nextElementSibling.getBoundingClientRect().height > 0") == "true", $"{width}: an added row does not fold open");
                await Eval("document.querySelectorAll('tbody tr.t-row')[100].scrollIntoView({ block: 'center' })");
                await Task.Delay(300);
                await Shot($"endless-groups-{width}");
                await Eval("localStorage.clear(); sessionStorage.clear()");
            }
        });

        foreach (var soft in new[] { false, true })
            await Behave($"long list, back to the same row of a table, {(soft ? "over a soft page change" : "with a plain load")} (wide and 375)", async expect =>
            {
                const string Row = "[...document.querySelectorAll('tbody tr.t-row')].find((r) => r.querySelector('td.c-title .t-text')?.textContent.trim() === 'Row 90')";
                const string Top = "String(" + Row + "?.getBoundingClientRect().top ?? 'none')";
                foreach (var (width, height) in new[] { (1440, 900), (375, 812) })
                {
                    await SetView(width, height);
                    await Open(address + "/base/catalog/long-groups" + (soft ? "?bar=1" : ""));
                    await Task.Delay(500);
                    await ScrollFor(TableRows, 100);
                    await Eval(Row + ".scrollIntoView({ block: 'center' })");
                    await Task.Delay(300);
                    var was = Num(await Eval(Top));
                    if (soft) await Eval("window.__same = 1; document.querySelector('[data-keep]').setAttribute('data-keep-on', '')");
                    await Eval(Row + ".querySelector('td.c-title a').click()");
                    expect(await Until("location.pathname === '/base/catalog/long-entry' && document.readyState === 'complete'", 6000), $"{width}: the entry did not open");
                    await Task.Delay(500);
                    await Eval("history.back()");
                    expect(await Until("location.pathname === '/base/catalog/long-groups' && document.readyState === 'complete' && " + Top + " !== 'none'", 8000), $"{width}: the table did not come back with row 90");
                    await Task.Delay(1000);
                    var now = Num(await Eval(Top));
                    expect(await Eval(TableRows) != "0" && !double.IsNaN(was), $"{width}: row 90 was not there to leave from ({await Eval(TableRows)} rows)");
                    expect(Math.Abs(now - was) <= 2, $"{width}: row 90 stood at {was:0} px and stands at {now:0} px");
                    expect(await Eval("document.documentElement.classList.contains('b-returning')") == "false", $"{width}: the table stayed unseen");
                    await Eval("sessionStorage.clear()");
                }
            });

        await Behave("long list, a day list without a part goes on from the whole next page, a day split between two pages stays one (375 and wide)", async expect =>
        {
            const string Rows = "document.querySelectorAll('.day-days li.day-item').length";
            foreach (var (width, height) in new[] { (375, 812), (1440, 900) })
            {
                await SetView(width, height);
                await Open(address + "/base/catalog/long-days");
                await Task.Delay(500);
                expect(await Eval("getComputedStyle(document.querySelector('.day-earlier a.pager-go')).display") == "none", $"{width}: 'Earlier' is seen");
                await ScrollFor(Rows, 100);
                expect(await Eval(Rows) == "100", $"{width}: not every row came");
                expect(await Eval("new Set([...document.querySelectorAll('.day-days > section.day')].map((d) => d.dataset.day)).size + ',' + document.querySelectorAll('.day-days > section.day').length") == "15,15", $"{width}: a day was begun twice");
                expect(await Eval("document.querySelectorAll('b-days').length") == "1", $"{width}: a second list");
                await Shot($"endless-days-{width}");
            }
        });

        const string PagedRows = "document.querySelectorAll('#list-rows > li').length";
        const string FirstOfPage = "[...document.querySelectorAll('#list-rows > li')].find((li) => li.textContent.trim() === 'Entry 201')";
        await Behave("long list, page numbers: a jump to page 5 opens ?page=5, scrolling up brings the rows before and the first row keeps its place, the address follows (wide)", async expect =>
        {
            await SetView(1440, 900);
            await Open(address + "/base/catalog/paged?q=keep");
            await Task.Delay(500);
            expect(await Eval("document.querySelector('.actions-dock a.pg-key .pg-text').textContent") == "Page 1 of 28", "the key in the bar does not say page 1 of 28");
            await Click(".actions-dock a.pg-key");
            expect(await Eval("document.querySelector('.pg-pop').matches(':popover-open')") == "true", "the key did not open the window");
            expect(await Eval("document.querySelector('.pg-pop .pg-range').textContent") == "1–50 of 1,384", "the range of rows is wrong");
            await Shot("page-window-1440");
            await Eval("(() => { const i = document.querySelector('.pg-pop input[type=number]'); i.value = '5'; i.dispatchEvent(new Event('change', { bubbles: true })); return 1; })()");
            expect(await Until("location.search === '?q=keep&page=5' && document.querySelector('.actions-dock .pg-text')?.textContent === 'Page 5 of 28' && document.readyState === 'complete'", 6000), "the jump did not open page 5 with the search kept");
            expect(await Eval("document.querySelector('#list-rows > li').textContent.trim()") == "Entry 201", "page 5 does not begin with entry 201");
            await Task.Delay(500);
            var top = double.Parse(await Eval("String(" + FirstOfPage + ".getBoundingClientRect().top)"), System.Globalization.CultureInfo.InvariantCulture);
            await Eval("window.dispatchEvent(new WheelEvent('wheel', { deltaY: -100 }))");
            expect(await Until(PagedRows + " >= 100", 6000), "scrolling up brought no rows before");
            await Task.Delay(300);
            var now = double.Parse(await Eval("String(" + FirstOfPage + ".getBoundingClientRect().top)"), System.Globalization.CultureInfo.InvariantCulture);
            expect(Math.Abs(now - top) <= 2, $"the first row moved from {top:0} to {now:0} px");
            await Eval("window.scrollBy(0, -600)");
            expect(await Until("location.search === '?q=keep&page=4'", 4000), "the address did not follow the page in view");
            expect(await Eval("document.querySelector('.actions-dock .pg-text').textContent") == "Page 4 of 28", "the key did not follow the page in view");
        });

        await Behave("long list, page numbers: on a phone the line in the dots opens a sheet, and the rows per page are kept and read by the server (375)", async expect =>
        {
            await SetView(375, 812);
            await Open(address + "/base/catalog/paged");
            const string Dots = "(() => { for (const item of document.querySelectorAll('a.menu-item.pg-key')) { const pop = item.closest('[popover]'); const key = [...document.querySelectorAll('[popovertarget=\"' + pop?.id + '\"]')].find((b) => b.getClientRects().length); if (key) { key.click(); return pop.id; } } return ''; })()";
            var menu = await Eval(Dots);
            expect(menu != "", "no visible dots hold the line 'Page 1 of 28'");
            await Click("#" + menu + " a.menu-item.pg-key");
            expect(await Until("document.querySelector('b-sheet#pg-catalog-paged .sheet-title')?.textContent === 'Page 1 of 28' && document.querySelector('b-sheet#pg-catalog-paged .qa-card').getBoundingClientRect().height > 100", 4000), "the sheet did not open with 'Page 1 of 28'");
            await Task.Delay(500);
            await Shot("page-sheet-375");
            await Eval("document.querySelector('b-sheet#pg-catalog-paged input[value=\"25\"]').click()");
            expect(await Until("document.readyState === 'complete' && " + PagedRows + " === 25 && document.querySelector('.pg-text')?.textContent === 'Page 1 of 56'", 6000), "25 rows per page were not kept");
            await Open(address + "/base/catalog/paged");
            expect(await Eval(PagedRows) == "25", "the server did not read the size");
            await Eval("document.cookie = document.cookie.split('; ').find((c) => c.includes('rows-catalog-paged')).split('=')[0] + '=50; Path=/'");
        });

        // back to the same row: the row the person left from stands where it stood, after rows were added in place
        const string RowTop = "String([...document.querySelectorAll('#list-rows > li')].find((li) => li.textContent.trim() === 'Entry 60')?.getBoundingClientRect().top ?? 'none')";
        foreach (var soft in new[] { false, true })
            await Behave($"long list, back to the same row after loading more, {(soft ? "over a soft page change" : "with a plain load")}: the browser's Back and the page's own back link (wide and 375)", async expect =>
            {
                foreach (var (width, height) in new[] { (1440, 900), (375, 812) })
                    foreach (var own in new[] { false, true })
                    {
                        await SetView(width, height);
                        await Open(address + "/base/catalog/long-list" + (soft ? "?bar=1" : ""));
                        for (var i = 0; i < 3; i++) { await Eval("window.scrollTo(0, document.documentElement.scrollHeight)"); await Task.Delay(400); }
                        await Eval("[...document.querySelectorAll('#list-rows > li')].find((li) => li.textContent.trim() === 'Entry 60').scrollIntoView({ block: 'center' })");
                        await Task.Delay(300);
                        var was = double.Parse(await Eval(RowTop), System.Globalization.CultureInfo.InvariantCulture);
                        if (soft) await Eval("window.__same = 1; document.querySelector('[data-keep]').setAttribute('data-keep-on', '')");
                        await Eval("[...document.querySelectorAll('#list-rows a')].find((a) => a.textContent.trim().startsWith('Entry 60')).click()");
                        expect(await Until("location.pathname === '/base/catalog/long-entry' && document.readyState === 'complete'", 6000), $"{width}: the entry did not open");
                        await Task.Delay(500);
                        if (own) await Eval("[...document.querySelectorAll('a[href^=\"/base/catalog/long-list\"]')].find((a) => a.getClientRects().length).click()");
                        else await Eval("history.back()");
                        expect(await Until("location.pathname === '/base/catalog/long-list' && " + RowTop + " !== 'none'", 8000), $"{width}: the list did not come back with entry 60 ({(own ? "back link" : "Back")})");
                        await Task.Delay(1000);
                        var now = double.Parse(await Eval(RowTop), System.Globalization.CultureInfo.InvariantCulture);
                        expect(Math.Abs(now - was) <= 2, $"{width}: entry 60 stood at {was:0} px and stands at {now:0} px ({(own ? "back link" : "Back")})");
                        expect(await Eval("String(!!document.querySelector('.b-returning'))") == "false", $"{width}: the list stayed unseen");
                        if (soft) expect(await Eval("String(window.__same)") == "1", $"{width}: the page was loaded anew, not changed softly");
                    }
            });

        await Behave("long list, back to the same row in a list beside its entry: the area stands where it stood (wide)", async expect =>
        {
            const string Entry = "[...document.querySelectorAll('.split-list > li')].find((li) => li.querySelector('.split-who')?.textContent === 'Entry 60')";
            const string Top = "String(" + Entry + "?.getBoundingClientRect().top ?? 'none')";
            await SetView(1440, 900);
            await Open(address + "/base/catalog/long-split");
            for (var i = 0; i < 3; i++) { await Eval("document.querySelector('.split-side .split-scroll').scrollTop = 100000"); await Task.Delay(400); }
            await Eval(Entry + ".scrollIntoView({ block: 'center' })");
            await Task.Delay(300);
            var was = double.Parse(await Eval(Top), System.Globalization.CultureInfo.InvariantCulture);
            await Eval(Entry + ".querySelector('a').click()");
            expect(await Until("location.search === '?entry=60' && " + Top + " !== 'none' && document.readyState === 'complete'", 8000), "the list beside the entry did not bring entry 60 again");
            await Task.Delay(1000);
            var now = double.Parse(await Eval(Top), System.Globalization.CultureInfo.InvariantCulture);
            expect(Math.Abs(now - was) <= 2, $"entry 60 stood at {was:0} px and stands at {now:0} px");
            await Shot("split-back");
        });

        await Behave("long list, the lists and the page card fit their window at 375, 1440 and 2560 px, light and dark", async expect =>
        {
            foreach (var (width, height) in new[] { (375, 812), (1440, 900), (2560, 1440) })
                foreach (var dark in new[] { false, true })
                {
                    var at = width + (dark ? "-dark" : "-light");
                    await SetView(width, height, dark);
                    foreach (var (name, path) in new[] { ("list", "/base/catalog/long-list"), ("paged", "/base/catalog/paged?page=3"), ("area", "/base/catalog?only=long-list-in-an-area"), ("split", "/base/catalog/long-split") })
                    {
                        await Open(address + path);
                        await Task.Delay(500);
                        expect(await Eval("document.documentElement.scrollWidth <= innerWidth") == "true", $"{name} {at}: wider than the window");
                        await Shot($"long-{name}-{at}");
                    }
                    await Open(address + "/base/catalog/paged?page=3#pg-catalog-paged");
                    if (width >= 900) { await Open(address + "/base/catalog/paged?page=3"); await Click(".actions-dock a.pg-key"); }
                    await Task.Delay(700);
                    await Shot($"long-card-{at}");
                }
        });

        await Behave("category picker: typing narrows the tree, no match says so (wide)", async expect =>
        {
            await OpenCatalogWith("#c-category-picker");
            await Eval("(() => { const i = document.querySelector('#c-category-picker input[type=search]'); i.value = 'bak'; i.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()");
            expect(await Eval("[...document.querySelectorAll('#c-category-picker b-choose:first-of-type .pf-row[data-id]')].filter((r) => r.checkVisibility()).map((r) => r.dataset.id).join()") == "food,bakery", "typing 'bak' did not leave Food and Bakery");
            await Eval("(() => { const i = document.querySelector('#c-category-picker input[type=search]'); i.value = 'zzz'; i.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()");
            expect(await Eval("document.querySelector('#c-category-picker .pf-nothing').hidden") == "false", "no match did not show its line");
        });

        await Behave("a fetched part never brings what stands there for a browser without script: no refresh of a job panel runs in the page", async expect =>
        {
            await Open(address + "/base/catalog?only=job-panel");
            var dom = await Eval("performance.getEntriesByType('resource').map((r) => r.name).find((n) => n.endsWith('/dom.js')) ?? ''");
            expect(dom.Length > 0, "the page loads no dom.js");
            await Eval("import('" + dom + "').then((m) => { window.__left = m.fragment('<div><noscript><meta http-equiv=\"refresh\" content=\"1\"></noscript><p>x</p></div>').querySelectorAll('meta, noscript').length; })");
            expect(await Until("window.__left !== undefined", 4000) && await Eval("String(window.__left)") == "0", "a refresh of a noscript is taken into the page");
        });

        // the live region and the shared stream (the start app's list: its numbers are a region that follows /api/live/items). A page is asked once; a write of ANOTHER request (here a post by fetch, as a second tab would make it)
        // says "counts" on the stream, and the region shows the new state without a reload and without the page moving. Only one event stream is open for the address, though a feed is added to the page (stream.js shares it).
        await BehaveOwn("a desk with eight windows of the app's own pages keeps ONE event stream per address for the whole tab, and a further request answers within 2 s (wide)", async expect =>
        {
            await SetView(1440, 900);
            // over plain HTTP/1.1 a browser holds six connections per origin: a stream per window would use them all and every further request would wait for ever
            await cdp.Send("Page.navigate", new JsonObject { ["url"] = "about:blank" }); await Task.Delay(500); openStreams.Clear();          // what earlier pages left in the list is not this tab's
            await Open(address + "/base/catalog/desk");
            expect(await Until("document.querySelector('.d-work > .d-win') !== null && customElements.get('b-desk') !== undefined", 6000), "the desk did not start");
            var wanted = new[] { "buttons", "card", "chips", "avatar", "choices", "confirm", "dense-list", "chart" }.Select(id => "/base/catalog?only=" + id).ToArray();
            // the windows are the desk's own: a click on a link of this server inside the desk opens it as a window (a link in the desk is clicked like a person does)
            foreach (var path in wanted)
                await Eval($"(() => {{ const a = document.createElement('a'); a.href = {JsonSerializer.Serialize(path)}; a.textContent = 'x'; document.querySelector('b-desk').append(a); a.click(); a.remove(); return 1; }})()");
            var windows = await Eval("document.querySelectorAll(\".d-work > .d-win[data-frame] iframe, .d-work > .d-win iframe\").length");
            expect(int.TryParse(windows, out var frames) && frames >= 7, $"the desk shows {windows} frames of its own pages, not seven or more");
            expect(await Until("[...document.querySelectorAll('.d-work > .d-win iframe')].every((f) => { try { return f.contentDocument?.readyState === 'complete'; } catch { return false; } })", 8000), "not every window finished loading");
            await Task.Delay(1500);
            var streams = openStreams.Values.ToList();
            var byAddress = streams.GroupBy(u => u).Select(g => $"{g.Key} x{g.Count()}").ToList();
            expect(streams.Count > 0, "the tab has no event stream open at all (the pages of the desk follow none)");
            expect(streams.GroupBy(u => u).All(g => g.Count() == 1), $"the tab holds more than one event stream per address: {string.Join(", ", byAddress)}");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var answer = await Eval("(async () => { const c = new AbortController(); setTimeout(() => c.abort(), 6000); try { return (await fetch('/base/catalog/desk?probe=1', { signal: c.signal, cache: 'no-store' })).status; } catch { return 'no answer'; } })()");
            timer.Stop();
            expect(answer == "200" && timer.ElapsedMilliseconds <= 2000, $"a further request answered {answer} after {timer.ElapsedMilliseconds} ms (frames: {frames}, streams: {string.Join(", ", byAddress)})");
            // a window that closes takes its listeners with it: the streams stay one per address, and the last window leaving does not break the page
            await Eval("document.querySelectorAll('.d-work > .d-win .d-wc[data-act=close]').forEach((b) => b.click()); 0");
            await Task.Delay(800);
            expect(openStreams.Values.GroupBy(u => u).All(g => g.Count() == 1), $"after the windows closed: {string.Join(", ", openStreams.Values.GroupBy(u => u).Select(g => $"{g.Key} x{g.Count()}"))}");
            Console.WriteLine($"  streams: {streams.Count} ({string.Join(", ", byAddress)}), further request {timer.ElapsedMilliseconds} ms with {frames} frames");
        });

        await BehaveOwn("live region: a write shows in the numbers without a reload and without a layout shift; a feed and a region share ONE event stream (wide)", async expect =>
        {
            await cdp.Send("Page.addScriptToEvaluateOnNewDocument", new JsonObject { ["source"] = "(() => { const E = window.EventSource; window.__streams = []; window.EventSource = class extends E { constructor(u, o) { super(u, o); window.__streams.push(String(u)); } }; })()" });
            await Open(address + "/");
            expect(await Until("document.querySelector('b-region[data-region=counts] .trio')", 8000), "the numbers did not arrive in the region");
            var before = int.TryParse(await Eval("document.querySelector('b-region[data-region=counts] .trio b')?.textContent.trim() ?? ''"), out var n) ? n : -1;
            expect(before >= 0, "the first number of the region is not a number");
            expect(await Until("window.__streams.filter((u) => u.includes('/api/live/items')).length === 1", 3000), $"the page opened {await Eval("window.__streams.filter((u) => u.includes('/api/live/items')).length")} event streams, not one");
            // a feed joins the page (as a page with a feed and a region would have): it follows the same address and must not open a second connection
            await Eval("(() => { const f = document.createElement('b-feed'); f.dataset.stream = '/api/live/items'; f.dataset.max = '5'; const l = document.createElement('ul'); l.className = 'feed-list'; f.append(l); document.querySelector('main').append(f); return 1; })()");
            await Task.Delay(300);
            expect(await Eval("window.__streams.filter((u) => u.includes('/api/live/items')).length") == "1", $"a feed and a region opened {await Eval("window.__streams.filter((u) => u.includes('/api/live/items')).length")} event streams for one address");
            // what glows in the region (the class may go again with its animation, so each time it is put on is counted)
            await Eval("window.__flash = 0; new MutationObserver((l) => { for (const r of l) if (r.target.classList.contains('flash')) window.__flash++; }).observe(document.querySelector('b-region[data-region=counts]'), { subtree: true, attributes: true, attributeFilter: ['class'] }); 1");
            await Eval("window.__same = 1; window.__shift = 0; new PerformanceObserver((l) => { for (const e of l.getEntries()) if (!e.hadRecentInput) window.__shift += e.value; }).observe({ type: 'layout-shift' }); 1");
            var status = await Eval("fetch('/items/new', { method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'X-Base': '1' }, body: 'title=Seen+by+the+region&note=', redirect: 'manual' }).then((r) => r.status)");
            expect(status is "0" or "303" or "200", $"the write answered {status}");
            expect(await Until($"parseInt(document.querySelector('b-region[data-region=counts] .trio b')?.textContent) === {before + 1}", 6000), $"the region did not show {before + 1} after a write (it shows {await Eval("document.querySelector('b-region[data-region=counts] .number-value')?.textContent")})");
            expect(await Eval("window.__same") == "1", "the page was reloaded instead of the region asking again");
            await Task.Delay(300);
            var shift = double.TryParse(await Eval("window.__shift"), System.Globalization.CultureInfo.InvariantCulture, out var sh) ? sh : 1;
            expect(shift <= ShiftLimit, $"the page moved by {shift:0.000} while the region changed (limit {ShiftLimit})");
            await Shot("live-region");
            expect(await Eval("window.__flash > 0") == "true", "a region without readings did not glow where it changed");
            // the same region as one of readings (decision 998): put in anew with the attribute; "hidden" is what the page says about itself
            await Eval("(() => { window.__asks = 0; const real = window.fetch; window.fetch = (u, o) => { if (String(u).includes('/items/counts')) window.__asks++; return real(u, o); }; window.__hidden = false; Object.defineProperty(document, 'hidden', { configurable: true, get: () => window.__hidden }); const r = document.querySelector('b-region[data-region=counts]'), parent = r.parentNode, after = r.nextSibling; r.remove(); r.dataset.readings = '1'; parent.insertBefore(r, after); return 1; })()");
            await Task.Delay(1000);
            await Eval("window.__hidden = true; document.dispatchEvent(new Event('visibilitychange')); window.__asks = 0; window.__flash = 0; 1");
            var unseen = await Eval("fetch('/items/new', { method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'X-Base': '1' }, body: 'title=Unseen+by+the+region&note=', redirect: 'manual' }).then((r) => r.status)");
            expect(unseen is "0" or "303" or "200", $"the write answered {unseen}");
            await Task.Delay(1500);
            expect(await Eval("window.__asks") == "0", $"a hidden page asked {await Eval("window.__asks")} times for its readings");
            await Eval("window.__hidden = false; document.dispatchEvent(new Event('visibilitychange')); 1");
            expect(await Until($"parseInt(document.querySelector('b-region[data-region=counts] .trio b')?.textContent) === {before + 2}", 6000), $"the region did not show {before + 2} when the page was visible again");
            await Task.Delay(800);
            expect(await Eval("window.__asks") == "1", $"a page visible again asked {await Eval("window.__asks")} times, not once");
            expect(await Eval("window.__flash") == "0", "a region of readings glowed");
            await Eval("delete document.hidden; 1");
        });

        await Behave("file drop: a dropped file is listed with its size and can be removed; a file that does not fit is refused", async expect =>
        {
            await OpenCatalogWith("#c-file-drop");
            expect(await Eval("document.querySelector('#c-file-drop .drop-send').disabled") == "true", "the send button is not disabled without a file");
            await Eval("(() => { const d = document.querySelector('#c-file-drop b-drop'), t = new DataTransfer(); t.items.add(new File(['a,b'], 'rows.csv', { type: 'text/csv' })); d.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: t })); return 1; })()");
            expect(await Eval("document.querySelectorAll('#c-file-drop .drop-file').length") == "1", "the dropped file is not in the list");
            expect(await Eval("document.querySelector('#c-file-drop input[type=file]').files.length") == "1", "the real input does not hold the file");
            expect(await Eval("document.querySelector('#c-file-drop .drop-send').disabled") == "false", "the send button stays disabled");
            await Eval("(() => { const d = document.querySelector('#c-file-drop b-drop'), t = new DataTransfer(); t.items.add(new File(['x'], 'pic.png', { type: 'image/png' })); d.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: t })); return 1; })()");
            expect(await Eval("document.querySelector('#c-file-drop .drop-error').hidden") == "false", "a png was not refused");
            await Click("#c-file-drop .drop-file button");
            expect(await Eval("document.querySelectorAll('#c-file-drop .drop-file').length") == "0" && await Eval("document.querySelector('#c-file-drop input[type=file]').files.length") == "0", "removing did not empty the list and the input");
        });
        await SetView(1440, 900);
    }

    // sets the fields of the form of the page by their names, as a person types them
    async Task Fill(params (string Name, string Value)[] fields)
    {
        foreach (var (name, value) in fields)
            if (await Eval($"(() => {{ const e = document.querySelector('main form [name={JsonSerializer.Serialize(name)}]') || document.querySelector('form [name={JsonSerializer.Serialize(name)}]'); if (!e) return 'no'; e.value = {JsonSerializer.Serialize(value)}; return 'ok'; }})()") != "ok")
                throw new InvalidOperationException($"The form of the page has no field '{name}'.");
    }

    // a line of the pages file, with each {{select ...}} replaced by the first value of that query against the throwaway database
    async Task<string> Resolve(string line)
    {
        var sql = Environment.GetEnvironmentVariable("WALK_SQL");
        while (line.IndexOf("{{", StringComparison.Ordinal) is var open and >= 0 && line.IndexOf("}}", open, StringComparison.Ordinal) is var close and > 0)
        {
            if (string.IsNullOrEmpty(sql)) throw new InvalidOperationException("A line of the pages file asks the database ({{...}}) and WALK_SQL is not set.");
            using var query = Process.Start(new ProcessStartInfo(Bash()) { ArgumentList = { "-c", sql }, RedirectStandardInput = true, RedirectStandardOutput = true })!;
            await query.StandardInput.WriteAsync(line[(open + 2)..close]);
            query.StandardInput.Close();
            var answer = (await query.StandardOutput.ReadToEndAsync()).Trim().Split('\n')[0].Trim();
            await query.WaitForExitAsync();
            if (query.ExitCode != 0 || answer.Length == 0) throw new InvalidOperationException("The query of the pages file gave nothing: " + line[(open + 2)..close]);
            line = line[..open] + answer + line[(close + 2)..];
        }
        return line;
    }

    // asks a page several times from the page itself (the session cookie is the browser's) and reads what the server says in its answer headers: the median of Server-Timing's total over the warm
    // requests, the counts of the last answer and the budgets the page declared. An answer without the headers (the error card of an unknown address) is not measured.
    async Task Measure(string page, string path, int expect, bool part = false)
    {
        string raw;
        // a fetch the browser cannot make ("Failed to fetch": the app dropped the connection, or the tab is on another origin) is a fault of this page, named, and the walk goes on (decision 572)
        try { raw = await Eval($$"""
            (async () => {
              const out = [];
              for (let i = 0; i < {{WarmRuns + MeasuredRuns}}; i++) {
                const r = await fetch({{JsonSerializer.Serialize(path)}}, { headers: { Accept: 'text/html'{{(part ? ", 'X-Base-Part': '1'" : "")}} }, redirect: 'manual' });
                await r.arrayBuffer();
                if (i >= {{WarmRuns}}) out.push([r.status, r.headers.get('server-timing'), r.headers.get('x-base-counts'), r.headers.get('x-base-budget')]);
              }
              return JSON.stringify(out);
            })()
            """); }
        catch (InvalidOperationException e)
        {
            var where = await Eval("location.href").ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : "?");
            timings.Add(new Timing(page, null, 0, 0, 0, 0, null, 0, expect) { Note = $"{path} could not be fetched from {where}: {e.Message}" });
            return;
        }
        var runs = JsonNode.Parse(raw)!.AsArray();
        var last = runs[^1]!.AsArray();
        var status = (int)last[0]!;
        var totals = runs.Select(r => Pick((string?)r![1], @"total;dur=([0-9.]+)")).Where(v => v is not null).Select(v => double.Parse(v!, System.Globalization.CultureInfo.InvariantCulture)).Order().ToList();
        if (totals.Count == 0) { timings.Add(new Timing(page, null, 0, 0, 0, 0, null, status, expect)); return; }
        int Count(string name) => int.Parse(Pick((string?)last[2], name + @"=(\d+)") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        (int, int, int)? budget = Pick((string?)last[3], @"calls=(\d+), trips=(\d+), kb=(\d+)") is not null
            ? (int.Parse(Pick((string?)last[3], @"calls=(\d+)")!), int.Parse(Pick((string?)last[3], @"trips=(\d+)")!), int.Parse(Pick((string?)last[3], @"kb=(\d+)")!)) : null;
        // the median of an even count is its lower middle one: a nearest rank, as scripts/measure.sh counts
        var limit = Pick((string?)last[3], @"ms=(\d+)") is { } ms ? double.Parse(ms, System.Globalization.CultureInfo.InvariantCulture) : ServerMsLimit;
        timings.Add(new Timing(page, totals[(totals.Count - 1) / 2], Count("calls"), Count("trips"), Count("statements"), Count("bytes"), budget, status, expect, limit));
    }

    // the seed rows, once the account exists
    async Task<bool> AfterSetup()
    {
        if (Environment.GetEnvironmentVariable("WALK_AFTER_SETUP") is not { Length: > 0 } after) return true;
        using var seed = Process.Start(new ProcessStartInfo(Bash()) { ArgumentList = { "-c", after } })!;
        await seed.WaitForExitAsync();
        return seed.ExitCode == 0;
    }

    // ---- the flow tests (docs/FLOWS.md) ----

    async Task<int> RunFlowsAsync()
    {
        // letters only: a token of digits (hex can be all digits) was taken for a reference number by an app that cleans names (finance dropped "307378" from "Flow shop 307378")
        var run = new string(RandomNumberGenerator.GetBytes(6).Select(b => (char)('a' + b % 26)).ToArray());
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        await Open(address + startPath);
        if (setupCode is not null && await Eval("location.pathname") == "/setup")
        {
            if (new Uri(address).Host is not ("localhost" or "127.0.0.1" or "[::1]")) { Console.Error.WriteLine("flows: the test account is only made on this machine (localhost)"); return 2; }
            var (who, pass) = ("walker", Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant());
            // the wizard of decision 802 up to its account card, then "Later" for the second factor
            await SetupToAccountAsync(setupCode, password: true);
            await Fill(("user", who), ("password", pass));
            await Navigate("document.querySelector('main form button[type=submit]').click()");
            if (await Eval("!!document.querySelector('.vals a[href^=\"/account/authenticator\"]')") != "true") { Console.Error.WriteLine("flows: the account was not made (an app that requires a second factor at the setup is not supported yet)"); return 2; }
            await Navigate("document.querySelector('.vals a:not([href^=\"/account/authenticator\"])').click()");
            if (!await AfterSetup()) { Console.Error.WriteLine("flows: the step after the setup failed (WALK_AFTER_SETUP)"); return 2; }
            (values["user"], values["password"]) = (who, pass);
        }

        var failed = 0;
        foreach (var flow in flows)
            foreach (var (width, height) in FlowSizes())
            {
                await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = width, ["height"] = height, ["deviceScaleFactor"] = 1, ["mobile"] = false });
                await cdp.Send("Page.navigate", new JsonObject { ["url"] = "about:blank" });
                values["run"] = run + "-" + width;
                var step = 0;
                try
                {
                    for (; step < flow.Steps.Count; step++) await Step(flow.Steps[step], values);
                    Console.WriteLine($"ok   {flow.Name} at {width} px ({flow.Steps.Count} steps)");
                }
                catch (Exception e) when (e is TimeoutException or InvalidOperationException or JsonException or WebSocketException)
                {
                    failed++;
                    // the step as the file has it, so a password in a variable is never printed
                    var line = $"FAIL {flow.Name} at {width} px, step {step + 1} \"{flow.Steps[step].Line}\": {Short(e.Message.Split('\n')[0])}";
                    var picture = Path.Combine(output, $"{flow.Name}-{width}.png");
                    try { File.WriteAllBytes(picture, Convert.FromBase64String((string)(await cdp.Send("Page.captureScreenshot", new JsonObject { ["format"] = "png" }))!["data"]!)); }
                    catch (Exception x) when (x is TimeoutException or InvalidOperationException or WebSocketException) { picture = "(no screenshot)"; }
                    Console.WriteLine(line);
                    File.AppendAllText(Path.Combine(output, "failures.txt"), line + " | " + picture + "\n");
                }
            }
        Console.WriteLine(failed == 0 ? $"flows: green ({flows.Count} flow(s) at {string.Join(", ", FlowSizes().Select(s => s.Width))} px)" : $"flows: red ({failed} failed; screenshots and failures.txt in {output})");
        return failed == 0 ? 0 : 1;
    }

    // the window sizes of the flows: 375 and 1440, or WIDTHS="600x900 760x900" (to look at one thing at other widths)
    (int Width, int Height)[] FlowSizes()
    {
        var sizes = (Environment.GetEnvironmentVariable("WIDTHS") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('x'))
            .Where(s => s.Length == 2 && int.TryParse(s[0], out _) && int.TryParse(s[1], out _)).Select(s => (int.Parse(s[0]), int.Parse(s[1]))).ToArray();
        return sizes.Length > 0 ? sizes : [(375, 812), (1440, 900)];
    }

    // a real click on the marked element of the flow's document (the mouse goes to where it is on the screen, a frame's own offset added)
    async Task FlowClick()
    {
        for (var i = 0; i < 40 && await Eval($"{Fd}.getAnimations().some((a) => a.timeline === document.timeline && a.playState === 'running' && a.effect?.getTiming().iterations !== Infinity)") == "true"; i++) await Task.Delay(100);
        var r = await Q($"(() => {{ const e = {Fd}.querySelector('[data-flow-target]'); if (!e) return null; e.scrollIntoView({{ block: 'center' }}); const b = e.getBoundingClientRect(), f = e.ownerDocument.defaultView.frameElement?.getBoundingClientRect(); return {{ x: b.x + b.width / 2 + (f?.x ?? 0), y: b.y + b.height / 2 + (f?.y ?? 0), w: b.width, h: b.height }}; }})()");
        if (r is null || (double)r["w"]! == 0 || (double)r["h"]! == 0) throw new InvalidOperationException("the marked element is gone or has no size");
        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
            await cdp.Send("Input.dispatchMouseEvent", new JsonObject { ["type"] = type, ["x"] = (double)r["x"]!, ["y"] = (double)r["y"]!, ["button"] = type == "mouseMoved" ? "none" : "left", ["clickCount"] = type == "mouseMoved" ? 0 : 1 });
        await Task.Delay(150);
    }

    async Task Step(FlowStep step, Dictionary<string, string> values)
    {
        // ${name}: the runner's own (run, user, password), else FLOW_name of the environment
        string Value(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\$\{(\w+)\}", m =>
        {
            var key = m.Groups[1].Value;
            return values.TryGetValue(key, out var v) ? v
                : Environment.GetEnvironmentVariable("FLOW_" + key) ?? throw new InvalidOperationException($"${{{key}}} has no value (FLOW_{key})");
        });
        var name = Value(step.Name);
        var value = Value(step.Value);
        switch (step.Verb)
        {
            case "open":
                await Open(address + name);
                break;
            case "fill":
                await Fill1(name, value);
                break;
            case "press key":
                // the key goes to the field that has the focus (the one the last fill used); Enter in a search field asks
                inflight.Clear(); Touch();
                if (name != "Enter") throw new InvalidOperationException("only the key Enter is known");
                await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyDown", ["key"] = "Enter", ["code"] = "Enter", ["windowsVirtualKeyCode"] = 13, ["text"] = "\r" });
                await cdp.Send("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyUp", ["key"] = "Enter", ["code"] = "Enter", ["windowsVirtualKeyCode"] = 13 });
                await Settle();
                break;
            case "press if there":
                if (!await Find("button", name, optional: true)) break;
                inflight.Clear(); Touch();
                await FlowClick();
                await Settle();
                break;
            case "press":
                await Find("button", name);
                inflight.Clear(); Touch();
                await FlowClick();
                await Settle();
                break;
            case "expect text":
                if (!await Wait($"{Fd}.body && ({Fd}.body.innerText + ' ' + [...{Fd}.querySelectorAll('textarea[readonly], input[readonly]')].map((f) => f.value).join(' ')).replace(/\\s+/g, ' ').toLowerCase().includes({JsonSerializer.Serialize(name.ToLowerInvariant())})"))
                    throw new InvalidOperationException($"the text is not on the page {await Eval(Fd + ".location.pathname + " + Fd + ".location.search")}");
                break;
            case "expect no text":
                if (!await Wait($"{Fd}.body && !({Fd}.body.innerText + ' ' + [...{Fd}.querySelectorAll('textarea[readonly], input[readonly]')].map((f) => f.value).join(' ')).replace(/\\s+/g, ' ').toLowerCase().includes({JsonSerializer.Serialize(name.ToLowerInvariant())})"))
                    throw new InvalidOperationException($"the text is still on the page {await Eval(Fd + ".location.pathname + " + Fd + ".location.search")}");
                break;
            case "expect url":
                // the path (with the query when the step names one); * stands for one segment
                var pattern = "^" + System.Text.RegularExpressions.Regex.Escape(name).Replace("\\*", "[^/?]+") + "$";
                var where = Fd + (name.Contains('?') ? ".location.pathname + " + Fd + ".location.search" : ".location.pathname");
                if (!await Wait($"new RegExp({JsonSerializer.Serialize(pattern)}).test({where})"))
                    throw new InvalidOperationException($"the address is {await Eval(where)}");
                break;
        }
    }

    // fills the field named by its label or accessible name, as a person types (a date, a list and a tick box are set as the browser's own controls do it)
    async Task Fill1(string name, string value)
    {
        await Find("field", name);
        var kind = await Eval($"(() => {{ const e = {Fd}.querySelector('[data-flow-target]'); return e.tagName === 'SELECT' ? 'select' : e.type; }})()");
        if (kind is "checkbox" or "radio")
        {
            var want = value.ToLowerInvariant() switch { "yes" or "on" => "true", "no" or "off" => "false", _ => throw new InvalidOperationException("a tick box takes yes or no") };
            if (await Eval($"{Fd}.querySelector('[data-flow-target]').checked") != want) await FlowClick();
            // a control that submits on change (a single choice of the category picker) takes the page away: a gone element or a page that is going counts as done, the next step waits for the new page
            string after;
            try { after = await Eval($"(() => {{ const e = {Fd}.querySelector('[data-flow-target]'); return e ? String(e.checked) : 'gone'; }})()"); }
            catch (InvalidOperationException) { after = "gone"; }
            if (after != want && after != "gone") throw new InvalidOperationException("the box did not change");
            if (after == "gone") await Settle();
            return;
        }
        var json = JsonSerializer.Serialize(value);
        const string changed = "e.dispatchEvent(new Event('input', { bubbles: true })); e.dispatchEvent(new Event('change', { bubbles: true }));";
        if (kind == "select")
        {
            if (await Eval($"(() => {{ const e = {Fd}.querySelector('[data-flow-target]'); const o = [...e.options].find((o) => o.text.trim() === {json} || o.value === {json}); if (!o) return 'no'; e.value = o.value; {changed} return 'ok'; }})()") != "ok")
                throw new InvalidOperationException($"the list has no entry '{value}'");
            return;
        }
        if (kind is "date" or "time" or "datetime-local" or "month" or "week" or "color" or "range")
            await Eval($"(() => {{ const e = {Fd}.querySelector('[data-flow-target]'); e.value = {json}; {changed} }})()");
        else
        {
            await Eval($"(() => {{ const e = {Fd}.querySelector('[data-flow-target]'); e.focus(); e.value = ''; {changed} }})()");
            await cdp.Send("Input.insertText", new JsonObject { ["text"] = value });
        }
        string now;
        try { now = await Eval($"(() => {{ const e = {Fd}.querySelector('[data-flow-target]'); return e ? 'v:' + e.value : 'gone'; }})()"); }
        catch (InvalidOperationException) { return; }       // the page went away under the typing (a field that submits at once)
        if (now != "gone" && now != "v:" + value) throw new InvalidOperationException("the field did not take the value");
    }

    // marks the first visible field or button with that name (data-flow-target), an open dialog first; waits for it, and for a button until nothing lies over it
    // optional: the step is left out when the thing is not there (a key that only one width has, such as the "⋮" of a phone); true when it was found
    async Task<bool> Find(string kind, string name, bool optional = false)
    {
        var script = $$"""
            ((kind, wanted) => {
              const D = {{Fd}};
              const norm = (s) => (s || '').replace(/\s+/g, ' ').replace(/\s*\*$/, '').trim();
              const byIds = (e) => (e.getAttribute('aria-labelledby') || '').split(/\s+/).map((i) => (D.getElementById(i) || {}).textContent || '').join(' ');
              const nameOf = (e) => norm(byIds(e)) || norm(e.getAttribute('aria-label')) || (kind === 'field'
                ? norm([...(e.labels || [])].map((l) => l.textContent).join(' ')) || norm(e.getAttribute('placeholder')) || norm(e.title)
                : norm(e.tagName === 'INPUT' ? e.value || e.alt : e.innerText) || norm(e.title));
              const what = kind === 'field' ? 'input:not([type=hidden]):not([type=submit]):not([type=button]):not([type=reset]):not([type=image]), textarea, select'
                : 'button, a[href], summary, input[type=submit], input[type=button], input[type=reset], input[type=image], [role=button], [role=link], [role=menuitem], [role=tab]';
              D.querySelectorAll('[data-flow-target]').forEach((e) => e.removeAttribute('data-flow-target'));
              const seen = [...D.querySelectorAll(what)].filter((e) => e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden' && !e.closest('[inert]'));
              const wants = wanted.split(' | ').map((w) => (/\S\*$/.test(w.trim()) ? norm(w) + '*' : norm(w)).toLowerCase());     // "More | Menu": the name differs between a phone and a wide screen
              // a "*" in a name stands for any text ("* Open": the count tile "12 Open", whose number changes)
              const same = (n, w) => w.includes('*') ? new RegExp('^' + w.split('*').map((x) => x.replace(/[.+?^${}()|[\]\\]/g, '\\$&')).join('.*') + '$').test(n) : n === w;
              const hits = seen.filter((e) => wants.some((w) => same(nameOf(e).toLowerCase(), w)));
              const e = hits.find((x) => x.closest('dialog[open], [role=dialog], :popover-open')) || hits[0];
              if (!e) return 'no visible ' + kind + ' named "' + wanted + '" on ' + D.location.pathname + ' (there: ' + [...new Set(seen.map(nameOf).filter(Boolean))].slice(0, 25).join(', ') + ')';
              if (e.disabled) return 'the ' + kind + ' "' + wanted + '" is disabled';
              e.setAttribute('data-flow-target', '');
              if (kind === 'button') {
                e.scrollIntoView({ block: 'center' });
                const b = e.getBoundingClientRect(), top = D.elementFromPoint(b.x + b.width / 2, b.y + b.height / 2);
                if (top && !e.contains(top)) return 'the button "' + wanted + '" lies under ' + top.tagName.toLowerCase() + (top.classList[0] ? '.' + top.classList[0] : '');
              }
              return 'ok';
            })({{JsonSerializer.Serialize(kind)}}, {{JsonSerializer.Serialize(name)}})
            """;
        var found = "";
        var began = Stopwatch.GetTimestamp();
        do
        {
            // a navigation that is under way can take the page away from under the script: ask again
            try { found = await Eval(script); } catch (InvalidOperationException e) { found = e.Message; }
            if (found == "ok") return true;
            await Task.Delay(100);
        }
        while (Stopwatch.GetElapsedTime(began) < TimeSpan.FromSeconds(optional ? 1 : 10));
        if (optional) return false;
        throw new InvalidOperationException(found);
    }

    async Task<bool> Wait(string condition)
    {
        var began = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(began) < TimeSpan.FromSeconds(10))
        {
            try { if (await Eval($"!!({condition})") == "true") return true; } catch (InvalidOperationException) { }
            await Task.Delay(100);
        }
        return false;
    }

    // after a press: whatever it started (a new page, a fetch) has come to rest
    async Task Settle()
    {
        var began = Stopwatch.GetTimestamp();
        await Task.Delay(200);
        while (Stopwatch.GetElapsedTime(began) < TimeSpan.FromSeconds(10)
            && !(inflight.IsEmpty && Stopwatch.GetElapsedTime(Interlocked.Read(ref lastActivity)) > TimeSpan.FromMilliseconds(500) && await Wait("document.readyState === 'complete'")))
            await Task.Delay(50);
    }

    static string? Pick(string? text, string pattern) => text is null ? null : System.Text.RegularExpressions.Regex.Match(text, pattern) is { Success: true } m ? m.Groups[1].Value : null;

    string Rel(string url) => url.StartsWith(address, StringComparison.Ordinal) ? url[address.Length..] : url;
}
catch (Exception e) when (e is not OperationCanceledException)
{
    // a fault of the walkthrough itself: say it and end with a code, so that the finally below always runs and the profile never stays behind (an unhandled exception may skip it)
    Console.Error.WriteLine("walkthrough failed: " + e);
    return 3;
}
finally
{
    if (browser is { HasExited: false }) { try { browser.Kill(true); await browser.WaitForExitAsync(); } catch (InvalidOperationException) { } }
    for (var i = 0; i < 20 && Directory.Exists(profile); i++) { try { Directory.Delete(profile, true); } catch (IOException) { await Task.Delay(100); } catch (UnauthorizedAccessException) { await Task.Delay(100); } }
}

// The pages file of an app: one path per line ("# " starts a comment; "{{select ...}}" is resolved later), "@start /path" the page a signed-in person lands on (default "/"), "@behaviours" asks for the behaviours of the
// start app's own pages (they always run in the base repository, where in-base is true). A line "403 /path" walks a page that answers that status on purpose and expects it.
static PageList ReadPageList(IEnumerable<string> lines, bool inBase)
{
    var start = "/"; var own = inBase; var paths = new List<string>();
    foreach (var raw in lines)
    {
        var line = raw.Trim();
        if (line.Length == 0 || line.StartsWith("# ", StringComparison.Ordinal) || line == "#") continue;
        if (line.StartsWith("@start ", StringComparison.Ordinal)) { var p = line[7..].Trim(); if (p.StartsWith('/')) start = p; continue; }
        if (line == "@behaviours") { own = true; continue; }
        paths.Add(line);
    }
    return new PageList(start, own, paths);
}

// the first page that shows a shell: "topbar" (an app with the top bar, no pill) or "pill" (the pill of a phone); "none" when no page shows one. The pages are looked at in order and the walk stops at the first.
static async Task<(string Frame, string? Path)> FirstShellPage(IEnumerable<string> paths, Func<string, Task<string>> look)
{
    foreach (var path in paths.Distinct())
        if (await look(path) is var frame && frame != "none") return (frame, path);
    return ("none", null);
}

// "403 /path" is a page that answers that status on purpose (a 4xx or 5xx from 400 to 599); anything else is the path alone, expected to answer 200
static (int Status, string Path) SplitStatus(string line)
{
    var space = line.IndexOf(' ');
    if (space == 3 && int.TryParse(line.AsSpan(0, 3), out var status) && status is >= 400 and <= 599 && line[4..].TrimStart().StartsWith('/')) return (status, line[4..].Trim());
    return (200, line);
}

// A flow file (docs/FLOWS.md): one step per line, "# " starts a comment. A line that is no step is refused before a browser starts.
static Flow ReadFlow(string name, IEnumerable<string> lines)
{
    var steps = new List<FlowStep>();
    var number = 0;
    foreach (var raw in lines)
    {
        number++;
        var line = raw.Trim();
        if (line.Length == 0 || line == "#" || line.StartsWith("# ", StringComparison.Ordinal)) continue;
        var verb = new[] { "open", "fill", "press key", "press if there", "press", "expect text", "expect no text", "expect url" }.FirstOrDefault(v => line.StartsWith(v + " ", StringComparison.Ordinal))
            ?? throw new FormatException($"line {number} is no step (open, fill, press, press if there, press key, expect text, expect no text, expect url): {line}");
        var rest = line[(verb.Length + 1)..].Trim();
        var value = "";
        if (verb == "fill")
        {
            var equals = rest.IndexOf('=');
            if (equals < 1) throw new FormatException($"line {number}: fill takes \"Field = value\": {line}");
            (rest, value) = (rest[..equals].Trim(), rest[(equals + 1)..].Trim());
        }
        if (verb is "open" or "expect url" && !rest.StartsWith('/')) throw new FormatException($"line {number}: a path starts with /: {line}");
        steps.Add(new FlowStep(verb, rest, value, line));
    }
    return steps.Count > 0 ? new Flow(name, steps) : throw new FormatException("the file has no step");
}

static string Short(string s) => (s.Length > 200 ? s[..200] + "..." : s).Replace('\n', ' ').Replace("|", "\\|");
// the shell for the seed and the SQL: WALK_BASH (walkthrough.sh names its own; on Windows a bare "bash" would start WSL), else bash
static string Bash() => Environment.GetEnvironmentVariable("WALK_BASH") is { Length: > 0 } b ? b : "bash";

// "#/" is home, "#/days" days, "#/items/1" items-1
static string PageName(string path)
{
    var name = new string([.. path.Trim('#', '/').Select(ch => char.IsAsciiLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '-')]).Trim('-');
    return name.Length == 0 ? "home" : name;
}

sealed record Flow(string Name, List<FlowStep> Steps);

sealed record FlowStep(string Verb, string Name, string Value, string Line);

sealed record PageList(string Start, bool OwnBehaviours, List<string> Paths);

sealed class View(string page, string name, int width)
{
    public string Page { get; } = page;
    public string Name { get; } = name;
    public int Width { get; } = width;
    public int? LoadMs { get; set; }
    public int ScrollWidth { get; set; }
    public bool Wide { get; set; }
    public int Tables { get; set; }
    public double Shift { get; set; }
    public string ShiftInfo { get; set; } = "";
    public bool Failed { get; set; }
    public string? Note { get; set; }
    /// <summary>Whether the page's script ran in this view (PAGE-01: every page is also walked without it).</summary>
    public bool Script { get; set; } = true;
    /// <summary>The status the page is expected to answer: 200, or 404 for the unknown address.</summary>
    public int Expect { get; set; } = 200;
    public bool HasContent { get; set; } = true;
    public bool HasTitle { get; set; } = true;
    public List<string> FormsWithoutSubmit { get; } = [];
    /// <summary>Visible elements that appeared or went between first paint and 1.5 s after the load (decision 878).</summary>
    public List<string> Changed { get; } = [];
    /// <summary>Those that only moved or changed their size (reported only).</summary>
    public List<string> Moved { get; } = [];
    public List<string> ButtonsWithoutIcon { get; } = [];
    /// <summary>Buttons in the page's head, and actions that stand twice (UI-25, decision 1091).</summary>
    public List<string> HeadKeys { get; } = [];
    public List<string> Twice { get; } = [];
    /// <summary>A dialog of the page with blocks closer than 6 px or a cut shadow (decision 1121, report only).</summary>
    public List<string> Dialog { get; } = [];
    /// <summary>How many cards have the accent fill (decision 387): more than one is a fault, the fill is for the one number that matters.</summary>
    public int FillCards { get; set; }
    /// <summary>Parts that stick out of their box or the window (UI-06) and the heights of explorer rows outside 32 to 36 px on a wide window (UI-17).</summary>
    public List<string> Sticking { get; } = [];
    /// <summary>Buttons, chips, nav items and icons that reach outside their clipping or rounded parent (look check, report only).</summary>
    public List<string> Clipped { get; } = [];
    /// <summary>The part that reaches furthest right when the page is wider than its window.</summary>
    public string WideBy { get; set; } = "";
    /// <summary>Buttons with a text whose text wraps or whose icon is off the text's line (look check, report only).</summary>
    public List<string> TextButtons { get; } = [];
    /// <summary>A tag, chip or badge with under 3 px to the text or part next to it on its line (KIT-06).</summary>
    public List<string> Touching { get; } = [];
    public List<int> BadRows { get; } = [];
    public List<string> Console { get; } = [];
    public List<string> Requests { get; } = [];
}

/// <summary>One visible element: its tag, its tag with classes (for the message) and its box.</summary>
sealed record Box(string Tag, string Name, double X, double Y, double W, double H)
{
    public override string ToString() => FormattableString.Invariant($"{Name} {X:0},{Y:0} {W:0}x{H:0}");
}

/// <summary>What the server said of a page in its answer headers: the median of its server time over the warm requests, and the counts of the last one, with the budgets the page declared.</summary>
sealed record Timing(string Page, double? Median, int Calls, int Trips, int Statements, int Bytes, (int Calls, int Trips, int Kb)? Budget, int Status, int Expect, double Limit = 30)
{
    public string? Note { get; init; }
}

/// <summary>The DevTools protocol over one WebSocket: a call gets its answer by its id, everything else is an event.</summary>
sealed class Cdp : IDisposable
{
    private readonly ClientWebSocket _ws = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> _waiting = new();
    private readonly SemaphoreSlim _write = new(1, 1);
    private int _next;
    public string? Session { get; set; }
    public event Action<string, JsonNode>? Event;

    public async Task ConnectAsync(string endpoint)
    {
        await _ws.ConnectAsync(new Uri(endpoint), CancellationToken.None);
        _ = Task.Run(ReadAsync);
    }

    public async Task<JsonNode?> Send(string method, JsonObject? parameters = null)
    {
        var id = Interlocked.Increment(ref _next);
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = answer;
        var message = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters ?? new JsonObject() };
        if (Session is not null) message["sessionId"] = Session;
        await _write.WaitAsync();
        try { await _ws.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None); }
        finally { _write.Release(); }
        return await answer.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }

    private async Task ReadAsync()
    {
        var buffer = new byte[1 << 16];
        using var message = new MemoryStream();
        try
        {
            while (_ws.State == WebSocketState.Open)
            {
                var part = await _ws.ReceiveAsync(buffer, CancellationToken.None);
                if (part.MessageType == WebSocketMessageType.Close) break;
                message.Write(buffer, 0, part.Count);
                if (!part.EndOfMessage) continue;
                var node = JsonNode.Parse(message.GetBuffer().AsSpan(0, (int)message.Length))!;
                message.SetLength(0);
                if ((int?)node["id"] is { } id && _waiting.TryRemove(id, out var answer))
                {
                    if (node["error"] is { } error) answer.TrySetException(new InvalidOperationException((string?)error["message"] ?? "protocol error"));
                    else answer.TrySetResult(node["result"]);
                }
                else if ((string?)node["method"] is { } method) Event?.Invoke(method, node["params"] ?? new JsonObject());
            }
        }
        catch (WebSocketException) { }
        catch (ObjectDisposedException) { }
        foreach (var w in _waiting.Values) w.TrySetException(new InvalidOperationException("the browser closed the connection"));
    }

    public void Dispose() { _ws.Dispose(); _write.Dispose(); }
}
