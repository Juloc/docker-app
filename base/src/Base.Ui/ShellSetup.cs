using Base.Service;

namespace Base.Ui;

/// <summary>
/// What the page pipeline asks of an app's guided setup (decision 796); registered only by an app that declares steps. The pipeline stays free of the app's options: it asks, the setup answers.
/// </summary>
public interface IShellSetup
{
    /// <summary>The page an administrator who opens the app's home for the first time is sent to (once; the state is marked started here); null for everybody else and every later visit.</summary>
    ValueTask<string?> FirstVisitAsync(RequestScope scope, Caller caller, CancellationToken ct);

    /// <summary>The banner "N of M done" over the pages of an administrator while the setup is begun, not hidden and not finished; null otherwise, and always null on the setup page itself.</summary>
    ValueTask<IComponent?> BannerAsync(RequestScope scope, Caller caller, string path, string here, CancellationToken ct);
}
