using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace DockerApp.Docker;

/// <summary>What a <c>docker compose</c> call did: <see cref="Code"/> is <c>ok</c>, <c>failed</c> (the exit code is not 0), <c>timeout</c> (stopped at the time limit) or <c>unavailable</c> (the program cannot be started), and the output (<see cref="Output"/> is the whole standard output, up to a cap; <see cref="Tail"/> the last lines of both streams, for a person's look).</summary>
public sealed record ComposeResult(string Code, int ExitCode, string Output, IReadOnlyList<string> Tail)
{
    public bool Ok => Code == "ok";

    public static ComposeResult Failed(string code) => new(code, -1, "", []);
}

/// <summary>
/// <c>docker compose</c> as a child process (decision 66): an argument list, never a shell line, so no text of a person becomes a command; <c>-p &lt;project&gt; -f &lt;file&gt;</c> and, where the stack has settings, <c>--env-file &lt;file&gt;</c>. For a project that is not kept (decision 101) the files stay where they are: one <c>-f</c> for each and <c>--project-directory</c> (<see cref="InPlace"/>).
/// The program is <c>DOCKER_CLI</c> (default <c>docker</c>). The child gets a small environment of its own (not the app's: the connection string of the database stays here): <c>PATH</c>, <c>HOME</c> and <c>DOCKER_CONFIG</c> in the data folder
/// (where the owner puts the registry login), and <c>DOCKER_HOST</c> when <c>DOCKER_SOCKET</c> says another socket. Every command has a time limit; its output goes line by line to a callback (the job page shows it); nothing throws outward.
/// The names are the caller's to check: a project is a stack name (<c>^[a-z0-9][a-z0-9_-]{0,62}</c>), a file is a path this app made.
/// </summary>
public sealed class ComposeCli(IConfiguration configuration, ILogger<ComposeCli> log)
{
    public const int MaxOutput = 2 * 1024 * 1024, TailLines = 40;
    public static readonly TimeSpan ConfigLimit = TimeSpan.FromSeconds(60), PullLimit = TimeSpan.FromMinutes(15), UpLimit = TimeSpan.FromMinutes(10), DownLimit = TimeSpan.FromMinutes(5), PsLimit = TimeSpan.FromSeconds(30);

    private string Program => configuration["DOCKER_CLI"] is { Length: > 0 } p ? p : "docker";
    private string Data => configuration["BASE_DATA"] is { Length: > 0 } d ? d : "data";

    /// <summary>The rendered file: <c>config --format json --no-env-resolution</c>, so <c>env_file</c> and the variables are still there to be seen by the check. The JSON is in <see cref="ComposeResult.Output"/>.</summary>
    public Task<ComposeResult> ConfigAsync(string project, string file, CancellationToken ct) =>
        RunAsync(project, file, null, ["config", "--format", "json", "--no-env-resolution"], ConfigLimit, null, ct);

    public Task<ComposeResult> PullAsync(string project, string file, string? envFile, Action<string>? line, CancellationToken ct) =>
        WithLeaseRetryAsync(() => RunAsync(project, file, envFile, ["pull"], PullLimit, line, ct));

    /// <summary>
    /// A pull that fails with containerd's "lease does not exist" (the machine's own cleaner removed the lease of the pull while it ran) is tried once more; any other failure, and a second failure, is the answer as it is.
    /// </summary>
    private static async Task<ComposeResult> WithLeaseRetryAsync(Func<Task<ComposeResult>> pull)
    {
        var first = await pull();
        return !first.Ok && first.Tail.Any(l => l.Contains("lease does not exist", StringComparison.OrdinalIgnoreCase)) ? await pull() : first;
    }

    /// <summary><c>up -d</c>; with <paramref name="forceRecreate"/> every container is made again. Never <c>--remove-orphans</c>: what the file does not name is not ours to remove.</summary>
    public Task<ComposeResult> UpAsync(string project, string file, string? envFile, bool forceRecreate, Action<string>? line, CancellationToken ct) =>
        RunAsync(project, file, envFile, forceRecreate ? ["up", "-d", "--force-recreate"] : ["up", "-d"], UpLimit, line, ct);

