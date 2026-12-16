using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>What the frame sends to trade its code (decision 759): the code the window posted to it.</summary>
public sealed record FrameCodeInput(string Code);

/// <summary>
/// The window a frame of a desk opened signed in through the hub; with that session it asks for a one-time code (decision 759): 256 random bits, valid for 60 seconds, bound to the person of the session. The code goes to the opener of the window and to nobody else.
/// Execute: the logic owns its statements.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class MakeFrameHandover(FrameHandovers handovers) : Service<None, string>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<string>> Run(Call<None> c) => await handovers.MakeAsync(c.Caller.SessionId, c.Ct);
}

/// <summary>
/// The frame trades the code once for a new session of the same person (decision 759); the answer is the value of the framed cookie, which the page hands to the pipeline (it owns the cookie and its attributes, AUTH-02). Public: the frame has no session yet.
/// A wrong, a used or an old code all answer alike.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RedeemFrameHandover(FrameHandovers handovers) : Service<FrameCodeInput, string>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FrameCodeInput input) => string.IsNullOrEmpty(input.Code) || input.Code.Length > 100 ? Error.Invalid("frame.code", "The code is not valid.") : null;

    protected override async ValueTask<Result<string>> Run(Call<FrameCodeInput> c) => await handovers.RedeemAsync(c.In.Code, c.Client.Address, c.Client.UserAgent, c.Ct);
}
