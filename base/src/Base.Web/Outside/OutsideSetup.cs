using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>
/// The ready step of the guided setup for an outside provider's client (<see cref="BaseAppOptions.Setup"/>, decisions 796 and 797): an app that names the provider writes <c>Setup = [OutsideSetup.ClientStep("google")]</c> and needs no guide page,
/// no file drop and no check of its own (the guide is <see cref="OutsidePaths.Guide"/>). The step is the administrator's, may be skipped, and is done as soon as a client of that provider is stored (by the file or by hand) or the linked hub gives one (decision 857).
/// </summary>
public static class OutsideSetup
{
    /// <summary>The key of the step of a provider: <c>outside-google</c>.</summary>
    public static string Key(string provider) => "outside-" + provider;

    /// <summary>
    /// The step "Set up the client of <paramref name="provider"/>": its link is the guide page, its form is the drop (so the frame shows no "Done, next" of its own), and the check reads the clients as the system (<see cref="ReadOutsideClients"/>).
    /// Only a provider the base has a guide for (<see cref="OutsideProvider.HasGuide"/>); the provider still must be named in <see cref="BaseAppOptions.Outside"/>, or the page is not there.
    /// </summary>
    public static SetupStep ClientStep(string provider, Localized? title = null, Localized? text = null)
    {
        if (provider != OutsideProviders.GoogleName) throw new ArgumentException($"The base has no setup guide for the provider '{provider}'.", nameof(provider));
        return new SetupStep(Key(provider), title ?? new Localized("Set up Google", "Google einrichten"),
            text ?? new Localized("Only if you want Google: about ten minutes in the Google console, then drop one file here.", "Nur wenn du Google willst: etwa zehn Minuten in der Google-Konsole, dann legst du hier eine Datei ab."),
            OutsidePaths.Guide(provider), true, async call =>
            {
                var r = await call.Run(call.Service<ReadOutsideClients>(), new None());
                if (r.Ok && r.Value.Providers.Any(p => p.Name == provider && p.ClientId is not null)) return true;
                // no own client: the one of the linked hub counts (decision 857; the resolver asks the hub only when the app holds the right and a call is due)
                return await call.Service<OutsideClientResolver>().ResolveAsync(provider, call.Ct) is not null;
            })
        { HasForm = true };
    }
}
