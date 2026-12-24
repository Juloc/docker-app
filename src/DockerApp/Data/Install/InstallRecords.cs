using DockerApp.Actions;
using DockerApp.Stacks;

namespace DockerApp.Install;

/// <summary>
/// What an app's catalog entry says about installing it (decision 73): the image's NAME (the version and its fingerprint come from the entry's versions), the Compose file with the word <c>{{image}}</c> where the image stands, the service and port the
/// proxy points at, whether it needs a database on the shared server, the defaults of its address, and the exceptions it needs (applied only when a person says yes). Read strictly by <see cref="CatalogFile"/>.
/// </summary>
public sealed record CatalogInstall(string AppId, string Label, string Image, string Compose, string Service, int Port, bool Database, string Reach, bool Protected, IReadOnlyList<StackException> Exceptions,
    string DataVolume = "data", int DataUser = 10020, IReadOnlyDictionary<string, string>? ExtraImages = null, IReadOnlyList<string>? OwnedNetworks = null,
    IReadOnlyDictionary<string, string>? Summary = null, string? Symbol = null, IReadOnlyList<string>? HubScopes = null)
{
    /// <summary>The further images of the entry by name (<c>{{image:name}}</c> in the Compose text): the name without tag or fingerprint.</summary>
    public IReadOnlyDictionary<string, string> Images { get; } = ExtraImages ?? new Dictionary<string, string>();

    /// <summary>The named, non-external networks the stack may create and own although a core or protected stack's name is their prefix (<c>owns_networks</c>).</summary>
    public IReadOnlyList<string> OwnsNetworks { get; } = OwnedNetworks ?? [];
}

/// <summary>
/// The link of a new app to the hub, as JulOS's store hands it over (decision 79): the hub's origin, optionally the inner address the app's container reaches it by (<c>hubInner</c>, decision 406 of the base) and the one-time code the hub made for this app's address. The code is a secret: it is written once into the app's <c>install.json</c> and nowhere else,
/// and this record never prints it (a log of the record, an exception, a history line).
/// </summary>
public sealed record HubLink(string Hub, string Code, string? HubInner = null)
{
    private bool PrintMembers(System.Text.StringBuilder builder) { builder.Append("Hub = ").Append(Hub).Append(", Code = ***"); return true; }
}

/// <summary>Where an install comes from: the catalog (<c>catalog</c>) or a person's file (<c>foreign</c>).</summary>
public sealed record ForeignSpec(string Compose, string Env);

/// <summary>What one install or uninstall is asked to do. <see cref="Host"/> is the full name of the address (null: the person is asked, or the proposal is used; with <see cref="AutoAddress"/> the proposal is taken without asking, as a tool does; <see cref="DeleteData"/> makes an uninstall delete the volumes, with a copy, and the database), <see cref="Reach"/> and <see cref="Protected"/> null take the entry's defaults; <see cref="AllowExceptions"/> is a person's yes and is honoured only from a browser.</summary>
public sealed record InstallRequest(string App, string? Host, string? Reach, bool? Protected, bool AllowExceptions, ForeignSpec? Foreign = null, HubLink? Link = null, bool Replace = false, bool TakeLeftover = false, bool AutoAddress = false, bool DeleteData = false, string? MoveFrom = null, IReadOnlyDictionary<string, string>? Variables = null, bool HomeOnly = false);

/// <summary>The question an install waits for: what the person has to confirm (<c>exceptions</c>: the entry's exceptions; <c>address</c>: the proposal of the address).</summary>
public sealed record InstallQuestion(string Key, string? Host, string? Label, IReadOnlyList<StackException> Exceptions);

/// <summary>An install or an uninstall as the page and the door show it. Nothing in it is a secret: the database's password is never here.</summary>
public sealed record InstallView(string Id, string Kind, string App, string Person, IReadOnlyList<StepView> Steps, DateTimeOffset Started, DateTimeOffset? Finished, string? Outcome,
    string? Address, string? AddressState, IReadOnlyList<string> Kept, IReadOnlyList<string> Warnings, InstallQuestion? Question, bool Foreign, bool Replace = false, bool Sourced = false)
{
    /// <summary>Where a person answers the open question (a relative address of this app), null when nothing is asked: the store shows it as a link, it never answers itself (decision 73).</summary>
    public string? AnswerHref => Question is null ? null : "/installs/" + Id + "/answer";

    public bool Done => Outcome is not null;
    public bool Succeeded => Outcome is "ok" or "ok_no_address" or "ok_address_pending" or "address_failed" or "data_left";
    /// <summary>0 to 100 from the real steps and the pull, never going back (decision 238); null when the job cannot say.</summary>
    public int? Percent { get; init; }

    /// <summary>The plain sentence of an outcome whose reason is known (decision 240), else null.</summary>
    public LocalText? Reason { get; init; }
}

