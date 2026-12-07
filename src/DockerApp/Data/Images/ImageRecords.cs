using System.Text.RegularExpressions;
using Base.Core;

namespace DockerApp.Images;

/// <summary>An image by its id without <c>sha256:</c> (64 hex characters).</summary>
public sealed partial record ImageIdInput(string Id)
{
    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex Hex();

    public Error? Check()
    {
        var v = new Validator();
        if (Id is null || !Hex().IsMatch(Id)) v.Fail("id", Validator.NotValid);
        return v.Error;
    }
}

/// <summary>What the question before a pull or a removal shows: the image (its tags, or none), its size, the containers that use it and, when it may not go on, why (a fixed code).</summary>
public sealed record ImageAsk(string Id, IReadOnlyList<string> Tags, long Size, IReadOnlyList<string> UsedBy, string? Refusal)
{
    public string Name => Tags.Count > 0 ? Tags[0] : DockerApp.Cleanup.CleanupPlan.ShortId(Id);
}
