using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The made-up jobs of the catalogue's live sample of <see cref="JobKey"/> (/base/catalog/jobs): in memory, per person, at most <see cref="MostPeople"/> people, nothing outside this process. A job is its start time; where it is follows from the
/// clock. While one of a person's jobs runs, one ticker tells that person's stream (the region <c>jobs</c>, and every third time the region of the live-region example), at most a minute.
/// </summary>
internal sealed class CatalogueJobs(LiveHub hub, TimeProvider time)
{
    public const int MostPeople = 100;
    public const string Stream = "/api/live/catalog-jobs", Region = "jobs", RegionExample = "job-region", RegionPanel = "job-panel";

    public static string Topic(Guid person) => "catalog-jobs:" + person.ToString("N");

    /// <summary>The seconds a job takes; <c>c</c> fails after two the first time.</summary>
    private static readonly Dictionary<string, int> Seconds = new(StringComparer.Ordinal) { ["a"] = 5, ["b"] = 4, ["c"] = 4, ["ask"] = 4, ["row"] = 8, ["bar"] = 7, ["region"] = 9, ["all"] = 9, ["slow"] = 30, ["panel"] = 5 };

    private sealed class Person
    {
        public readonly Dictionary<string, (DateTimeOffset At, int Tries)> Jobs = new(StringComparer.Ordinal);
        public DateTimeOffset GoneUntil, Used;
        public bool Ticking;
    }

    private readonly Dictionary<Guid, Person> _people = [];
    private readonly Lock _gate = new();

    private Person Of(Guid id)
    {
        if (!_people.TryGetValue(id, out var p))
        {
            if (_people.Count >= MostPeople) _people.Remove(_people.MinBy(x => x.Value.Used).Key);
            _people[id] = p = new Person();
        }
        p.Used = time.GetUtcNow();
        return p;
    }

    /// <summary>Starts a job unless it runs or is done; <c>reset</c> forgets all, <c>gone</c> makes the source fail for twenty seconds.</summary>
    public void Press(Guid person, string job)
    {
        bool tick;
        lock (_gate)
        {
            var p = Of(person);
            if (job == "reset") { p.Jobs.Clear(); p.GoneUntil = default; return; }
            if (job == "gone") { p.GoneUntil = time.GetUtcNow().AddSeconds(20); return; }
            if (!Seconds.ContainsKey(job) || State(p, job).Name is "running" or "done") return;
            p.Jobs[job] = (time.GetUtcNow(), p.Jobs.TryGetValue(job, out var was) ? was.Tries + 1 : 1);
            tick = !p.Ticking;
            p.Ticking = true;
        }
        if (tick) _ = TickAsync(person);
    }

