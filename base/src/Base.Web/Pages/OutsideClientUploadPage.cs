using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The upload of the client file (the form of the guide's last card, a <see cref="FileDrop"/>): administrators only (the page's permission, and the service asks again), through the base's form rules (the own origin and the session's token come first). The file is read here
/// only as far as the cap allows, decoded as strict UTF-8 and handed to <see cref="SaveOutsideClientFile"/>, which parses it with strict limits. Nothing of the file is ever sent back: a failure leads to the guide with a code that has a text.
/// </summary>
// Budget: the save writes through the store's own connection (a settings form, as the page of the clients).
[Budget(Calls = 2, Trips = 4)]
[Page(OutsideClientUploadPage.Pattern, BasePermissions.Settings, PostOnly = true, MaxBody = 64 * 1024)]
internal sealed class OutsideClientUploadPage(OutsideRegistry registry, SaveOutsideClientFile save) : Page
{
    public const string Pattern = "/settings/outside/{provider}/client";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    /// <summary>Where a refusal leads: always the guide, with the step's key when the guide was opened by the guided setup.</summary>
    private static PageResult Back(PageContext c, OutsideProvider provider, string code) =>
        PageResult.Redirect(OutsidePaths.Guide(provider.Name) + "?outside_error=" + code + (SetupFrame.From(c) is { } key ? "&" + SetupFrame.Param + "=" + Uri.EscapeDataString(key) : ""));

    private static bool FromGuide(PageContext c) => c.Query("from") == "guide";

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (registry.Find(c.Route("provider")) is not { HasGuide: true } provider) return PageResult.Fail(Error.NotFound());
        var files = c.Request.Form.Files;
        if (files.Count != 1 || files[0].Length == 0) return Back(c, provider, "outside.file_missing");
        var file = files[0];
        if (OutsideClientFile.RefuseName(file.FileName) is { } type) return Back(c, provider, type);
        if (file.Length > OutsideClientFile.MaxBytes) return Back(c, provider, "outside.file_too_big");

        string text;
        try
        {
            await using var stream = file.OpenReadStream();
            var buffer = new byte[OutsideClientFile.MaxBytes + 1];
            var n = 0;
            while (n < buffer.Length && await stream.ReadAsync(buffer.AsMemory(n), c.Ct) is > 0 and var got) n += got;
            if (n > OutsideClientFile.MaxBytes) return Back(c, provider, "outside.file_too_big");
            text = new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(buffer, 0, n);
        }
        catch (System.Text.DecoderFallbackException) { return Back(c, provider, "outside.file_json"); }

        var result = await c.Run(save, new OutsideClientFileInput(provider.Name, file.FileName, text));
        if (result.Ok)
        {
            if (FromGuide(c) && SetupFrame.From(c) is { } step) return PageResult.Redirect(SetupFrame.AfterStep(step));
            return PageResult.Redirect(FromGuide(c) ? OutsidePaths.Guide(provider.Name) : OutsideClientsPage.Address, "outside.file_saved");
        }
        return Back(c, provider, OutsideGuide.Known(result.Error!.Code) ? result.Error.Code : "other");
    }
}