    /// <summary>
    /// The way back (decision 92): only <paramref name="forceServices"/> are made again. Null or empty: a plain <c>up -d</c> (what is unchanged is not touched, what the file changed converges by itself).
    /// Else two calls: first <c>up -d --force-recreate --no-deps &lt;services&gt;</c> (those and nothing they depend on, so a shared database stays up), then a plain <c>up -d</c> so that every other service the file names
    /// is there and in step with the file (the first call alone starts only the named ones; a plain <c>up -d</c> leaves the containers just made alone). The first call failing ends it. A name that is not a Compose service name fails before any call.
    /// </summary>
    public async Task<ComposeResult> UpAsync(string project, string file, string? envFile, IReadOnlyList<string>? forceServices, Action<string>? line, CancellationToken ct)
    {
        if (forceServices is not { Count: > 0 }) return await UpAsync(project, file, envFile, false, line, ct);
        if (forceServices.Any(n => !ServiceName.IsMatch(n))) return ComposeResult.Failed("failed");
        string[] force = ["up", "-d", "--force-recreate", "--no-deps", .. forceServices];
        var first = await RunAsync(project, file, envFile, force, UpLimit, line, ct);
        return first.Ok ? await UpAsync(project, file, envFile, false, line, ct) : first;
    }

    /// <summary>
    /// Starts only the named services and nothing they depend on (<c>up -d --no-deps</c>): the way back of the data starts the OLD version's database alone (decision 187). A name that is not a Compose service name fails before any call.
    /// </summary>
    public Task<ComposeResult> UpServicesAsync(string project, string file, string? envFile, IReadOnlyList<string> services, CancellationToken ct) =>
        services.Count == 0 || services.Any(n => !ServiceName.IsMatch(n)) ? Task.FromResult(ComposeResult.Failed("failed"))
            : RunAsync(project, file, envFile, ["up", "-d", "--no-deps", .. services], UpLimit, null, ct);

    public static readonly TimeSpan ExecLimit = TimeSpan.FromMinutes(30);

    /// <summary>
    /// <c>docker exec &lt;container&gt; &lt;command...&gt;</c> with what the program writes streamed into a file (mode 0600 from the first byte), for a dump made INSIDE the database's own container (decision 187). The command is an argument list the app
    /// writes (a script of ours and names that passed their patterns); the container's own environment gives the program its user and password, so nothing secret passes through here. A failed call leaves no file. The answer's tail holds the program's error lines.
    /// </summary>
    public Task<ComposeResult> ExecToFileAsync(string container, IReadOnlyList<string> command, string outPath, TimeSpan limit, CancellationToken ct, string? user = null) =>
        ExecAsync(container, command, null, outPath, limit, ct, user);

    /// <summary>The same with a file as the program's input (<c>docker exec -i</c>): the restore of a dump.</summary>
    public Task<ComposeResult> ExecFromFileAsync(string container, IReadOnlyList<string> command, string inPath, TimeSpan limit, CancellationToken ct, string? user = null) =>
        ExecAsync(container, command, inPath, null, limit, ct, user);

    /// <summary>A short exec that only says whether it went well (is the database ready).</summary>
    public Task<ComposeResult> ExecAsync(string container, IReadOnlyList<string> command, TimeSpan limit, CancellationToken ct, string? user = null) =>
        ExecAsync(container, command, null, null, limit, ct, user);