    private async Task TickAsync(Guid person)
    {
        var topic = Topic(person);
        for (var i = 1; i <= 90; i++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(700), time);
            bool running;
            lock (_gate) { var p = Of(person); running = Seconds.Keys.Any(k => State(p, k).Name == "running"); if (!running || i == 90) p.Ticking = false; }
            hub.PublishRegion(topic, Region);
            hub.PublishRegion(topic, RegionPanel);
            if (i % 3 == 0 || !running) hub.PublishRegion(topic, RegionExample);
            if (!running) return;
        }
    }

    private JobKeyState State(Person p, string job)
    {
        if (!p.Jobs.TryGetValue(job, out var j)) return JobKeyState.Ready;
        var past = (time.GetUtcNow() - j.At).TotalSeconds;
        var all = Seconds[job];
        if (job == "c" && j.Tries == 1 && past >= 2) return JobKeyState.Failed("catalog.jobs.failed");
        if (past >= all) return JobKeyState.Done(href: "/base/catalog?only=job-key");
        if (job == "b") return JobKeyState.Running();
        var percent = (int)(past * 100 / all);
        return job == "all" ? JobKeyState.Running(percent, step: Math.Min(3, 1 + percent / 34), of: 3) : JobKeyState.Running(percent);
    }

    public JobKeyState State(Guid person, string job) { lock (_gate) return State(Of(person), job); }
    public bool Gone(Guid person) { lock (_gate) return Of(person).GoneUntil > time.GetUtcNow(); }
    public bool Running(Guid person) { lock (_gate) { var p = Of(person); return Seconds.Keys.Any(k => State(p, k).Name == "running"); } }
    public int Done(Guid person) { lock (_gate) { var p = Of(person); return Seconds.Keys.Count(k => State(p, k).Name == "done"); } }
    /// <summary>The same job as a job panel reads it; null when it was never started.</summary>
    public JobProgress? Progress(Guid person)
    {
        var s = State(person, "panel");
        return s.Name switch { "running" => new("running", "copy", (s.Percent ?? 0) / 20, 5, null), "done" => new("done", null, 5, 5, null), _ => null };
    }

    public long Beat() => time.GetUtcNow().ToUnixTimeSeconds() % 1000;

    // ---- the markup the page and its parts share ----

    public const string Path = "/base/catalog/jobs", PartPath = "/base/catalog/jobs/part", RegionPath = "/base/catalog/jobs/region", PanelPage = "/base/catalog/jobs/panel", PanelPart = "/base/catalog/jobs/panel/part";

    public static JobPanel Panel(JobProgress? job) => new(job, PanelPage, PanelPage) { StepPrefix = "catalog.job.step." };

    private JobKey Key(Guid person, string job, string label) => new(Path, label)
    {
        Id = "cat-job-" + job, State = State(person, job), Fields = [("job", job)], Source = PartPath, Stream = Stream, Region = Region, Parts = ["job-count"], PhoneRound = job == "row",
    };

    public JobKey A(Guid person) => Key(person, "a", "catalog.live.jobkey.update");
    public JobKey B(Guid person) => Key(person, "b", "catalog.live.jobkey.update");
    public JobKey C(Guid person) => Key(person, "c", "catalog.live.jobkey.update");
    public JobKey Slow(Guid person) => Key(person, "slow", "catalog.live.jobkey.update");
    public JobKey Row(Guid person) => Key(person, "row", "catalog.live.jobkey.update");
    /// <summary>The key as an action of the page's bar (<see cref="ActionBar"/>): in the top bar of a phone, in the bar of a computer.</summary>
    public JobKey Bar(Guid person) => Key(person, "bar", "catalog.live.jobkey.update");

    public JobKey Ask(Guid person) => new(Path, "catalog.live.jobkey.update")
    {
        Id = "cat-job-ask", State = State(person, "ask"), Fields = [("job", "ask")], Question = Path + "?ask=1", Source = PartPath, Stream = Stream, Region = Region, Parts = ["job-count"],
    };

    public JobKey All(Guid person) => new(Path, "catalog.live.jobkey.all")
    {
        Id = "cat-job-all", State = State(person, "all"), Fields = [("job", "all")], Counts = true, Source = PartPath, Stream = Stream, Region = Region, Parts = ["job-count"],
    };

    /// <summary>The key inside the live region: no source of its own, the region brings its state.</summary>
    public IComponent InRegion(Guid person) => new El(Tag.Div,
        new JobKey(Path, "catalog.live.jobkey.update") { Id = "cat-job-region", State = State(person, "region"), Fields = [("job", "region")] },
        new El(Tag.P, new Say("catalog.jobs.beat", ("n", Beat().ToString(System.Globalization.CultureInfo.InvariantCulture)))).Class("muted")).Class("cluster");

    public IComponent Count(Guid person) => new SwapPart("job-count", new El(Tag.P, new Say("catalog.jobs.count", ("n", Done(person).ToString(System.Globalization.CultureInfo.InvariantCulture)))).Class("muted"));
}

/// <summary>The keys of the page that follow their job, as they are now: what their source answers.</summary>
[Part(CatalogueJobs.PartPath, Permissions.Session)]
internal sealed class CatalogueJobsPart(CatalogueJobs jobs) : Part
{
    private Guid _who;

    public override ValueTask Load(PageContext c)
    {
        _who = c.Caller!.UserId;
        if (jobs.Gone(_who)) c.Fail(Error.TooMany(1));          // the "gone" switch: the source does not answer
        return ValueTask.CompletedTask;
    }

    public override IComponent Define() => new El(Tag.Div, jobs.A(_who), jobs.B(_who), jobs.C(_who), jobs.Ask(_who), jobs.Slow(_who), jobs.Row(_who), jobs.All(_who), jobs.Bar(_who));
}

[Part(CatalogueJobs.RegionPath, Permissions.Session)]
internal sealed class CatalogueJobsRegionPart(CatalogueJobs jobs) : Part
{
    private Guid _who;

