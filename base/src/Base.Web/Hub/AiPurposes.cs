using System.Net.Http.Headers;
using System.Text.Json;
using Base.Web.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>What a task of the AI makes: a text, speech or a picture.</summary>
public enum AiPurposeKind { Text, Speech, Image }

/// <summary>One task an app gives the AI (AI-01): its fixed <paramref name="Key"/> (the purpose of <c>AskAsync</c> and <c>DrawAsync</c>, <c>novel.figure</c>), its kind and its name in German and English, shown on the app's page at the AI app, where its owner can choose a model for it.</summary>
public sealed record AiPurpose(string Key, AiPurposeKind Kind, string De, string En);

/// <summary>The tasks an app registered with <c>AddAiPurposes</c>.</summary>
internal sealed class AiPurposes
{
    public const int Max = 20, MaxNameChars = 60;

    private readonly HashSet<string> _keys;

    public AiPurposes(IReadOnlyList<AiPurpose> list)
    {
        _keys = new HashSet<string>(StringComparer.Ordinal);
        if (list.Count > Max) throw new ArgumentException($"An app has at most {Max} AI purposes.", nameof(list));
        foreach (var p in list)
        {
            if (p is null) throw new ArgumentException("An AI purpose is missing.", nameof(list));
            if (!HubAi.IsPurposeKey(p.Key)) throw new ArgumentException($"The purpose '{p.Key}' is not a short key: a-z, digits, dot, dash, underscore, at most 40 characters.", nameof(list));
            if (!Enum.IsDefined(p.Kind)) throw new ArgumentException($"The purpose '{p.Key}' has an unknown kind.", nameof(list));
            if (!Name(p.De) || !Name(p.En)) throw new ArgumentException($"The purpose '{p.Key}' needs a German and an English name of 1 to {MaxNameChars} characters.", nameof(list));
            if (!_keys.Add(p.Key)) throw new ArgumentException($"The purpose '{p.Key}' is there twice.", nameof(list));
        }
        Body = Write(list);
    }

    /// <summary>The body of <c>PUT /api/ai/v1/purposes</c>.</summary>
    public byte[] Body { get; }

    public bool Has(string key) => _keys.Contains(key);

    private static bool Name(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameChars && !name.Any(char.IsControl);

    private static byte[] Write(IReadOnlyList<AiPurpose> list)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            foreach (var p in list)
            {
                w.WriteStartObject();
                w.WriteString("key", p.Key);
                w.WriteString("kind", p.Kind switch { AiPurposeKind.Speech => "speech", AiPurposeKind.Image => "image", _ => "text" });
                w.WriteStartObject("name"); w.WriteString("de", p.De); w.WriteString("en", p.En); w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        return ms.ToArray();
    }
}

public static class AiPurposeRegistration
{
    /// <summary>
    /// Registers the app's tasks of the AI, once: <c>services.AddAiPurposes(new AiPurpose("novel.figure", AiPurposeKind.Image, "Figur zeichnen", "Draw a figure"))</c>. The base tells them to the AI gateway in the background and sends
    /// the purpose with the calls of <c>AskAsync</c> that name one of them, so the gateway's owner can choose a model per task. A wrong key or name, a double key, more than 20 or a second registration throw at the start.
    /// An app that registers none sees no change.
    /// </summary>
    public static IServiceCollection AddAiPurposes(this IServiceCollection services, params AiPurpose[] purposes)
    {
        ArgumentNullException.ThrowIfNull(purposes);
        if (services.Any(s => s.ServiceType == typeof(AiPurposes))) throw new InvalidOperationException("The AI purposes are registered once.");
        if (purposes.Length == 0) return services;
        services.AddSingleton(new AiPurposes([.. purposes]));
        services.AddSingleton<AiPurposesReporter>();
        services.AddHostedService(sp => sp.GetRequiredService<AiPurposesReporter>());
        return services;
    }
}

/// <summary>
/// Tells the AI gateway the app's tasks: once at the start and again when the hub's address or key changed (looked at every <see cref="Period"/>). Best effort: a gateway that is away is tried again with growing pauses up to an hour;
/// an older gateway (404) is one log line and tried again after a day. Never blocks the start and no part of the health. Nothing without a complete hub key, and nothing to the platform's own AI.
/// </summary>
internal sealed class AiPurposesReporter(AiPurposes purposes, HubAi ai, HubKeyStore keys, TimeProvider clock, ILogger<AiPurposesReporter> log) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _one = new(1, 1);
    private (string Url, string Key)? _to;       // the connection the rest is about
    private bool _told, _oldLogged;
    private int _failed;
    private DateTimeOffset _notBefore;

    /// <summary>One look: tells the list when it is due. One at a time.</summary>
    public async Task TickAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var hub = await keys.GetAiAsync(ct);
            if (!hub.Complete || hub.Platform) return;
            var to = (Url: hub.CallUrl!, Key: hub.Key!);
            if (_to != to) { _to = to; _told = _oldLogged = false; _failed = 0; _notBefore = default; }
            if (_told || clock.GetUtcNow() < _notBefore) return;
            var status = await ai.PutPurposesAsync(hub, purposes.Body, ct);
            if (status is >= 200 and < 300) { _told = true; return; }
            if (status == 404)
            {
                _notBefore = clock.GetUtcNow() + TimeSpan.FromDays(1);
                if (!_oldLogged) log.LogInformation("AI purposes: this gateway does not know them yet (404), tried again in a day");
                _oldLogged = true;
                return;
            }
            _notBefore = clock.GetUtcNow() + HubMessageFlusher.Backoff(++_failed);
            log.LogInformation("AI purposes: not told ({Status}), tried again later", status);
        }
        finally { _one.Release(); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();                                   // the start never waits for this
        using var timer = new PeriodicTimer(Period);
        try
        {
            do
            {
                try { await TickAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("The AI purposes could not be told ({Type}); it is tried again.", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
