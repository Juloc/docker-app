using DockerApp.Actions;

namespace DockerApp.Install;

/// <summary>
/// The share of an install that is done (decision 238), pure: each finished step is a whole share, the step <c>start</c> counts as far as its roll-out is, another running step a half. It never goes below what was said before, 99 is the most until the job
/// ended well, and a job with no step says nothing (null).
/// </summary>
public static class InstallPercent
{
    public static int? Of(IReadOnlyList<StepView> steps, bool done, bool succeeded, double? rolling, int before)
    {
        if (done && succeeded) return 100;
        if (steps.Count == 0) return null;
        var score = steps.Sum(s => s.State switch
        {
            StepState.Done or StepState.Skipped => 1.0,
            StepState.Run => s.Key == "start" ? Math.Clamp(rolling ?? 0, 0, 1) : 0.5,
            _ => 0.0,
        });
        return Math.Max(before, (int)Math.Clamp(Math.Floor(100 * score / steps.Count), 0, 99));
    }
}