    public override ValueTask Load(PageContext c)
    {
        _who = c.Caller!.UserId;
        return ValueTask.CompletedTask;
    }

    public override IComponent Define() => jobs.InRegion(_who);
}

/// <summary>The live sample of <see cref="JobKey"/>: keys whose made-up jobs really run when pressed. Without script the post leads back here.</summary>
[Page(CatalogueJobs.Path, Permissions.Session)]
[Budget(Kb = 120)]
internal sealed class CatalogueJobsPage(CatalogueJobs jobs) : Page
{
    private Guid _who;
    private bool _ask;

    public override ValueTask Load(PageContext c)
    {
        _who = c.Caller!.UserId;
        _ask = c.Query("ask") == "1";
        return ValueTask.CompletedTask;
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        jobs.Press(c.Caller!.UserId, form.Get("job") ?? "");
        return ValueTask.FromResult(PageResult.Redirect(CatalogueJobs.Path));
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.jobs.title");
        if (_ask)
        {
            page.Add(new ConfirmDialog("catalog.jobs.ask", [new Muted("catalog.jobs.ask_text")], "catalog.live.jobkey.update", CatalogueJobs.Path, CatalogueJobs.Path, danger: false, icon: Ic.Refresh) { Fields = [new HiddenField("job", "ask")] });
            return;
        }
        var app = new ShelfApp("Notes", "/base/catalog") { Line = "example.com", Action = jobs.Row(_who) };
        page.Add(new El(Tag.Div,
            jobs.Count(_who),
            new El(Tag.Div, jobs.A(_who), jobs.B(_who), jobs.C(_who), jobs.Ask(_who), jobs.Slow(_who)).Class("cluster"),
            new Card(null, jobs.All(_who)),
            new AppShelf("Apps", [app]) { TwoPlaces = true },
            new LiveRegion(CatalogueJobs.RegionExample, CatalogueJobs.RegionPath, CatalogueJobs.Stream, jobs.InRegion(_who)),
            new El(Tag.Div, new PostButton(CatalogueJobs.Path, "catalog.jobs.gone") { Fields = [("job", "gone")] }, new PostButton(CatalogueJobs.Path, "catalog.jobs.reset") { Fields = [("job", "reset")] }).Class("cluster")).Class("stack"));
        page.Add(new ActionBar(null, null, jobs.Bar(_who)) { Pill = true });
        if (jobs.Running(_who)) page.Add(new NoScriptRefresh(2));
    }
}

/// <summary>The panel of the sample's job, as the live region of <see cref="CatalogueJobPanelPage"/> asks for it.</summary>
[Part(CatalogueJobs.PanelPart, Permissions.Session)]
internal sealed class CatalogueJobPanelPart(CatalogueJobs jobs) : Part
{
    private JobProgress? _job;

    public override ValueTask Load(PageContext c)
    {
        _job = jobs.Progress(c.Caller!.UserId);
        return ValueTask.CompletedTask;
    }

    public override IComponent Define() => CatalogueJobs.Panel(_job);
}

/// <summary>A job page (<see cref="JobPanel"/> in a live region): when the job ends, the page loads again and shows the result (JobPanel.js).</summary>
[Page(CatalogueJobs.PanelPage, Permissions.Session)]
internal sealed class CatalogueJobPanelPage(CatalogueJobs jobs) : Page
{
    private JobProgress? _job;

    public override ValueTask Load(PageContext c)
    {
        _job = jobs.Progress(c.Caller!.UserId);
        return ValueTask.CompletedTask;
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        jobs.Press(c.Caller!.UserId, form.Get("job") == "reset" ? "reset" : "panel");
        return ValueTask.FromResult(PageResult.Redirect(CatalogueJobs.PanelPage));
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.jobs.panel");
        if (_job is null) { page.Add(new PostButton(CatalogueJobs.PanelPage, "catalog.live.jobkey.update")); return; }
        page.Add(new LiveRegion(CatalogueJobs.RegionPanel, CatalogueJobs.PanelPart, CatalogueJobs.Stream, CatalogueJobs.Panel(_job)));
        if (_job.Value.State == "done")
            page.Add(new El(Tag.Div, new El(Tag.P, new T("catalog.jobs.result")), new PostButton(CatalogueJobs.PanelPage, "catalog.jobs.reset") { Fields = [("job", "reset")] }).Class("stack").Set(Attr.Id, "job-result"));
    }
}
