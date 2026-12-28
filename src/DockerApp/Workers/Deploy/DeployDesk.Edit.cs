using Base.Core;
using Base.Data;
using DockerApp.Deploy;
using DockerApp.Drift;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

// Slice 4 (decision 72): editing a stack as text or form and putting an old version back. The text is checked as any file is checked (ComposeCheck with the stack's exceptions), shown against the version it starts from, saved as the NEXT version
// (history is never deleted, a way back is a new version too) and rolled out by the same code as every deploy, so the limits, the guard and the lines of the history are the same ones.
public sealed partial class DeployDesk
{
    /// <summary>The note of a version that put an old one back: <c>rollback:N</c> (the page says it in words).</summary>
    public static string RollbackNote(int version) => "rollback:" + version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The notes the app writes itself (<c>rollback:N</c> here, <c>env:...</c> for the settings): the pages show them in words, so a free note may not start like one.</summary>
    public static bool IsOwnNote(string note) => note.StartsWith("rollback:", StringComparison.Ordinal) || note.StartsWith("env:", StringComparison.Ordinal);

    /// <summary>
    /// Checks a file as a stack of this name would be checked (its exceptions included), before the stack exists or is rolled out: the install and the page of a foreign program use it (slice 5, decision 73). An error only when Compose cannot read the
    /// file at all; refusals are in the result. The images and the service names come back for the page.
    /// </summary>
    public async Task<Result<(CheckResult Check, IReadOnlyDictionary<string, string> Images)>> CheckTextAsync(string stack, string composeText, string env, CancellationToken ct, bool machine = true)
    {
        if (!StackNames.IsValid(stack)) return Error.Invalid("invalid", "That is not a stack name.");
        var (check, images, error) = await CheckFileAsync(stack, composeText, env, ct, machine);
        return error is not null ? error : (check!, images!);
    }

