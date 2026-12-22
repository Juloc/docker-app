using System.Text.Json;
using Base.Accounts;
using Base.Core;

namespace Base.Web;

/// <summary>A picture the AI made (<see cref="HubAi.DrawAsync(Guid, string, string, IReadOnlyList{AiImage}?, CancellationToken)"/>): <c>image/png</c>, <c>image/jpeg</c> or <c>image/webp</c>, read from its first bytes, and the bytes.</summary>
public sealed record AiPicture(string MediaType, byte[] Data);

public sealed partial class HubAi
{
    public const int MaxPromptChars = 8000, MaxPictureBytes = 16 * 1024 * 1024;

    /// <summary>How long one picture may take (it takes 45 to 60 seconds): call it from a job, never while a page waits. Settable for tests only.</summary>
    public TimeSpan DrawTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Orders a picture for the signed-in person (see the overload by id).</summary>
    public Task<Result<AiPicture>> DrawAsync(SessionIdentity person, string purpose, string prompt, IReadOnlyList<AiImage>? references = null, CancellationToken ct = default) =>
        DrawAsync(person.UserId, purpose, prompt, references, ct);

    /// <summary>
    /// Orders one picture from a text (<c>POST {hub}/api/ai/v1/images</c>), with up to <see cref="AiImages.MaxCount"/> pictures to follow (png, jpeg or webp, 8 MiB together). The order of <c>AskAsync</c>: the person's switch and a hub
    /// (else <c>ai_off</c>), the input (a prompt of 1 to 8000 characters, else <c>ai_failed</c>; references, else <c>ai_unsupported_input</c>), the call counted as ONE call, then sent. The platform's own AI cannot draw
    /// (<c>ai_unavailable</c>, nothing counted). The hub does not let an app draw until its owner set a month limit for pictures (<c>ai_pictures_not_allowed</c>). It takes 45 to 60 seconds and up to <see cref="DrawTimeout"/>:
    /// call it from a job, never while a page waits. Prompt and pictures are never logged and never kept.
    /// </summary>
    public async Task<Result<AiPicture>> DrawAsync(Guid userId, string purpose, string prompt, IReadOnlyList<AiImage>? references = null, CancellationToken ct = default)
    {
        CheckPurpose(purpose);
        var (result, hubCode) = await DrawCallAsync(userId, purpose, prompt ?? "", references is { Count: > 0 } ? references : null, ct, DayCount(userId));
        LogCall(purpose, result.Error, hubCode);
        return result;
    }

    private async Task<(Result<AiPicture> Result, string? HubCode)> DrawCallAsync(Guid userId, string purpose, string prompt, IReadOnlyList<AiImage>? references, CancellationToken ct, Count count)
    {
        if (!await EnabledAsync(userId, ct)) return (AiCodes.OffError(), null);
        var hub = await _keys.GetAiAsync(ct);
        if (!hub.Complete) return (AiCodes.OffError(), null);
        if (hub.Platform) return (AiCodes.UnavailableError(), null);                      // the platform's AI draws no pictures
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > MaxPromptChars) return (AiCodes.FailedError(), null);       // a bug of the caller: nothing is sent, nothing counted
        if (references is not null)
        {
            if (!AiImages.Acceptable(references) || await AiImages.PrepareAsync(references, ct) is not { } ready || ready.Any(i => i.MediaType == "image/gif"))     // the gateway takes no gif as a reference
                return (AiCodes.UnsupportedInputError(), null);
            references = ready;
        }
        if (await count.TakeAsync(ct) is { } refused) return (refused, null);

        using var req = await HubPostAsync(hub, "/api/ai/v1/images", DrawBody(purpose, prompt, references), userId, await _settings.GetInstanceAsync(ct), ct);
        return await SendAsync<AiPicture>(req, DrawTimeout, MaxPictureBytes, body => PictureType(body) is { } type ? new AiPicture(type, body) : AiCodes.FailedError(), count, ct);
    }

    /// <summary>No model: the hub takes the administrator's choice for the purpose, else its default.</summary>
    private static byte[] DrawBody(string purpose, string prompt, IReadOnlyList<AiImage>? references)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("purpose", purpose);
            w.WriteString("prompt", prompt);
            if (references is not null)
            {
                w.WriteStartArray("references");
                foreach (var image in references) { w.WriteStartObject(); w.WriteString("mediaType", image.MediaType); w.WriteBase64String("data", image.Data); w.WriteEndObject(); }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>The type from the first bytes, never from a header: png, jpeg, webp; anything else is no picture.</summary>
    private static string? PictureType(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
        : null;
}
