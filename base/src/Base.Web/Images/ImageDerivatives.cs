using Base.Web.Files;
using NetVips;

namespace Base.Web.Images;

/// <summary>A clockwise turn in steps of 90 degrees, a mirror (left to right) and a crop: the simple edit a picture may carry. It is applied to the picture as it looks upright (the EXIF orientation first), in this order: crop, mirror, turn.</summary>
/// <param name="Rotate">0, 90, 180 or 270 degrees clockwise.</param>
/// <param name="Mirror">Left and right swapped (after the crop, before the turn).</param>
/// <param name="Crop">The rectangle to keep, in pixels of the upright source picture; null keeps all.</param>
public sealed record ImageEdit(int Rotate = 0, bool Mirror = false, ImageCrop? Crop = null)
{
    public bool IsNone => Rotate == 0 && !Mirror && Crop is null;

    /// <summary>What is wrong with the edit, or null.</summary>
    public string? Problem() =>
        Rotate is not (0 or 90 or 180 or 270) ? "Rotate is 0, 90, 180 or 270."
        : Crop is { } c && (c.Left < 0 || c.Top < 0 || c.Width < 1 || c.Height < 1) ? "The crop starts inside the picture and is at least one pixel large."
        : null;
}

/// <summary>A rectangle in source pixels: left and top from the upper left corner of the upright picture.</summary>
public sealed record ImageCrop(int Left, int Top, int Width, int Height);

/// <summary>Why a picture was not made.</summary>
public enum ImageRefusal
{
    /// <summary>Above the pixel cap (<c>PictureLimits</c>: 200 megapixels for a JPEG, 40 for the rest), refused from the header.</summary>
    TooLarge,
    /// <summary>libvips could not read it, or has no loader that is allowed (SVG, PDF, TIFF and every other type that is not on the list are blocked).</summary>
    Unreadable,
    /// <summary>A loader was found that this call did not name (the process may have switched it on for another caller).</summary>
    NotAllowed,
    /// <summary>The edit is wrong (a crop outside the picture, a turn that is not a multiple of 90).</summary>
    BadEdit,
    /// <summary>It took longer than <see cref="ImageDerivatives.Timeout"/>.</summary>
    TooSlow,
    /// <summary>The native library of libvips does not load on this machine.</summary>
    Unavailable,
}

/// <summary>A derivative that was refused or could not be made; <see cref="Reason"/> says why. Never carries a path or a name of a person.</summary>
public sealed class ImageRefusedException(ImageRefusal reason, string message, Exception? inner = null) : Exception(message, inner)
{
    public ImageRefusal Reason { get; } = reason;
}

/// <summary>
/// Smaller copies of a picture (FILE-06, decision 410; the part the file thumbnails and the photo app share): a WebP of at most <c>side</c> pixels on its longest side from a file path, turned upright by its EXIF orientation, with an
/// optional simple <see cref="ImageEdit"/>, with every kind of metadata left out (no place, no camera). An image decoder is the largest parser a server runs on bytes a stranger chose, so it is used in the locked-down way of today's
/// thumbnails and nowhere else: only the loaders of FILE-02's four types (png, jpeg, gif, webp) run from a file, unless the call names more (<see cref="ImageOptions.Extra"/>); the header is read first and a picture above its pixel cap is
/// refused before one pixel is decoded; libvips runs on one thread with a small cache; ONE derivative is made at a time in the process, and one that runs longer than <see cref="Timeout"/> is cancelled. A fault is an
/// <see cref="ImageRefusedException"/>; nothing else but the caller's own cancellation leaves a call.
/// </summary>
public static class ImageDerivatives
{
    public const int Quality = 80, MinSide = 16, MaxSide = 4096;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Whether libvips loads on this machine (the setup runs on the first ask).</summary>
    public static bool Available => ImageSetup.Ready();

    /// <summary>The WebP bytes of the picture at <paramref name="path"/> with its longest side at most <paramref name="side"/> (never enlarged).</summary>
    /// <exception cref="ImageRefusedException">The picture is refused or cannot be made.</exception>
    public static async Task<byte[]> WebpAsync(string path, int side, ImageEdit? edit = null, ImageOptions? options = null, CancellationToken ct = default)
    {
        if (side is < MinSide or > MaxSide) throw new ArgumentOutOfRangeException(nameof(side), $"The side is {MinSide} to {MaxSide} pixels.");
        if (edit?.Problem() is { } problem) throw new ImageRefusedException(ImageRefusal.BadEdit, problem);
        if (!ImageSetup.Ready(options)) throw new ImageRefusedException(ImageRefusal.Unavailable, "libvips did not load.", ImageSetup.Failure);
        return await GatedAsync(token => Render(path, side, edit?.IsNone == true ? null : edit, options, token), ct);
    }

