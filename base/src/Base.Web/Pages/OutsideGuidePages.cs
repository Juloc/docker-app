using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The step-by-step guide to set a provider's client up (decision 796's step <see cref="OutsideSetup.ClientStep"/> leads here; today Google only, <see cref="OutsideProvider.HasGuide"/>): five numbered cards, each with its direct link at the console and the exact values
/// to copy, the last one the file drop. Administrators only. With the client stored it only says so and warns when the file's return addresses lack this app's callback. The drop posts to <see cref="OutsideClientUploadPage"/> with <c>?from=guide</c>,
/// which leads back here on a failure and on to the next step of the guided setup on success. Opened by the guided setup (<c>?setup=&lt;key&gt;</c>) the page brings the frame's own "Skip", since a step with a form of its own has none.
/// </summary>
// Budget: one read of the clients (one statement).
[Budget(Calls = 2, Trips = 3)]
[Page(OutsideGuidePage.Pattern, BasePermissions.Settings, MaxBody = 4096)]
internal sealed class OutsideGuidePage(OutsideRegistry registry, ReadOutsideClients read, AppInfo app) : Page
{
    public const string Pattern = "/settings/outside/{provider}/setup";

    // the guide is written for Google's console (addresses and words of its screens); another provider with a guide gets its own cards here
    private const string Console = "https://console.cloud.google.com/";

    /// <summary>The value of the field "do" that the frame takes as the skip of a step (a constant, so the scan of error codes does not mistake it for one).</summary>
    private const string SkipDo = "skip";

    private OutsideProvider _provider = null!;
    private OutsideClientView? _client;
    private string _callback = "", _origin = "";
    private string? _step, _error;

    public override async ValueTask Load(PageContext c)
    {
        if (registry.Find(c.Route("provider")) is not { HasGuide: true } provider) { c.Fail(Error.NotFound()); return; }
        _provider = provider;
        _origin = c.Origin;
        _callback = c.Origin + provider.CallbackPath;
        _step = SetupFrame.From(c);
        var shown = c.Query("outside_error");
        _error = shown is { Length: > 0 and <= 60 } && (shown == "other" || OutsideGuide.Known(shown)) ? shown : null;
        var clients = await c.Run(read, new None());
        if (!clients.Ok) { c.Fail(clients.Error!); return; }
        _client = clients.Value.Providers.FirstOrDefault(p => p.Name == provider.Name && p.ClientId is not null);
    }

    public override void Define(PageBody page)
    {
        var display = char.ToUpperInvariant(_provider.Name[0]) + _provider.Name[1..];
        page.Title("outside.guide.title").Layout("narrow stack").Back(_step is null ? OutsideClientsPage.Address : SetupFrame.Address + "?" + SetupFrame.Overview + "=1");
        if (_client is { ClientId: { } id })
        {
            page.Add(Notice.Ok(new El(Tag.B, new Say("outside.guide.done.title", ("name", display))), new Text(" "), new T("outside.guide.done.text")));
            page.Add(new Muted(new Say("outside.guide.done.id", ("id", OutsideClientFile.Shorten(id)))));
            if (_client.HoldsCallback(_origin) == false)
            {
                // the stored file lacks this app's callback: the two cards that fix it (add the address at Google, drop the new file) come back
                page.Add(Notice.Warn(new Say("outside.mismatch", ("name", display))));
                page.Add(ClientCard());
                page.Add(DropCard());
            }
            // opened by the guided setup, the step has a form of its own, so the frame shows no "Done, next": the way on is here
            page.Add(Cluster(_step is { } key
                ? new LinkButton(SetupFrame.AfterStep(key), "guided.done_next", ButtonKind.Primary)
                : new LinkButton(OutsideClientsPage.Address, "outside.guide.done.go", ButtonKind.Primary)));
            return;
        }
        page.Add(new Muted(new Say("outside.guide.intro", ("name", display))));
        if (_error is not null) page.Add(Notice.Danger(new ErrorText(_error)));
        page.Add(Section("og-1", "outside.guide.s1.title", P("outside.guide.s1.text"), Cluster(Out(Console + "projectcreate", "outside.guide.s1.go")), new CopyText(app.Name)));
        page.Add(Section("og-2", "outside.guide.s2.title", [P("outside.guide.s2.text"), .. _provider.GuideApis.Select(api =>
            Cluster(new El(Tag.Code, new Text(api)), Out(GoogleApis.Find(api) is { } known ? GoogleApis.EnableUrl(known) : GoogleApis.LibraryUrl(api), "outside.guide.s2.go")))]));
        page.Add(Section("og-3", "outside.guide.s3.title", P("outside.guide.s3.text"), Cluster(Out(Console + "auth/branding", "outside.guide.s3.go1"), Out(Console + "auth/audience", "outside.guide.s3.go2")), P("outside.guide.s3.why")));
        page.Add(ClientCard());
        page.Add(DropCard());
        // opened by the guided setup: a step with its own form brings its own "Skip" (the frame shows none for it); it is the frame's skip, so the provider stays optional
        if (_step is not null)
            page.Add(new Form(SetupFrame.Address, new HiddenField("key", _step), new HiddenField("do", SkipDo), new Button("guided.skip", ButtonKind.Quiet) { IconName = Ic.Clock }) { Layout = "cluster" });
    }

    private IComponent ClientCard() =>
        Section("og-4", "outside.guide.s4.title", P("outside.guide.s4.text"), Cluster(Out(Console + "auth/clients/create", "outside.guide.s4.go")), P("outside.guide.s4.redirect"), new CopyText(_callback), P("outside.guide.s4.download"));

    private IComponent DropCard()
    {
        var action = OutsidePaths.ClientUpload(_provider.Name) + "?from=guide" + (_step is null ? "" : "&" + SetupFrame.Param + "=" + Uri.EscapeDataString(_step));
        return Section("og-5", "outside.guide.s5.title", P("outside.guide.s5.text"),
            new FileDrop(action, "file") { Accept = ".json,application/json", TitleKey = "outside.guide.drop.title", HintKey = "outside.guide.drop.hint", SubmitKey = "outside.guide.drop.send",
                Hidden = [(StepUpRule.ButtonField, "outside.client")] },              // the send button is the confirmation (decision 465)
            Cluster(new LinkButton(OutsideClientsPage.Address, "outside.guide.by_hand", ButtonKind.Quiet)));
    }

    private static IComponent P(string key) => new El(Tag.P, new T(key));

    private static IComponent Cluster(params IComponent[] parts) => new El(Tag.Div, parts).Class("cluster");

    private static IComponent Out(string href, string labelKey) => new LinkButton(href, labelKey, ButtonKind.Tonal) { NewTab = true, IconName = Ic.External };

    private static IComponent Section(string id, string titleKey, params IComponent[] body) => new Card(titleKey, body) { Id = id };
}

/// <summary>The codes of a refused upload the guide has words for, and the words: a code that has a text (<c>err.outside.…</c>), else the plain "that did not work". Never any word that came from the address.</summary>
internal static class OutsideGuide
{
    public static bool Known(string code) => OutsideClientFile.Codes.Contains(code) || code == "outside.standin_client";
}

internal sealed class ErrorText(string code) : IComponent
{
    public void Write(ref Html h)
    {
        if (code == "other" || !h.TryT("err." + code)) h.T("outside.guide.err_generic");
    }
}