/// <summary>An app of the catalog that can be installed, as the list shows it. <see cref="Leftover"/> (door field <c>leftover</c>, left out when not true): a kept row without any container on the machine, which counts as not installed and which a person's install replaces.</summary>
public sealed record CatalogApp(string Id, string Label, string? Version, bool Installed, bool Database, string Reach, bool Protected, int ExceptionCount, string? Blocked, bool System = false, IReadOnlyDictionary<string, string>? Summary = null, string? Symbol = null, IReadOnlyList<string>? HubScopes = null, bool? Leftover = null, string? Address = null, bool? Foreign = null, string? Source = null, string? RunningVersion = null, bool? DockerAccess = null,
    string? IconUrl = null, IReadOnlyList<CatalogShot>? Screenshots = null, string? Category = null, string? Homepage = null, string? Path = null,
    string? SourceUrl = null, LocalText? Description = null, LocalText? ReleaseNotes = null, IReadOnlyList<LocalText>? Features = null, string? AddedAt = null, string? UpdatedAt = null, LocalText? Labels = null,
    // decision 252: why a renewal would be refused now (left out when not), and when that was looked at
    string? RenewBlocked = null, DateTimeOffset? RenewCheckedAt = null);

/// <summary>A screenshot of a foreign entry as the store's list names it: the path of the door that serves it (no foreign address) and its caption.</summary>
public sealed record CatalogShot(string Url, string? Caption = null);

public sealed record CatalogList(IReadOnlyList<CatalogApp> Apps, string State, bool CaddyConnected, bool DatabaseConfigured)
{
    /// <summary>A promise to the store (decision 228), not a setting: a reinstall keeps the stack file's own changes or refuses with a reason (decision 226), and never moves a database to another major (decision 221). The store starts reinstalls when it reads it.</summary>
    public bool RenewKeeps => true;

    /// <summary>A promise to the store (decision 252): several apps may be renewed one after another; a blocked one is left alone, one that does not come up is put back, the others are renewed with their data.</summary>
    public bool RenewAll => true;
}

/// <summary>What the confirm page shows before an install: the entry, the proposal of an address (null when Caddy is not connected or does not answer) and where things stand.</summary>
public sealed record InstallPlan(CatalogApp App, IReadOnlyList<StackException> Exceptions, string? ProposedHost, string? ProposedLabel, string? Domain, bool CaddyConnected, string? CaddyCode, bool DatabaseConfigured, IReadOnlyList<EntryVariable>? Asked = null, bool NeedsHub = false);

public sealed record AppName(string App);
public sealed record InstallId(string Id);

/// <summary>The store's uninstall (the door): <see cref="DeleteData"/> true removes the volumes (after a copy) and the database too; absent or false keeps the data. The store's tap is the person's confirmation (decision 196).</summary>
public sealed record DoorUninstallInput(string App, bool? DeleteData = null);

/// <summary>A person's start of an install (the confirm page) or the store's (the door, where <c>AllowExceptions</c> is never read).</summary>
public sealed record InstallInput(string App, string? Host, string? Reach, bool? Protected, bool AllowExceptions, bool Replace = false, IReadOnlyDictionary<string, string>? Variables = null);

/// <summary>The answer to a question an install waits for (a person, in the browser).</summary>
public sealed record InstallAnswer(string Id, string? Host, string? Reach, bool? Protected, bool AllowExceptions);

public sealed record InstallStarted(string Id);

/// <summary>The sanitised words of a foreign program's file for the AI: the names of the settings, never their values.</summary>
public sealed record ForeignInput(string Name, string Compose, string Env, bool WithAi = true);

/// <summary>What the check of a foreign program's file said and, when it was asked, what the AI thought: <see cref="Ai"/> is the text or null, <see cref="AiCode"/> says why there is none (<c>ai_off</c>, <c>ai_limit</c>, ...).</summary>
public sealed record ForeignReview(string Name, string Compose, IReadOnlyList<Finding> Refusals, IReadOnlyList<Finding> Warnings, IReadOnlyList<string> Images, IReadOnlyList<string> Services, string? Ai, string? AiCode, bool AiAsked);

/// <summary>What the settings page of the connection to Caddy shows: whether a key is set (never the key) and the address in use.</summary>
public sealed record CaddyConnection(bool KeySet, string Address, IReadOnlyDictionary<string, string> Stored);

/// <summary>The key of the connection to Caddy: a new one (<c>cdy_...</c>), nothing (keep what is there) or <see cref="Remove"/>.</summary>
public sealed record CaddyKeyInput(string? Key, bool Remove);

