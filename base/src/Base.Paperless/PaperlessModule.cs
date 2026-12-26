using System.Reflection;
using Base.Accounts;
using Base.Data;
using Base.Web;
using Base.Web.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Base.Paperless;

/// <summary>
/// One kind of document an app looks for. <paramref name="Id"/> is its key (a-z, 0-9, dash, underscore; stored, so never renamed), <paramref name="TitleKey"/> the text that names it,
/// <paramref name="DefaultTypePattern"/> the pattern a new search matches against the names of the document types, <paramref name="DefaultText"/> an optional text the title or the content must hold.
/// </summary>
public sealed record PaperlessKind(string Id, string TitleKey, string DefaultTypePattern, string? DefaultText = null);

/// <summary>What the app says about its Paperless reader: the permission of the person's services and the kinds it looks for.</summary>
public sealed record PaperlessOptions(string Permission, IReadOnlyList<PaperlessKind> Kinds)
{
    internal PaperlessKind? Find(string? id) => Kinds.FirstOrDefault(k => k.Id == id);

    /// <summary>How long one document may take, download included (a test shortens it); over it the document is tried again.</summary>
    internal TimeSpan DocumentLimit { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>After this long a job ends its batch early and queues the next one.</summary>
    internal TimeSpan BatchLimit { get; set; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// The optional Paperless reader (decision 916). An app takes it with <see cref="AddPaperless"/>, lists <see cref="Assembly"/> in <c>PartAssemblies</c>, <see cref="Migrations"/> in <c>Migrations</c>,
/// <see cref="Settings"/> in <c>Settings</c>, sets <c>UsesJobs</c> and registers one <see cref="IPaperlessConsumer"/> per kind.
/// </summary>
public static class PaperlessModule
{
    public const string AddressKey = "paperless.address", IntervalKey = "paperless.interval_minutes", NetworksKey = "paperless.networks";

    public const int DefaultIntervalMinutes = 60, MinIntervalMinutes = 15, MaxIntervalMinutes = 1440;

    public static Assembly Assembly => typeof(PaperlessModule).Assembly;

    public static MigrationSet Migrations => MigrationSet.FromAssembly(Assembly, "paperless");

    /// <summary>The settings of the installation: the one address, the interval and the own networks an administrator allows although they are networks of this server.</summary>
    public static IReadOnlyList<SettingRule> Settings =>
    [
        AddressRule,
        SettingRule.Int(IntervalKey, SettingScope.Instance, MinIntervalMinutes, MaxIntervalMinutes),
        SettingRule.TextList(NetworksKey, SettingScope.Instance, maxItems: 10, maxLength: 60, itemOk: s => Base.Web.Net.Outbound.ParseNetworks(s).Ok),
    ];

    /// <summary>The fields for the app's page of installation settings (<see cref="SettingsGroup"/>).</summary>
    public static IReadOnlyList<SettingField> Fields =>
    [
        new(AddressKey, SettingKind.Text, "paperless.setting.address") { HintKey = "paperless.setting.address_hint" },
        new(IntervalKey, SettingKind.Number, "paperless.setting.interval") { Default = "60" },
        new(NetworksKey, SettingKind.List, "paperless.setting.networks") { HintKey = "paperless.setting.networks_hint" },
    ];

    private static SettingRule AddressRule
    {
        get
        {
            var text = SettingRule.Text(AddressKey, SettingScope.Instance, PaperlessAddress.MaxLength);
            return text with
            {
                Normalize = v => v.ValueKind == System.Text.Json.JsonValueKind.String && PaperlessAddress.Form(v.GetString()) is { Ok: true } address
                    ? text.Normalize(System.Text.Json.JsonSerializer.SerializeToElement(address.Value.AbsoluteUri)) : null,
            };
        }
    }

    public static IServiceCollection AddPaperless(this IServiceCollection services, PaperlessOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Permission) || options.Kinds.Count == 0) throw new ArgumentException("A Paperless reader names its permission and at least one kind.", nameof(options));
        if (options.Kinds.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count() != options.Kinds.Count || options.Kinds.Any(k => !PaperlessStore.KindShape(k.Id)))
            throw new ArgumentException("The ids of the kinds are different and 1 to 40 characters of a-z, 0-9, dash and underscore.", nameof(options));
        services.AddSingleton(options);
        services.TryAddSingleton(sp => new PaperlessClient(sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IPaperlessSource>(sp => sp.GetRequiredService<PaperlessClient>());
        services.AddSingleton<PaperlessStore>();
        services.AddSingleton<PaperlessAccess>();
        services.AddSingleton<IJobHandler, PaperlessRunner>();
        services.AddSingleton<PaperlessScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<PaperlessScheduler>());
        return services;
    }
}
