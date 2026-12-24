using Microsoft.AspNetCore.Http;

namespace Base.Ui;

/// <summary>
/// The mark on every endpoint base maps: its pages and parts (the app's too, they are base's pages), the files under the build id, sign-in and the other doors, the service
/// endpoints and the live streams. An app that serves base beside pages of its own asks <see cref="Is"/> (or <c>BaseApp.IsBaseRequest</c>) which requests are base's; there is no list of paths.
/// </summary>
public sealed class BaseEndpoint
{
    /// <summary>The one mark.</summary>
    public static BaseEndpoint Mark { get; } = new();

    private BaseEndpoint() { }

    /// <summary>Whether base mapped this endpoint. Null (no endpoint was chosen) is not one of base's.</summary>
    public static bool Is(Endpoint? endpoint) => endpoint?.Metadata.GetMetadata<BaseEndpoint>() is not null;
}
