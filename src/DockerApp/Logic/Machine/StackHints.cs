namespace DockerApp.Machine;

/// <summary>
/// The one short note of a row of the stacks list (pure): what a person should know at a glance, as a text key (<c>hint.*</c>), or null when nothing is wrong. Only what the app can know: the image's tag, the health check, whether
/// the app keeps the stack, and whether the catalog knows a newer image. The first that applies wins, in the order of how much it matters.
/// </summary>
public static class StackHints
{
    /// <summary>The tag of an image reference (<c>repo/name:1.2</c> gives <c>1.2</c>); none when the reference has no tag, and none for a fingerprint-only one is "" too.</summary>
    public static string? TagOf(string? image)
    {
        if (string.IsNullOrEmpty(image)) return null;
        var at = image.IndexOf('@');
        var name = at >= 0 ? image[..at] : image;
        var colon = name.LastIndexOf(':');
        return colon > name.LastIndexOf('/') && colon >= 0 ? name[(colon + 1)..] : null;
    }

    /// <summary>The image has no fixed version: no tag, or <c>latest</c>, and no fingerprint that pins it (a reference with <c>@sha256:</c> is fixed to one build).</summary>
    public static bool Floating(string? image) => image is { Length: > 0 } && !image.Contains("@sha256:", StringComparison.Ordinal) && TagOf(image) is null or "latest";

    /// <summary>The image is a build of a branch under work (a tag with <c>dev</c> in it, as <c>0.2.0-dev.7</c>).</summary>
    public static bool DevBuild(string? image) => TagOf(image) is { } t && t.Contains("dev", StringComparison.OrdinalIgnoreCase);

    /// <summary>The note of one container: the version of its image (its health is the column beside the note).</summary>
    public static string? OfContainer(ContainerRow c) => Floating(c.Image) ? "hint.floating" : DevBuild(c.Image) ? "hint.dev" : null;

    /// <summary>The note of a stack. A core stack is not the app's to take over, so it is never "not taken over".</summary>
    public static string? OfStack(StackView stack, bool update, bool adopted, bool isCore)
    {
        if (update) return "hint.update";
        if (!adopted && !isCore && stack.Name != StackMath.Apps) return "hint.not_adopted";
        if (stack.Containers.Any(c => Floating(c.Image))) return "hint.floating";
        if (stack.Containers.Any(c => DevBuild(c.Image))) return "hint.dev";
        if (stack.Containers.Any(c => c.Running && c.Health == "none")) return "hint.no_health";
        return null;
    }
}