    /// <summary>What a new text would come to, without changing anything: the check, the images that would change, the difference to the version it starts from.</summary>
    public async Task<Result<EditPreview>> PreviewAsync(string stack, string composeText, int? baseVersion, bool byClick, CancellationToken ct, DockerApp.Versions.Unkept? unkept = null, IReadOnlyList<EnvSetting>? settings = null)
    {
        if (Refuse(stack, byClick) is { } refused) return refused;
        if (new NewVersion(composeText, "", "", "person", "x").Check() is { } invalid) return invalid;
        StackVersion? basis;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await stacks.FindAsync(tx, stack, ct) is not { } row)
            {
                // a live stack that is not kept (F32): the look is made from what runs; the first save takes it over
                if (unkept is null) return Error.NotFound();
                if (Refuse(stack, byClick, kind: unkept.Kind) is { } notKept) return notKept;
                basis = new StackVersion(Guid.Empty, Guid.Empty, 0, unkept.Compose, unkept.Env, "", "adopt", "", null, new Dictionary<string, string>(), default);
            }
            else
            {
                if (Refuse(stack, byClick, kind: row.Kind) is { } core) return core;                  // a stack of the kind core, by its row
                var wanted = baseVersion ?? row.CurrentVersion;
                basis = wanted is { } n ? await stacks.VersionAsync(tx, row.Id, n, ct) : null;
            }
        }
        if (basis is null) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        if (WithSettings(basis.Env, settings ?? []) is not { } env) return EnvTextOnly;
        var (check, images, error) = await CheckFileAsync(stack, composeText, env, ct);
        if (error is not null) return error;
        var running = await RunningAsync(stack, ct);
        var changes = running.Error is null ? Differences(images!, running.Images!) : [];
        // (decision 233) what this text would take away from the running containers is said beside the other warnings
        var takes = await drift.TakesAsync(stack, composeText, env, ct);
        var all = LineDiff.Compute(basis.Compose, composeText);
        var (added, removed) = LineDiff.Counts(all);
        var guarded = Health().ContainsKey(stack);
        return new EditPreview(composeText, basis.Version, check!.Refusals, [.. check.Warnings, .. takes.Select(w => new Finding(w, "takes_away"))], check.Allowed, changes, LineDiff.Hunks(all), added, removed, guarded);
    }

    public static Error EnvTextOnly => Error.Conflict("env_text_only", "The settings file cannot be changed here.");

    /// <summary>The settings of a version with these values written into them; null when the file cannot be rewritten.</summary>
    public static string? WithSettings(string env, IReadOnlyList<EnvSetting> settings)
    {
        var made = env;
        foreach (var setting in settings)
            if (EnvFile.Set(EnvFile.IsBlank(made) ? EnvFile.Header : made, setting.Name, setting.Value) is not { } next) return null;
            else made = next;
        return made;
    }

    /// <summary>What a save refuses before anything is written: the rules of what may be touched, and the text. <paramref name="kind"/> is the stack's kind when it is known (a stack that is not kept yet: the kind its take-over would give).</summary>
    public Error? RefuseSave(Actor actor, string stack, string composeText, string? env, string note, bool byClick, bool rollOut, string? kind = null) =>
        Refuse(stack, byClick, !rollOut || Health().ContainsKey(stack), kind) ?? new NewVersion(composeText, env ?? "", note, actor.Kind, actor.Id, actor.Chat).Check();

    /// <summary>
    /// Saves a new text as the next version and rolls it out. <paramref name="env"/> null: the settings of the version the edit starts from stay as they are (the form and the text view never show them). The version is saved only after the check passed; when the
    /// roll-out then does not start, the version stays saved (it is in the list and can be rolled out again) and the result says why. The roll-out is a job that answers at once (decision 159). A text and settings that equal the newest version exactly save nothing
    /// (a retry after a timeout is safe): when that version does not run it is rolled out (<c>existing_version</c>), when it runs the answer is <c>nothing_changed</c>; <paramref name="again"/> (a reinstall) saves anyway. <paramref name="wait"/> is for the app's own jobs.
    /// </summary>
    public async Task<Result<SaveResult>> SaveAsync(Actor actor, string? address, string stack, string composeText, string? env, string note, int? baseVersion, bool byClick, string action, CancellationToken ct, bool rollOut = true, bool wait = false, bool again = false, Guid? dataPoint = null, bool noPoint = false, bool wayBack = false, int? putBack = null)
    {
        // without a roll-out (the take-over into the store rolls out by itself, decision 117) no guard is needed to save
        var guarded = !rollOut || Health().ContainsKey(stack);
        if (RefuseSave(actor, stack, composeText, env, note, byClick, rollOut) is { } refused) return refused;
        // a roll-out that is sure to be refused saves nothing: another deploy runs, or a guard watches (it would leave a version that never ran)
        if (rollOut && (WouldBeBusy(stack) ?? GuardBusy(stack)) is { } busy) return busy;
        // (decision 213) what runs is the stored version before an edit builds on it: a stack updated outside the app would else get its old image back. When that changes the version, the edit was made on an older one and is refused; a version that is put back on
        // purpose (version restore, way back) goes on.
        var drifted = await drift.CheckAsync(actor, stack, ct);
        if (drifted.Code == "adopted" && !wayBack && action != "stack.version_restore") return Error.Conflict("stale_base", "The stack has changed since this edit started.");
        StackRow row;
        string basisEnv;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await stacks.FindAsync(tx, stack, ct) is not { } found) return Error.NotFound();
            row = found;
            if (Refuse(stack, byClick, guarded, row.Kind) is { } core) return core;
            if (row.CurrentVersion is not { } current) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
            basisEnv = env ?? (await stacks.VersionAsync(tx, row.Id, current, ct))?.Env ?? "";
        }
        var (check, images, error) = await CheckFileAsync(stack, composeText, basisEnv, ct, wayBack: wayBack);
        if (error is not null) return error;
        if (!check!.Ok) return Unsafe(check.Refusals, byClick);
        // (decision 253) a tool writes no version of a catalog app that is held or not released, unless it runs already; a person's own text is theirs
        if (!byClick && action == "stack.edit")
        {
            var there = await RunningAsync(stack, ct);
            var released = catalog.Read();
            if (images!.Values.Any(i => released.Withheld(i, [.. there.Rows.SelectMany(r => r.Fingerprints)]))) return Error.Conflict("not_released", "This version is not released yet.");
        }
        // (decision 221) the take-over into the store takes the app down and brings this file up itself, so the wall stands before it saves: a block with another major of a database never takes the app down
        if (action == "app.take_over")
        {
            var there = await RunningAsync(stack, ct);
            if (there.Error is { } docked) return docked;
            var (kept, runs) = await CurrentAsync(stack, ct);
            if ((await LookAtDatabasesAsync(stack, images!, composeText, there.Rows, kept, runs, false, false, ct)).Moved is not null) return DatabaseMajor;
        }
        // (decision 214) what runs cannot be read and an image differs: a roll-out of a text that does not name the running image would start an older program. The app's own update run and way back are not edits.
        if (rollOut && !wayBack && !again && action != "update.version" && drifted.Gaps?.Any(g => images!.TryGetValue(g.Service, out var next) && !DriftRules.SameImage(next, g.Runs)) == true)
            return Error.Conflict("running_newer", "An image that runs differs from the stored one and the running state cannot be read. Put the file that runs into the text, then save.");
        // (decision 259) what runs was not taken over because an exception is missing: a change of one variable shows no difference, so what runs has and the stored file has not would go without a word
        if (rollOut && action == "stack.env" && drifted.Needs.Count > 0)
            return Error.Conflict("running_newer", "What runs cannot be taken over: an exception is missing. Allow it first, then save.");
        // (decision 248) a person's own edit, and the app's install and take-over, are rolled out on purpose; a tool's edit and the update run are not
        if (rollOut && !wayBack && !byClick && !action.StartsWith("app.", StringComparison.Ordinal) && RunsUnlike(drifted) is { } unlike) return unlike;
        var number = 0;
        var stale = false;
        int? same = null;                                    // the newest version equals this text and these settings: nothing is saved
        var sameRuns = false;
        await InTxAsync(async tx =>
        {
            // the version the edit starts from is looked at here, with the stack's row locked: two saves cannot both start from the same one
            var running = await stacks.CurrentLockedAsync(tx, row.Id, CancellationToken.None);
            // equal to the newest version: no stale check, the answer is the same for a retry that started from an older one
            if (rollOut && !again && await stacks.NewestAsync(tx, row.Id, CancellationToken.None) is { } newest && newest.Version.Compose == composeText && newest.Version.Env == basisEnv)
            {
                (same, sameRuns) = (newest.Version.Version, running == newest.Version.Version && newest.Ran);
                return;
            }
            if (baseVersion is { } b && running != b) { stale = true; return; }
            number = await stacks.AddVersionAsync(tx, row.Id, new NewVersion(composeText, basisEnv, note, actor.Kind, actor.Id, actor.Chat), CancellationToken.None);
            await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, action, stack, "version " + number, "ok"), CancellationToken.None);
        });
        if (stale) return Error.Conflict("stale_base", "The stack has changed since this edit started.");
        if (same is { } old)
        {
            if (sameRuns) return new SaveResult(old, null, null, "nothing_changed");
            var again0 = await RollOutSavedAsync(actor, address, stack, old, byClick, wait, dataPoint, noPoint, wayBack, putBack);
            return again0.Ok ? new SaveResult(old, again0.Value, null, "existing_version") : new SaveResult(old, null, again0.Error!.Code, "existing_version");
        }
        await NoteAsync(actor.Id, address, "deploy.version_saved", stack + " v" + number);
        if (!rollOut) return new SaveResult(number, null, null);
        var rolled = await RollOutSavedAsync(actor, address, stack, number, byClick, wait, dataPoint, noPoint, wayBack, putBack);
        return rolled.Ok ? new SaveResult(number, rolled.Value, null) : new SaveResult(number, null, rolled.Error!.Code);
    }

    /// <summary>
    /// The roll-out of a version that is stored already (decision 225): from here on everything runs on the application's own token, so a caller that left (a tool that waited for a person's approval) does not leave a saved version that nothing rolls out. A
    /// roll-out that does not start says so in the history: <c>stack.update</c> with <c>failed:&lt;code&gt;</c> and the version.
    /// </summary>
    private async Task<Result<DeployStarted>> RollOutSavedAsync(Actor actor, string? address, string stack, int version, bool byClick, bool wait, Guid? dataPoint, bool noPoint, bool wayBack, int? putBack)
    {
        var noted = new Rolled();
        string? code = "error";
        try
        {
            var result = await RollOutAsync(actor, address, stack, version, byClick, lifetime.ApplicationStopping, wait, dataPoint, noPoint, wayBack, putBack, noted);
            code = result.Ok ? null : result.Error!.Code;
            return result;
        }
        catch (OperationCanceledException) { code = "cancelled"; throw; }
        finally
        {
            if (code is not null && !noted.Noted)
                try { await InTxAsync(async tx => await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.update", stack, "version " + version, "failed:" + code), CancellationToken.None)); }
                catch (Exception e) when (e is Npgsql.NpgsqlException or InvalidOperationException) { log.LogError(e, "The line of a roll-out that did not start could not be written"); }
        }
    }

    /// <summary>Puts an old version back as a NEW version (its file and its settings), checked again as today's rules see it, and rolls it out. Nothing is deleted.</summary>
    public async Task<Result<SaveResult>> RestoreAsync(Actor actor, string? address, string stack, int version, bool byClick, CancellationToken ct, bool wait = false, bool stepBack = false, bool withData = false, bool noPoint = false, bool wayBack = false)
    {
        // a tool never puts a core stack back to a lower version (decision 183); every other refusal below is as it was
        if (!byClick && !stepBack && StackNames.IsValid(stack))
        {
            await using var look = await SqlTx.BeginAsync(db, ct);
            if (await stacks.FindAsync(look, stack, ct) is { CurrentVersion: { } running } found && IsCore(stack, found.Kind) && version < running) return BackNeedsPerson;
        }
        if (Refuse(stack, byClick, Health().ContainsKey(stack)) is { } refused) return refused;
        StackVersion? old;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await stacks.FindAsync(tx, stack, ct) is not { } row) return Error.NotFound();
            if (Refuse(stack, byClick, Health().ContainsKey(stack), row.Kind) is { } core) return core;
            if (row.CurrentVersion == version) return Error.Conflict("already_current", "This version runs now.");
            old = await stacks.VersionAsync(tx, row.Id, version, ct);
        }
        if (old is null) return Error.NotFound();
        Guid? dataPoint = null;
        if (withData && !stepBack)
        {
            var (id, error) = await DataPointAsync(stack, version, ct);
            if (error is not null) return error;
            dataPoint = id;
        }
        return await SaveAsync(actor, address, stack, old.Compose, old.Env, RollbackNote(version), null, byClick, "stack.version_restore", ct, wait: wait, dataPoint: dataPoint, noPoint: noPoint, wayBack: wayBack, putBack: version);
    }

    /// <summary>
    /// What the form comes to as text: the file of the version the edit starts from with the touched fields changed (<see cref="ComposeModel.Apply"/>). A wrong field answers with the names the form gives its fields (<c>s0_image</c>: the first service, its image),
    /// every wrong one at once (FORM-02). A file that the form cannot hold is <c>text_only</c>.
    /// </summary>
    public async Task<Result<(string Text, IReadOnlyList<EnvSetting> Settings)>> FormToTextAsync(string stack, int? baseVersion, IReadOnlyList<ServiceEdit> edits, CancellationToken ct, DockerApp.Versions.Unkept? unkept = null)
    {
        StackVersion? basis;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await stacks.FindAsync(tx, stack, ct) is not { } row)
            {
                if (unkept is null) return Error.NotFound();
                basis = new StackVersion(Guid.Empty, Guid.Empty, 0, unkept.Compose, unkept.Env, "", "adopt", "", null, new Dictionary<string, string>(), default);
            }
            else
            {
                var wanted = baseVersion ?? row.CurrentVersion;
                basis = wanted is { } n ? await stacks.VersionAsync(tx, row.Id, n, ct) : null;
            }
        }
        if (basis is null) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        if (ComposeModel.Parse(basis.Compose).Model is not { } model) return Error.Conflict("text_only", "This file can only be edited as text.");
        var names = model.Services.Select(s => s.Name).ToList();
        var fields = new Validator();
        var typed = model.Typed(edits, basis.Env);
        var text = model.Apply(typed.Edits);
        if (text.Text is not null) return (text.Text, typed.Settings);
        edits = typed.Edits;
        // find every wrong field, not only the first: apply each field of each edit on its own
        foreach (var edit in edits)
        {
            var index = names.IndexOf(edit.Name);
            foreach (var (field, single) in new (string, ServiceEdit)[] { ("image", new(edit.Name, Image: edit.Image)), ("restart", new(edit.Name, Restart: edit.Restart)), ("ports", new(edit.Name, Ports: edit.Ports)), ("environment", new(edit.Name, Environment: edit.Environment)), ("volumes", new(edit.Name, Volumes: edit.Volumes)) })
                if (model.Apply([single]) is { Text: null, Code: { } code }) fields.Fail("s" + index + "_" + field, code == "required" ? Validator.Required : Validator.NotValid);
        }
        return fields.Error ?? Error.Invalid("invalid", "That cannot be written.");
    }
}
