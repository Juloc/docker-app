using NetVips;

namespace Base.Web.Images;

/// <summary>A loader of libvips an app may switch on besides the four of FILE-02 (for example HEIF): its nickname as <c>vips-loader</c> says it and the class that is unblocked. The loaders of a file only, never of a buffer or a stream.</summary>
public sealed record ImageLoader(string Nickname, string Class)
{
    /// <summary>HEIF and HEIC from a file, when the native build of libvips carries libheif (the call fails as unreadable when it does not).</summary>
    public static readonly ImageLoader Heif = new("heifload", "VipsForeignLoadHeifFile");
}

/// <summary>What a call to <see cref="ImageDerivatives"/> or <see cref="ImageFacts"/> may open beyond the default: <see cref="Extra"/> names more loaders. The default list stays FILE-02's four (png, jpeg, gif, webp).</summary>
public sealed record ImageOptions(IReadOnlyList<ImageLoader>? Extra = null)
{
    public static readonly ImageOptions Default = new();
}

/// <summary>
/// The one setup of libvips for the whole process (FILE-06, decision 410; the limits of libvips are global): every loader is blocked except FILE-02's four from a file (the names are the concrete classes: unblocking a parent
/// does not reach them), libvips runs on one thread with a small cache. A caller that opts in to more loaders (<see cref="ImageOptions.Extra"/>) unblocks those for the process too, but each call still checks the loader the
/// file really needs against its own list (<see cref="Allows"/>), so one caller's opt-in never opens another caller's door.
/// </summary>
internal static class ImageSetup
{
    private static readonly string[] DefaultClasses = ["VipsForeignLoadPngFile", "VipsForeignLoadJpegFile", "VipsForeignLoadNsgifFile", "VipsForeignLoadWebpFile"];

    /// <summary>The <c>vips-loader</c> names of FILE-02's four types.</summary>
    public static readonly string[] DefaultNicknames = ["pngload", "jpegload", "gifload", "webpload"];

    private static readonly object InitLock = new();
    private static readonly HashSet<string> Unblocked = [];
    private static bool _ready, _broken;

    /// <summary>Why libvips did not load, once it failed; null otherwise.</summary>
    public static Exception? Failure { get; private set; }

    /// <summary>Sets the limits once and unblocks the extra loaders asked for. False when the native library does not load.</summary>
    public static bool Ready(ImageOptions? options = null)
    {
        lock (InitLock)
        {
            if (_broken) return false;
            try
            {
                if (!_ready)
                {
                    NetVips.NetVips.BlockUntrusted = true;
                    Operation.Block("VipsForeignLoad", true);
                    foreach (var loader in DefaultClasses) Operation.Block(loader, false);
                    NetVips.NetVips.Concurrency = 1;
                    Cache.Max = 10;
                    Cache.MaxMem = 64 * 1024 * 1024;
                    Cache.MaxFiles = 4;
                    _ready = true;
                }
                foreach (var extra in options?.Extra ?? [])
                    if (Unblocked.Add(extra.Class)) Operation.Block(extra.Class, false);
            }
            catch (Exception e)
            {
                _broken = true;
                Failure = e;
            }
            return _ready && !_broken;
        }
    }

    /// <summary>Whether the loader libvips picked for a file (<c>vips-loader</c>) is on this call's list: the four of FILE-02 and the extra ones it named.</summary>
    public static bool Allows(string? loader, ImageOptions? options) =>
        loader is not null && (Array.IndexOf(DefaultNicknames, loader) >= 0 || (options?.Extra?.Any(e => e.Nickname == loader) ?? false));
}
