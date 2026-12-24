using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Adopt;

// Slice 2, "Übernehmen" (DECISIONS 59, 68): what is found, what the app makes of it, what the pages show. The settings of a stack (the .env text) never stand in a record that a page or a tool gets: they stay in <see cref="Analysis"/>.

/// <summary>One container of a Compose project that runs (or ran) on this machine.</summary>
public sealed record FoundContainer(string Name, string? Service, string State, bool Running);

/// <summary>
/// A Compose project as Docker's labels tell of it: its name, the folder it was started from and the files it was started with (the host's own paths, as Compose recorded them), its containers, and whether one of them carries the family's label.
/// </summary>
public sealed record FoundProject(string Name, string? WorkingDir, IReadOnlyList<string> ConfigFiles, IReadOnlyList<FoundContainer> Containers, bool FamilyLabel);

/// <summary>A health check as the container declares it (the words Compose writes).</summary>
public sealed record RebuildHealth(IReadOnlyList<string> Test, string? Interval, string? Timeout, int Retries);

/// <summary>
/// What of one running container goes into a rebuilt Compose file (from the engine's inspect): the image with its fingerprint, the NAMES of the environment (never a value), the ports, the mounts, the networks, the restart policy, the labels
/// that are not the image's own and the health check when it differs from the image's. <see cref="CommandDiffers"/> says that the start command or the entry point is not the image's: it is not written (a command may carry a secret) and the
/// page says so. The last three members are for the drift check (decision 185) and nothing else: every value of the environment, the names that are not the image's own (a name the image has with another value counts) and every
/// label; null when a value could not be read whole. They never reach a page, a log or a history line.
/// </summary>
public sealed record RebuildService(string Service, string? Image, IReadOnlyList<string> EnvNames, IReadOnlyList<PortMap> Ports, IReadOnlyList<MountInfo> Mounts, IReadOnlyList<string> Networks, string? NetworkMode,
    string? Restart, string? User, IReadOnlyList<KeyValuePair<string, string>> Labels, RebuildHealth? Health, IReadOnlyList<string> DependsOn, bool CommandDiffers,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyDictionary<string, string>? EnvAll = null, [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? EnvOwn = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyDictionary<string, string>? LabelsAll = null,
    // decision 230, for the comparison of a file with what runs and nothing else (values are compared, never printed): network aliases beyond the container's own names and fixed addresses (each "network|value"), everything else its inspect says beyond the
    // engine's own defaults (<see cref="DockerApp.Drift.Traits"/>), the same of its image, and the fields of the inspect the app does not know
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? Aliases = null, [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? Addresses = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlySet<string>? Traits = null, [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlySet<string>? ImageTraits = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? Unknown = null);

/// <summary>A rebuilt file: the text, the same file as Compose would render it (what <see cref="DockerApp.Stacks.ComposeCheck"/> reads), and the names of the environment that have no value in it.</summary>
public sealed record RebuiltFile(string Yaml, string ConfigJson, IReadOnlyList<string> EnvNames, IReadOnlyList<string> CommandDiffers);

/// <summary>Where the file of a project came from: <c>file</c> (read under a root, <see cref="Root"/> and <see cref="Relative"/> say where) or <c>rebuilt</c> (made from what runs; <see cref="Reason"/> says why the file was not read).</summary>
public sealed record AdoptSource(string Kind, string? Root = null, string? Relative = null, string? Reason = null)
{
    public bool Rebuilt => Kind == "rebuilt";
}

/// <summary>Something the owner should know that is no rule of the check: a code and where (a service, or nothing).</summary>
public sealed record AdoptNote(string Code, string? Where = null);

/// <summary>The whole look at one project: its file (or the rebuilt one), the settings found beside it (sealed at the adopt, never shown), the check, what blocks and what is only worth a look.</summary>
public sealed record Analysis(FoundProject Project, AdoptSource Source, string Compose, string Env, int EnvCount, IReadOnlyList<string> NeedValues, CheckResult? Check, IReadOnlyList<string> Blockers, IReadOnlyList<AdoptNote> Notes,
    IReadOnlyDictionary<string, string> Digests, string Kind)
{
    /// <summary>
    /// What the owner looked at, as one fingerprint: the adopt takes over only what still has this fingerprint (nothing is taken over unseen, DECISIONS 59). It also covers the exceptions a one-click take-over would grant (decision 80), so one
    /// that was revoked between the page and the click is never granted again unseen.
    /// </summary>
    public string Seen => Fingerprint(Compose, Env, (Check?.Refusals ?? []).Select(f => f.Needs?.WithImage).OfType<string>().Distinct().Order(StringComparer.Ordinal));

    public static string Fingerprint(string compose, string env, IEnumerable<string> grants) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(compose + "\0" + env + "\0" + string.Join('\n', grants)))).ToLowerInvariant()[..32];

    /// <summary>Nothing blocks and no rule refuses.</summary>
    public bool CanAdopt => Blockers.Count == 0 && Check is { Ok: true };
}

/// <summary>One row of the list: what a person needs to decide whether to look.</summary>
public sealed record AdoptRow(string Name, int Containers, int Running, StackTag Tag, AdoptSource Source, int Refusals, int Warnings, bool Blocked, string Kind);

/// <summary>What the list shows. <see cref="Error"/> is a fixed code when Docker could not be asked.</summary>
public sealed record AdoptList(string? Error, IReadOnlyList<AdoptRow> Rows);

/// <summary>The page of one project: its row, the file as text, the findings, the notes, how many settings were found beside it, the names that need a value, and the fingerprint of what is shown.</summary>
public sealed record AdoptDetail(AdoptRow Row, string Compose, IReadOnlyList<Finding> Refusals, IReadOnlyList<Finding> Warnings, IReadOnlyList<string> Blockers, IReadOnlyList<AdoptNote> Notes, int EnvCount, IReadOnlyList<string> NeedValues, string Seen,
    IReadOnlyList<Finding> Allowed);

public sealed record AdoptName(string Name);

/// <summary>What the owner decided on the page of a project: the kind, a note, and the fingerprint of what was shown. <see cref="WithExceptions"/>: also allow, as exceptions of this stack, everything the check refused that an exception can allow (decision 80; a person in the browser only). <see cref="MachineFresh"/>: the caller has just looked at the machine (take over all does it once for all its stacks), so it is not looked at again.</summary>
public sealed record AdoptInput(string Name, string Kind, string Note, string Seen, bool WithExceptions = false, bool MachineFresh = false)
{
    public Base.Core.Error? Check()
    {
        var v = new Base.Core.Validator();
        if (!StackNames.IsValid(Name)) v.Fail("name", Base.Core.Validator.NotValid);
        v.OneOf("kind", Kind, StackNames.Kinds);
        v.OptionalText("note", Note, 500);
        if (Seen is not { Length: 32 }) v.Fail("seen", Base.Core.Validator.NotValid);
        return v.Error;
    }
}

/// <summary>The stack that was taken over and the version it got.</summary>
public sealed record Adopted(string Name, int Version);

/// <summary>One stack that "Take over all" would take over (decision 81): its fingerprint (what the owner is shown here), the kind, the exceptions it would be granted (short words) and how many warnings it has.</summary>
public sealed record AdoptAllItem(string Name, string Kind, string Seen, IReadOnlyList<string> Grants, int Warnings);

/// <summary>A stack that "Take over all" leaves out and why: <c>core</c>, <c>refused</c> (a rule no exception can allow, or a check that failed), <c>env_unreadable</c>, <c>file_unreadable</c>, <c>needs_values</c> (a rebuilt file, or one with settings that have no value) or <c>blocked</c>.</summary>
public sealed record AdoptAllLeft(string Name, string Reason);

/// <summary>What "Take over all" would do: who is taken over and who is left out. <see cref="Error"/> is a fixed code when Docker could not be asked.</summary>
public sealed record AdoptAllPlan(string? Error, IReadOnlyList<AdoptAllItem> Items, IReadOnlyList<AdoptAllLeft> Left);

/// <summary>One stack's end in a take-over of all: <see cref="Code"/> is null when it was taken over, else the code of what stopped it.</summary>
public sealed record AdoptAllOutcome(string Name, string? Code);
