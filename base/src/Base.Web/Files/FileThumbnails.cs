using System.Threading.Channels;
using Base.Accounts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Base.Web.Images;

namespace Base.Web.Files;

/// <summary>
/// The thumbnails of pictures (FILE-06, decision 410): an <see cref="IFileObserver"/> that, after a png, jpeg, gif or webp file is stored, makes a WebP picture of at most <see cref="Side"/> pixels on its longest side beside the bytes
/// (<see cref="FileDisk.ThumbPathOf"/>; never in the database). It runs OFF the request, in one background worker with a small queue (a full queue drops the job: a file without a thumbnail still works).
/// The picture is made by <see cref="ImageDerivatives"/>, which decodes in the limited way (only the four loaders FILE-02 detects, the header read first and a picture above its limit (<see cref="PictureLimits"/>: 200 megapixels for a JPEG,
/// 40 for the rest) refused before one pixel is decoded, one job at a time on one thread with a small cache, a time limit of <see cref="Timeout"/>). No fault ever reaches the caller: it is logged, and the file stays without a thumbnail.
/// </summary>
public sealed class FileThumbnails(FileDisk disk, ILogger<FileThumbnails> log) : BackgroundService, IFileObserver
{
    public const int Side = 256, Quality = ImageDerivatives.Quality;

    public static readonly TimeSpan Timeout = ImageDerivatives.Timeout;

    private static readonly string[] Types = ["image/png", "image/jpeg", "image/gif", "image/webp"];

    private readonly Channel<(Guid Id, string Path)> _queue = Channel.CreateBounded<(Guid, string)>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private int _pending;
    private bool _unavailableSaid;

    /// <summary>Whether a file of this type gets a thumbnail.</summary>
    public static bool Wants(string mediaType) => Array.IndexOf(Types, mediaType) >= 0;

    public ValueTask SavedAsync(StoredFile file, string path, CancellationToken ct)
    {
        if (Wants(file.MediaType) && _queue.Writer.TryWrite((file.Id, path))) Interlocked.Increment(ref _pending);
        return ValueTask.CompletedTask;
    }

    public ValueTask RemovedAsync(Guid id, CancellationToken ct)
    {
        try { File.Delete(disk.ThumbPathOf(id)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning(e, "The thumbnail of a removed file could not be removed."); }
        return ValueTask.CompletedTask;
    }

    /// <summary>For a test: waits until every queued job is done.</summary>
    internal async Task DrainAsync(CancellationToken ct)
    {
        while (Volatile.Read(ref _pending) > 0) await Task.Delay(20, ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var (id, path) in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try { await MakeAsync(id, path, stoppingToken); }
                finally { Interlocked.Decrement(ref _pending); }
            }
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }

    /// <summary>Makes the thumbnail of the file at <paramref name="path"/>; true when it is there afterwards. Never throws (but cancellation of <paramref name="ct"/> by the caller).</summary>
    public async Task<bool> MakeAsync(Guid id, string path, CancellationToken ct)
    {
        string? temp = null;
        try
        {
            if (!ImageDerivatives.Available)
            {
                if (!_unavailableSaid) { _unavailableSaid = true; log.LogWarning("libvips did not load: pictures get no thumbnails."); }
                return false;
            }
            var bytes = await ImageDerivatives.WebpAsync(path, Side, ct: ct);
            await using (var output = disk.NewTemp(out temp)) await output.WriteAsync(bytes, ct);
            if (!File.Exists(path)) return false;       // the file was removed while the thumbnail was made: none is kept
            File.Move(temp, disk.ThumbPathOf(id), overwrite: true);
            temp = null;
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (ImageRefusedException e) when (e.Reason == ImageRefusal.TooLarge)
        {
            log.LogInformation("A picture is too large for a thumbnail (file {Id}).", id);
            return false;
        }
        catch (Exception e)
        {
            log.LogWarning(e, "No thumbnail could be made for a stored picture (file {Id}); the file stays as it is.", id);
            return false;
        }
        finally { if (temp is not null) FileDisk.DeleteTemp(temp); }
    }
}
