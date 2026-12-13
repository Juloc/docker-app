using Base.Core;

namespace Base.Ui;

/// <summary>The words for an error that belongs to no field: the text the error names itself (<see cref="Error.TextKey"/>), else its code names the text (<c>err.&lt;code&gt;</c>), a lockout says how long to wait, anything unknown says "went wrong".</summary>
public sealed class ProblemText(Error error) : IComponent
{
    public void Write(ref Html h)
    {
        if (error.Kind == ErrorKind.TooMany && h.Texts.Has("err.too_many")) { h.T("err.too_many", ("seconds", Math.Max(1, error.RetryAfter))); return; }
        // a reason the app itself gave (the veto of a person's deletion, decision 588) is shown in its own words; a key that is not a text falls back to the text of the code
        if (error.TextKey is { } own && h.Texts.Has(own)) { h.T(own); return; }
        var key = "err." + error.Code;
        h.T(h.Texts.Has(key) ? key : "err.failed");
    }
}
