using System.Diagnostics;

namespace DockerApp.Tests;

/// <summary>
/// A stand-in for <c>docker compose</c>: a folder with a link to <c>fake-compose.sh</c> named <c>docker</c> (the app's <c>DOCKER_CLI</c> points at it), the fixtures it prints and the record of what it was asked.
/// Every test has its own folder. An <c>up</c> can tell the stand-in engine (<see cref="FakeEngine"/>) that a container now runs another image, as a real one would.
/// </summary>
internal sealed class FakeCompose : IDisposable
{
    private const char Sep = '\u001f';
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("fakecompose");

    public FakeCompose(FakeEngine? engine = null)
    {
        // a link, never a copy: a program that another test starts holds every file this process has open for writing until it execs, and a script written here then fails to start with "text file busy"
        var script = Path.Combine(AppContext.BaseDirectory, "fake-compose.sh");
        if (OperatingSystem.IsWindows()) File.Copy(script, Cli, overwrite: true);
        else
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);       // no file is opened for this
            File.CreateSymbolicLink(Cli, script);
        }
        if (engine is not null) File.WriteAllText(System.IO.Path.Combine(_dir.FullName, "engine.sock"), engine.Path);
    }

    /// <summary>The program the app is told to run (<c>DOCKER_CLI</c>).</summary>
    public string Cli => System.IO.Path.Combine(_dir.FullName, "docker");

    /// <summary>What <c>config</c> prints, for every project or for one.</summary>
    public void Config(string json, string? project = null) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, project is null ? "config.json" : $"config-{project}.json"), json);

    /// <summary>What `config` prints for a file that has the line <c># config: &lt;mark&gt;</c>: two versions of a stack that render differently.</summary>
    public void ConfigMarked(string mark, string json) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, $"config-marked-{mark}.json"), json);

    /// <summary>What `config --profile *` prints for a file that has the line <c># config: &lt;mark&gt;</c>: the services behind a profile too.</summary>
    public void EveryMarked(string mark, string json) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, $"every-marked-{mark}.json"), json);

    /// <summary>What `config` prints once <paramref name="ups"/> calls of `up` have been made.</summary>
    public void ConfigAfterUp(int ups, string json) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, $"config-after-up-{ups}.json"), json);

    public void Fail(string command) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, "fail-" + command), "");

    /// <summary>The next call of the command fails, the one after it goes well.</summary>
    public void FailOnce(string command) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, "fail-once-" + command), "");

    /// <summary>The next call of the command fails with "lease does not exist" (the machine's cleaner raced the pull), the one after it goes well.</summary>
    public void LeaseOnce(string command) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, "lease-once-" + command), "");

    public void Sleep(string command, int seconds) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, "sleep-" + command), seconds.ToString());

    /// <summary>After the k-th successful call of a command, the containers run these images.</summary>
    public void Effect(string command, int k, params (string Container, string Image)[] images) =>
        File.WriteAllLines(System.IO.Path.Combine(_dir.FullName, $"effects-{command}-{k}"), images.Select(i => i.Container + " " + i.Image));

    /// <summary>After the k-th successful call of a command, the stand-in engine has a new running container of this project (as a real `up` makes it).</summary>
    public void Creates(string command, int k, string project, string service, string image) =>
        File.WriteAllText(System.IO.Path.Combine(_dir.FullName, $"creates-{command}-{k}"), $"{project} {service} {image}\n");

    /// <summary>The k-th call of `docker exec` (1, 2, ...) fails.</summary>
    public void FailExec(int k) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, $"fail-exec-{k}"), "");

    /// <summary>What every helper of a streamed volume archive (`docker run`) prints.</summary>
    public void RunOutputs(string text) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, "run-out"), text);

    /// <summary>The k-th `docker exec` prints its output and then fails (a dump that breaks after it began).</summary>
    public void FailExecLate(int k) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, $"fail-late-exec-{k}"), "");

    /// <summary>What the helper of a streamed volume archive (`docker run`) exits with: 1 is tar's "changed while read", anything else but 0 a failure.</summary>
    public void RunExit(int code) => File.WriteAllText(System.IO.Path.Combine(_dir.FullName, "run-exit"), code.ToString());

    /// <summary>What the k-th `docker exec -i` was given on its standard input, or null.</summary>
    public string? ExecInput(int k) => System.IO.Path.Combine(_dir.FullName, $"exec-in-{k}") is var p && File.Exists(p) ? File.ReadAllText(p) : null;

    /// <summary>The compose commands only (the `docker exec` calls are in <see cref="Calls"/>).</summary>
    public string[] ComposeCommands() => [.. Calls().Where(a => a[0] == "compose").Select(CommandOf)];

    /// <summary>Every call, in order, as its arguments.</summary>
    public List<string[]> Calls()
    {
        var log = System.IO.Path.Combine(_dir.FullName, "calls.log");
        return File.Exists(log) ? [.. File.ReadAllLines(log).Select(l => l.Split(Sep, StringSplitOptions.RemoveEmptyEntries))] : [];
    }

    /// <summary>The compose command of each call (<c>config</c>, <c>pull</c>, <c>up</c>, ...), in order.</summary>
    public string[] Commands() => [.. Calls().Select(CommandOf)];

    private static string CommandOf(string[] a)
    {
        var i = 1;
        while (i < a.Length && a[i] is "-p" or "-f" or "--env-file" or "--profile") i += 2;
        return i < a.Length ? a[i] : "";
    }

    /// <summary>The arguments of the call after the options (<c>up -d --force-recreate</c>).</summary>
    public string Rest(int call) { var a = Calls()[call]; var i = 1; while (a[i] is "-p" or "-f" or "--env-file" or "--profile") i += 2; return string.Join(' ', a[i..]); }

    /// <summary>What the file of the n-th call (1-based) held while it ran, or null.</summary>
    public string? SeenCompose(int n) => Seen(n, "compose");

    public string? SeenEnv(int n) => Seen(n, "env");

    private string? Seen(int n, string kind) => System.IO.Path.Combine(_dir.FullName, "seen", $"{n}.{kind}") is var p && File.Exists(p) ? File.ReadAllText(p) : null;

    /// <summary>The environment the last call ran with.</summary>
    public string[] LastEnvironment() => File.ReadAllLines(System.IO.Path.Combine(_dir.FullName, "env.last"));

    /// <summary>Best effort: a fake call a job started may still write a file here while the test ends, so a few tries, then it is left to the system's temp clean-up.</summary>
    public void Dispose()
    {
        for (var i = 0; i < 5; i++)
        {
            try { _dir.Delete(true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
}