/// <summary>The store's start of an install through the door (decision 73), or with <see cref="Connect"/> (decision 163) the connect of an app that runs without a route and a link to the hub: the app, an address if it chose one, how it is reached. There is no field for the exceptions: only a person says yes to them.</summary>
public sealed record DoorStartInput(string App, string? Host, string? Reach, bool? Protected, HubLink? HubLink = null, bool Replace = false, bool Connect = false);

/// <summary>Caddy's proposal for an app's address and the catalog's defaults for it, before an install (the door's <c>GET /proposal/{app}</c>).</summary>
public sealed record AddressChoice(string Host, string Label, string Domain, string Reach, bool Protected);

/// <summary>A network the take-over would let the stack join by an exception, and, when it belongs to a core or protected stack, which one (decision 118).</summary>
public sealed record TakeInNetwork(string Name, string? Stack);

/// <summary>
/// What the question page before taking a running stack into the store shows (decision 117): the app, the catalog version it would run, the refusal (a fixed code, or null) with the volume keys or setting names it lists, the volumes that are kept and
/// copied, the containers that are replaced, the exceptions a person would grant and, among them, the networks (with the core stack whose they are). <see cref="Core"/> says the stack is part of the machine's core. Names and codes only.
/// </summary>
public sealed record TakeInPlan(string App, string Label, string? Version, string? Refusal, IReadOnlyList<string> MissingVolumes, IReadOnlyList<string> MissingEnv, IReadOnlyList<StackException> Grant,
    IReadOnlyList<TakeInNetwork> Networks, IReadOnlyList<string> Volumes, IReadOnlyList<string> Containers, bool Core, bool Kept);

/// <summary>A person's take-over of a running stack into the store: the app, the yes (<see cref="Confirmed"/>, after the question page) and an optional host for the address (empty: no address step).</summary>
public sealed record TakeInInput(string App, bool Confirmed = false, string? Host = null);

// ---- the tools of the install (decision 167)

/// <summary>A tool's install of an app of the catalog: the host (empty: Caddy's proposal is taken without asking), how it is reached and whether Caddy's sign-in guards it. No field for the exceptions: only a person says yes to them.</summary>
public sealed record InstallAppInput(string App, string? Host = null, string? Reach = null, bool? Protected = null, bool? Link = null);

/// <summary>A tool's install that asks the person: any entry and reach; <see cref="Reinstall"/> renews an installed app from its current entry.</summary>
public sealed record InstallFromSourceInput(string App, string? Host = null, string? Reach = null, bool? Protected = null, bool? Link = null, bool? Reinstall = null);

/// <summary>The answer of a tool that starts a job of the install desk: its id and, for an install or a connect, <c>hubLink</c>: <c>linked</c> (the install hands the code over), <c>pending:&lt;rights&gt;</c> (linked; the owner grants those on JulOS's tile) or <c>missing</c> with <see cref="Reason"/>, the code that says why (decision 177).</summary>
public sealed record AppJobStarted(string Id, string? HubLink = null, string? Note = null, string? Reason = null);

/// <summary>A tool's uninstall: the data (volumes, database) stays. <see cref="DeleteData"/> is not accepted (a call that sets it is refused and told to use uninstall_app_delete_data).</summary>
public sealed record UninstallInput(string App, bool? DeleteData = null);

/// <summary>A tool's uninstall that deletes the data (volumes and database) for good; the hub asks the person once per call.</summary>
public sealed record UninstallDeleteDataInput(string App);

/// <summary>A tool's connect (the route, the hub link and a restart of the current version); <see cref="Link"/> false connects without the link, true refuses when no code can be had, null links when it can.</summary>
public sealed record ConnectAppInput(string App, string? Host = null, bool? Link = null);

/// <summary>The stack whose link to the hub is asked.</summary>
public sealed record LinkStateInput(string Stack);

/// <summary>Whether the stack's stored address is linked at the hub, by which app and with which rights.</summary>
public sealed record LinkStateView(bool Linked, string? App, IReadOnlyList<string> Scopes, string Address);

/// <summary>A tool's route for a stack that has none: the host (empty: Caddy's proposal).</summary>
public sealed record StackAddressInput(string Stack, string? Host = null, bool Move = false);

/// <summary>A tool's or a person's change of how a stack is reached: "home" or "internet".</summary>
public sealed record StackReachInput(string Stack, string Reach);

/// <summary>The answer of a reach change: the job that puts the route again and the reach it asks for.</summary>
public sealed record ReachStarted(string Id, string Stack, string Reach);

/// <summary>The job that sets a stack's route and the address it asks Caddy for.</summary>
public sealed record AddressStarted(string Id, string Stack, string Address);

/// <summary>A tool's take-over of a running stack into the store (no yes to ask: the call is the act).</summary>
public sealed record TakeOverStackInput(string Stack, string? Host = null);

/// <summary>Removes the shared database of an app: the app's id. The hub asks the person once per call.</summary>
public sealed record RemoveDatabaseToolInput(string App);
