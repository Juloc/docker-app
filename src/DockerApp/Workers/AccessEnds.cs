using Base.Accounts;
using Base.Data;
using DockerApp.Install;
using DockerApp.Terminal;

namespace DockerApp;

/// <summary>
/// What only this app holds of a person whose access ends (C-32, base <see cref="IAccessEnding"/>): the open terminals and the questions of an install that wait for their yes. Both live in memory. The live log streams end with the person's
/// session (the base does that); the followers behind them belong to a container, not to a person.
/// </summary>
public sealed class AccessEnds(TerminalHub terminals, InstallDesk installs) : IAccessEnding
{
    public async Task EndAsync(SqlTx tx, Guid person, CancellationToken ct)
    {
        if ((await tx.QueryAsync("select name from users where id = $1", r => r.GetString(0), ct, person)).FirstOrDefault() is not { } name) return;
        await terminals.EndOfAsync(name, ct);
        installs.DropQuestionsOf(name);
    }
}
