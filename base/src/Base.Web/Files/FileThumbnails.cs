using System.Threading.Channels;
using Base.Accounts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetVips;

namespace Base.Web.Files;

/// <summary>
/// The thumbnails of pictures (FILE-06, decision 410): an <see cref="IFileObserver"/> that, after a png, jpeg, gif or webp file is stored, makes a WebP picture of at most <see cref="Side"/> pixels on its longest side beside the bytes
/// (<see cref="FileDisk.ThumbPathOf"/>; never in the database). It runs OFF the request, in one background worker with a small queue (a full queue drops the job: a file without a thumbnail still works).
/// The picture is decoded in a limited way, because a picture is the oldest way to hand a decoder a bomb: only the four loaders FILE-02 detects are allowed (every other loader of libvips, SVG, PDF, HEIC and the rest, is blocked
/// for the whole process), the header is read first and a picture above <see cref="MaxPixels"/> is refused before one pixel is decoded, one job runs at a time on one thread with a small cache, and a job that runs longer than
/// <see cref="Timeout"/> is cancelled. No fault ever reaches the caller: it is logged, and the file stays without a thumbnail.
/// </summary>
public sealed class FileThumbnails(FileDisk disk, ILogger<FileThumbnails> log) : BackgroundService, IFileObserver
{
    public const int Side = 256, Quality = 80;

    /// <summary>40 megapixels: a 8000 x 5000 photograph is in, a forged header of 60000 x 60000 is out. Larger would need more memory than a thumbnail is worth.</summary>
    public const long MaxPixels = 40_000_000;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private static readonly string[] Types = ["image/png", "image/jpeg", "image/gif", "image/webp"];

    /// <summary>The loaders that may run, by the file (the thumbnail is made from the path): FILE-02's four types. Everything else of <c>VipsForeignLoad</c> is blocked, also these four from a buffer or a stream (the names are the concrete classes: unblocking a parent does not reach them).</summary>
    private static readonly string[] Loaders = ["VipsForeignLoadPngFile", "VipsForeignLoadJpegFile", "VipsForeignLoadNsgifFile", "VipsForeignLoadWebpFile"];

    private static readonly object InitLock = new();
    private static bool _ready, _broken;

    private readonly Channel<(Guid Id, string Path)> _queue = Channel.CreateBounded<(Guid, string)>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private int _pending;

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
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        string? temp = null;
        try
        {
            if (!Ready()) return false;
            var bytes = await Task.Run(() => Render(path, timeout.Token), timeout.Token);
            if (bytes is null) { log.LogInformation("A picture is too large for a thumbnail (file {Id}).", id); return false; }
            await using (var output = disk.NewTemp(out temp)) await output.WriteAsync(bytes, ct);
            if (!File.Exists(path)) return false;       // the file was removed while the thumbnail was made: none is kept
            File.Move(temp, disk.ThumbPathOf(id), overwrite: true);
            temp = null;
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            log.LogWarning(e, "No thumbnail could be made for a stored picture (file {Id}); the file stays as it is.", id);
            return false;
        }
        finally { if (temp is not null) FileDisk.DeleteTemp(temp); }
    }

    /// <summary>The WebP bytes, or null above the pixel cap. The header is read first (lazy open: no pixel is decoded), then libvips shrinks while it loads, so a large picture is never held whole.</summary>
    private static byte[]? Render(string path, CancellationToken ct)
    {
        using (var head = Image.NewFromFile(path, access: Enums.Access.Sequential, failOn: Enums.FailOn.Error))
            if ((long)head.Width * head.Height > MaxPixels) return null;
        using var thumb = Image.Thumbnail(path, Side, Side, Enums.Size.Down, failOn: Enums.FailOn.Error);
        thumb.SetProgress(new Progress<int>(), ct);       // a cancelled token stops the evaluation
        return thumb.WebpsaveBuffer(q: Quality, keep: Enums.ForeignKeep.None);
    }

    /// <summary>Sets the limits of libvips once for the process (they are global): the loaders, one thread, a small cache. False when the native library does not load; the part then makes no thumbnails and says so once.</summary>
    private bool Ready()
    {
        lock (InitLock)
        {
            if (_ready) return true;
            if (_broken) return false;
            try
            {
                NetVips.NetVips.BlockUntrusted = true;
                Operation.Block("VipsForeignLoad", true);
                foreach (var loader in Loaders) Operation.Block(loader, false);
                NetVips.NetVips.Concurrency = 1;
                Cache.Max = 10;
                Cache.MaxMem = 64 * 1024 * 1024;
                Cache.MaxFiles = 4;
                _ready = true;
            }
            catch (Exception e)
            {
                _broken = true;
                log.LogWarning(e, "libvips did not load: pictures get no thumbnails.");
            }
            return _ready;
        }
    }
}