    /// <param name="user">The user inside the container (<c>docker exec -u</c>): a database server whose local socket trusts only its own system user (peer) needs it; a plain name or null.</param>
    private async Task<ComposeResult> ExecAsync(string container, IReadOnlyList<string> command, string? inPath, string? outPath, TimeSpan limit, CancellationToken ct, string? user = null)
    {
        if (!DockerApp.Machine.EngineNames.IsPlain(container) || user is not null && !DockerApp.Machine.EngineNames.IsPlain(user)) return ComposeResult.Failed("failed");
        var start = new ProcessStartInfo(Program) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("exec");
        if (inPath is not null) start.ArgumentList.Add("-i");
        if (user is not null) { start.ArgumentList.Add("-u"); start.ArgumentList.Add(user); }
        start.ArgumentList.Add(container);
        foreach (var word in command) start.ArgumentList.Add(word);
        Environment(start);
        var tail = new Queue<string>();
        Process process;
        try { process = Process.Start(start) ?? throw new InvalidOperationException("no process"); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            log.LogWarning("docker exec cannot be started: {Reason}", e.Message);
            return ComposeResult.Failed("unavailable");
        }
        FileStream? target = null;
        try
        {
            if (outPath is not null)
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                target = new FileStream(outPath, options);
            }
            using (process)
            {
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timer.CancelAfter(limit);
                var input = Task.Run(async () =>
                {
                    try
                    {
                        if (inPath is not null) { await using var file = File.OpenRead(inPath); await file.CopyToAsync(process.StandardInput.BaseStream, timer.Token); }
                    }
                    catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                    finally { try { process.StandardInput.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { } }
                }, CancellationToken.None);
                var output = Task.Run(async () =>
                {
                    if (target is not null) await process.StandardOutput.BaseStream.CopyToAsync(target, timer.Token);
                    else { while (await process.StandardOutput.ReadLineAsync(timer.Token) is not null) { } }
                }, CancellationToken.None);
                var errors = Task.Run(async () =>
                {
                    string? text;
                    while ((text = await process.StandardError.ReadLineAsync(timer.Token)) is not null)
                        lock (tail) { tail.Enqueue(text.Length > 300 ? text[..300] : text); while (tail.Count > TailLines) tail.Dequeue(); }
                }, CancellationToken.None);
                try
                {
                    await process.WaitForExitAsync(timer.Token);
                    await Task.WhenAll(input, output, errors);
                }
                catch (OperationCanceledException)
                {
                    try { process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
                    try { await Task.WhenAll(input, output, errors); } catch (OperationCanceledException) { }
                    target?.Dispose(); target = null;
                    if (outPath is not null) TryDelete(outPath);
                    if (ct.IsCancellationRequested) throw;
                    return new ComposeResult("timeout", -1, "", Snapshot(tail));
                }
                var ok = process.ExitCode == 0;
                target?.Dispose(); target = null;
                if (!ok && outPath is not null) TryDelete(outPath);
                return new ComposeResult(ok ? "ok" : "failed", process.ExitCode, "", Snapshot(tail));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("A file of docker exec could not be used: {Reason}", e.GetType().Name);
            try { process.Kill(entireProcessTree: true); } catch (Exception k) when (k is InvalidOperationException or Win32Exception) { }
            target?.Dispose();
            if (outPath is not null) TryDelete(outPath);
            return ComposeResult.Failed("failed");
        }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    private static readonly System.Text.RegularExpressions.Regex ServiceName = new(@"^[a-zA-Z0-9][a-zA-Z0-9._-]*\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public Task<ComposeResult> DownAsync(string project, string file, string? envFile, Action<string>? line, CancellationToken ct) =>
        RunAsync(project, file, envFile, ["down"], DownLimit, line, ct);

    /// <summary><c>ps --all --format json</c>: one JSON object per line in <see cref="ComposeResult.Output"/>.</summary>
    public Task<ComposeResult> PsAsync(string project, string file, string? envFile, CancellationToken ct) =>
        RunAsync(project, file, envFile, ["ps", "--all", "--format", "json"], PsLimit, null, ct);

    /// <summary>Where a project's files are read in place (decision 101): every config file it was started with and its working folder, all paths clean and absolute (<see cref="DockerApp.Adopt.ImportPaths.Clean"/>). Compose reads them, never writes.</summary>
    public sealed record InPlace(IReadOnlyList<string> Files, string Directory);

    /// <summary>The rendered file of a project in place (<c>config --format json --no-env-resolution</c>).</summary>
    public Task<ComposeResult> ConfigAsync(string project, InPlace where, CancellationToken ct) =>
        RunAsync(project, where.Files, where.Directory, null, ["config", "--format", "json", "--no-env-resolution"], ConfigLimit, null, ct);

    public Task<ComposeResult> PullAsync(string project, InPlace where, Action<string>? line, CancellationToken ct) =>
        WithLeaseRetryAsync(() => RunAsync(project, where.Files, where.Directory, null, ["pull"], PullLimit, line, ct));

    /// <summary><c>up -d</c> of a project in place; never <c>--remove-orphans</c>.</summary>
    public Task<ComposeResult> UpAsync(string project, InPlace where, Action<string>? line, CancellationToken ct) =>
        RunAsync(project, where.Files, where.Directory, null, ["up", "-d"], UpLimit, line, ct);

    public Task<ComposeResult> DownAsync(string project, InPlace where, Action<string>? line, CancellationToken ct) =>
        RunAsync(project, where.Files, where.Directory, null, ["down"], DownLimit, line, ct);

    private Task<ComposeResult> RunAsync(string project, string file, string? envFile, string[] command, TimeSpan limit, Action<string>? line, CancellationToken ct) =>
        RunAsync(project, [file], null, envFile, command, limit, line, ct);

    private async Task<ComposeResult> RunAsync(string project, IReadOnlyList<string> files, string? projectDirectory, string? envFile, string[] command, TimeSpan limit, Action<string>? line, CancellationToken ct)
    {
        var start = new ProcessStartInfo(Program) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        start.ArgumentList.Add("compose");
        start.ArgumentList.Add("-p"); start.ArgumentList.Add(project);
        foreach (var file in files) { start.ArgumentList.Add("-f"); start.ArgumentList.Add(file); }
        if (projectDirectory is not null) { start.ArgumentList.Add("--project-directory"); start.ArgumentList.Add(projectDirectory); }
        if (envFile is not null) { start.ArgumentList.Add("--env-file"); start.ArgumentList.Add(envFile); }
        foreach (var word in command) start.ArgumentList.Add(word);
        Environment(start);

        var output = new StringBuilder();
        var tail = new Queue<string>();
        void Keep(string text)
        {
            lock (tail)
            {
                tail.Enqueue(text.Length > 300 ? text[..300] : text);
                while (tail.Count > TailLines) tail.Dequeue();
            }
            try { line?.Invoke(text); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "A callback for a line of docker compose failed"); }
        }

        Process process;
        try { process = Process.Start(start) ?? throw new InvalidOperationException("no process"); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            log.LogWarning("docker compose cannot be started: {Reason}", e.Message);
            return ComposeResult.Failed("unavailable");
        }
        using (process)
        {
            process.StandardInput.Close();
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timer.CancelAfter(limit);
            // standard output is the answer (the rendered file, the list); both streams are lines for the person
            var stdout = Task.Run(async () =>
            {
                string? text;
                while ((text = await process.StandardOutput.ReadLineAsync(timer.Token)) is not null)
                {
                    if (output.Length < MaxOutput) output.Append(text).Append('\n');
                    Keep(text);
                }
            }, CancellationToken.None);
            var stderr = Task.Run(async () =>
            {
                string? text;
                while ((text = await process.StandardError.ReadLineAsync(timer.Token)) is not null) Keep(text);
            }, CancellationToken.None);
            try
            {
                await process.WaitForExitAsync(timer.Token);
                await Task.WhenAll(stdout, stderr);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
                try { await Task.WhenAll(stdout, stderr); } catch (OperationCanceledException) { }
                if (ct.IsCancellationRequested) throw;
                return new ComposeResult("timeout", -1, "", Snapshot(tail));
            }
            return new ComposeResult(process.ExitCode == 0 ? "ok" : "failed", process.ExitCode, output.ToString(), Snapshot(tail));
        }
    }

    private static List<string> Snapshot(Queue<string> tail) { lock (tail) return [.. tail]; }

    private void Environment(ProcessStartInfo start)
    {
        start.Environment.Clear();
        start.Environment["PATH"] = System.Environment.GetEnvironmentVariable("PATH") ?? "/usr/local/bin:/usr/bin:/bin";
        start.Environment["HOME"] = Path.Combine(Data, "home");
        start.Environment["DOCKER_CONFIG"] = configuration["DOCKER_CONFIG_DIR"] is { Length: > 0 } c ? c : Path.Combine(Data, "docker");
        if (configuration["DOCKER_SOCKET"] is { Length: > 0 } socket) start.Environment["DOCKER_HOST"] = "unix://" + socket;
        // a working folder the child may write to (the CLI keeps small files there)
        try { Directory.CreateDirectory(start.Environment["HOME"]!); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