    /// <summary>Runs one piece of libvips work in the process's one slot (a derivative at a time), cancelled after <see cref="Timeout"/>; a timeout is <see cref="ImageRefusal.TooSlow"/>.</summary>
    internal static async Task<byte[]> GatedAsync(Func<CancellationToken, byte[]> render, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        CancellationTokenSource limit;
        CancellationToken token;
        Task<byte[]> work;
        try
        {
            limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Timeout);
            token = limit.Token;
            work = Task.Run(() => render(token), CancellationToken.None);
        }
        catch { Gate.Release(); throw; }
        // the slot is freed when the work is really over, also after a timeout (libvips stops at its next step)
        _ = work.ContinueWith(t => { _ = t.Exception; limit.Dispose(); Gate.Release(); }, TaskScheduler.Default);
        try { return await work.WaitAsync(token); }       // the token, not the source: the work may have ended and disposed it already
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ImageRefusedException(ImageRefusal.TooSlow, "The picture took too long."); }
    }

    /// <summary>One derivative per side, in the order of <paramref name="sides"/> (for example 256 and 1600), of the same picture and edit; the first refusal stops the rest.</summary>
    public static async Task<IReadOnlyDictionary<int, byte[]>> WebpAsync(string path, IReadOnlyList<int> sides, ImageEdit? edit = null, ImageOptions? options = null, CancellationToken ct = default)
    {
        var all = new Dictionary<int, byte[]>(sides.Count);
        foreach (var side in sides) all[side] = await WebpAsync(path, side, edit, options, ct);
        return all;
    }

    private static byte[] Render(string path, int side, ImageEdit? edit, ImageOptions? options, CancellationToken ct)
    {
        try
        {
            int width, height, orientation = 1;
            string? loader;
            using (var head = Image.NewFromFile(path, access: Enums.Access.Sequential, failOn: Enums.FailOn.Error))
            {
                (width, height, loader) = (head.Width, head.Height, head.Get("vips-loader") as string);
                if (head.GetTypeOf("orientation") != 0 && head.Get("orientation") is int o && o is >= 1 and <= 8) orientation = o;
            }
            if (!ImageSetup.Allows(loader, options)) throw new ImageRefusedException(ImageRefusal.NotAllowed, "This kind of picture is not allowed.");
            if (!PictureLimits.Allows(width, height, loader)) throw new ImageRefusedException(ImageRefusal.TooLarge, "The picture is larger than the limit.");
            ct.ThrowIfCancellationRequested();
            if (edit is null)
            {
                using var thumb = Image.Thumbnail(path, side, side, Enums.Size.Down, failOn: Enums.FailOn.Error);      // shrinks while it loads and turns upright by the EXIF orientation
                return Save(thumb, ct);
            }
            return Edited(path, side, edit, loader!, orientation is >= 5 ? (height, width) : (width, height), ct);
        }
        catch (VipsException e) when (!ct.IsCancellationRequested) { throw new ImageRefusedException(ImageRefusal.Unreadable, "The picture could not be read.", e); }
    }

    private static byte[] Edited(string path, int side, ImageEdit edit, string loader, (int Width, int Height) upright, CancellationToken ct)
    {
        var crop = edit.Crop;
        if (crop is not null && (crop.Left >= upright.Width || crop.Top >= upright.Height || (long)crop.Left + crop.Width > upright.Width || (long)crop.Top + crop.Height > upright.Height))
            throw new ImageRefusedException(ImageRefusal.BadEdit, "The crop lies outside the picture.");
        // a JPEG is shrunk while it loads, as far as the result still has the size asked for (a phone photograph is never held whole)
        var shrink = 1;
        if (loader == "jpegload")
        {
            var longest = crop is null ? Math.Max(upright.Width, upright.Height) : Math.Max(crop.Width, crop.Height);
            while (shrink < 8 && longest / (shrink * 2) >= side) shrink *= 2;
        }
        using var source = shrink == 1 ? Image.NewFromFile(path, failOn: Enums.FailOn.Error) : Image.NewFromFile(path, failOn: Enums.FailOn.Error, kwargs: new VOption { { "shrink", shrink } });
        using var turned = source.Autorot();
        var current = turned;
        var made = new List<Image>(4);
        try
        {
            if (crop is not null)
            {
                double sx = (double)current.Width / upright.Width, sy = (double)current.Height / upright.Height;
                var left = Math.Min((int)Math.Floor(crop.Left * sx), current.Width - 1);
                var top = Math.Min((int)Math.Floor(crop.Top * sy), current.Height - 1);
                var width = Math.Clamp((int)Math.Round(crop.Width * sx), 1, current.Width - left);
                var height = Math.Clamp((int)Math.Round(crop.Height * sy), 1, current.Height - top);
                made.Add(current = current.ExtractArea(left, top, width, height));
            }
            if (edit.Mirror) made.Add(current = current.Flip(Enums.Direction.Horizontal));
            if (edit.Rotate != 0) made.Add(current = current.Rot(edit.Rotate switch { 90 => Enums.Angle.D90, 180 => Enums.Angle.D180, _ => Enums.Angle.D270 }));
            ct.ThrowIfCancellationRequested();
            using var thumb = current.ThumbnailImage(side, side, Enums.Size.Down, noRotate: true);
            return Save(thumb, ct);
        }
        finally { foreach (var image in made) image.Dispose(); }
    }

    private static byte[] Save(Image image, CancellationToken ct)
    {
        image.SetProgress(new Progress<int>(), ct);       // a cancelled token stops the evaluation
        return image.WebpsaveBuffer(q: Quality, keep: Enums.ForeignKeep.None);
    }
}
