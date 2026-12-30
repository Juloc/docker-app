using Base.Core;
using Base.Data;
using DockerApp.Adopt;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

// What a tool is answered never holds a value of the stack's settings: the decision is made with the real file and settings, then the whole answer goes through AnswerMask. A person's page shows what is there.
public sealed partial class DeployDesk
{
    /// <summary>
    /// The answer as it may leave: unchanged for a person in the browser (<paramref name="byClick"/>), else with every value hidden that a stored version of the stack has in its settings, or, for a project the app does not keep, the <c>.env</c> in its folder.
    /// Asked after the work, so a version the work made counts too.
    /// </summary>
    public async Task<Result<T>> HiddenAsync<T>(bool byClick, string? stack, Result<T> answer, CancellationToken ct)
    {
        if (byClick || stack is null || !StackNames.IsValid(stack)) return answer;
        return new AnswerMask(await SettingsOfAsync(stack, ct), stack).Hide(answer);
    }

    private async Task<List<EnvVar>> SettingsOfAsync(string stack, CancellationToken ct)
    {
        List<StackVersion> versions;
        await using (var sql = new SqlScope(db)) versions = (await stacks.WithVersionsAsync(sql, stack, ct)).Versions;
        var found = versions.Select(v => v.Env).Distinct(StringComparer.Ordinal).SelectMany(EnvFile.Everything).ToList();
        if (versions.Count > 0) return found;
        var projects = await docker.ProjectsAsync(ct);
        if (projects.Ok && projects.Value!.FirstOrDefault(p => p.Name == stack) is { } project && ImportPaths.Clean(project.WorkingDir) is { } folder
            && import.Read(folder + "/.env", NewVersion.MaxEnv) is { Ok: true } beside)
            found.AddRange(EnvFile.Everything(beside.Text!));
        return found;
    }

    /// <summary>The stack a job of this process is about, or null.</summary>
    public string? StackOfJob(string id) => _jobs.TryGetValue(id, out var job) ? job.Stack : null;
}
