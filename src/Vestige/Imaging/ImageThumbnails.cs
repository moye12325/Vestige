using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Library;

namespace Vestige.Imaging;

internal sealed record ImagePreview(BitmapSource? Image, int SourceWidth, int SourceHeight);

internal sealed class ImageThumbnails
{
    private const long CacheBudget = 64 * 1024 * 1024;
    internal const long MaxActualSizePixels = 72_000_000;
    private readonly SemaphoreSlim workers = new(3);
    private readonly SemaphoreSlim previewWorkers = new(2);
    private readonly Lock cacheLock = new();
    private readonly LinkedList<CacheEntry> recent = new();
    private readonly Dictionary<CacheKey, LinkedListNode<CacheEntry>> cache = new();
    private long cachedBytes;

    private readonly record struct CacheKey(PhotoFile File, int Width, int Height);
    private sealed record CacheEntry(CacheKey Key, BitmapSource Image, long Bytes);

    public async Task<BitmapSource?> LoadAsync(PhotoFile file, int width, int height, CancellationToken token, bool includeRaw = false)
    {
        token.ThrowIfCancellationRequested();
        if (!new ReviewMode(includeRaw).Supports(Path.GetExtension(file.FullPath))) return null;
        var key = new CacheKey(file, width, height);
        if (Find(key) is { } cached)
            return cached;

        await workers.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (Find(key) is { } found)
                return found;

            BitmapSource? image = RawFormats.Supports(Path.GetExtension(file.FullPath))
                ? (await RawImageDecoder.DecodeAsync(file, width, height, false, token).ConfigureAwait(false))?.Image
                : await Task.Run(() => Decode(key, false, token)?.Image, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (image is not null)
                Remember(key, image);
            return image;
        }
        finally
        {
            workers.Release();
        }
    }

    public async Task<ImagePreview?> LoadPreviewAsync(PhotoFile file, int width, int height, bool actualSize,
        CancellationToken token, bool includeRaw = false)
    {
        token.ThrowIfCancellationRequested();
        if (!new ReviewMode(includeRaw).Supports(Path.GetExtension(file.FullPath))) return null;
        if (RawFormats.Supports(Path.GetExtension(file.FullPath)))
            return await RawImageDecoder.DecodeAsync(file, width, height, actualSize, token).ConfigureAwait(false);
        await previewWorkers.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Decode(new CacheKey(file, width, height), actualSize, token), token)
                .ConfigureAwait(false);
        }
        finally
        {
            previewWorkers.Release();
        }
    }

    private BitmapSource? Find(CacheKey key)
    {
        lock (cacheLock)
        {
            if (!cache.TryGetValue(key, out var entry))
                return null;
            recent.Remove(entry);
            recent.AddFirst(entry);
            return entry.Value.Image;
        }
    }

    private void Remember(CacheKey key, BitmapSource image)
    {
        long bytes = (long)image.PixelWidth * image.PixelHeight * Math.Max(4, (image.Format.BitsPerPixel + 7) / 8);
        if (bytes > CacheBudget)
            return;

        lock (cacheLock)
        {
            if (cache.ContainsKey(key))
                return;
            while (cachedBytes + bytes > CacheBudget && recent.Last is { } oldest)
            {
                cachedBytes -= oldest.Value.Bytes;
                cache.Remove(oldest.Value.Key);
                recent.RemoveLast();
            }

            cache.Add(key, recent.AddFirst(new CacheEntry(key, image, bytes)));
            cachedBytes += bytes;
        }
    }

    private static ImagePreview? Decode(CacheKey key, bool actualSize, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Keep RAW and other unsupported files outside every review decoding path.
        if (!ImageFormats.Supports(Path.GetExtension(key.File.FullPath)))
            return null;

        try
        {
            using var stream = new FileStream(key.File.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand).Frames[0];
            int sourceWidth = frame.PixelWidth;
            int sourceHeight = frame.PixelHeight;
            int orientation = ReadOrientation(frame);
            bool swapDimensions = orientation is >= 5 and <= 8;
            int orientedWidth = swapDimensions ? sourceHeight : sourceWidth;
            int orientedHeight = swapDimensions ? sourceWidth : sourceHeight;
            if (actualSize && (long)sourceWidth * sourceHeight > MaxActualSizePixels)
                return new ImagePreview(null, orientedWidth, orientedHeight);
            int availableWidth = swapDimensions ? key.Height : key.Width;
            int availableHeight = swapDimensions ? key.Width : key.Height;
            double scale = Math.Min(1d, Math.Min((double)availableWidth / sourceWidth, (double)availableHeight / sourceHeight));

            token.ThrowIfCancellationRequested();
            stream.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (!actualSize && scale < 1)
                bitmap.DecodePixelWidth = Math.Max(1, (int)Math.Ceiling(sourceWidth * scale));
            bitmap.EndInit();
            bitmap.Freeze();

            var image = Orient(bitmap, orientation);
            return new ImagePreview(image, orientedWidth, orientedHeight);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    internal static BitmapSource Orient(BitmapSource bitmap, int orientation)
    {
        Matrix orientationMatrix = orientation switch
        {
            2 => new Matrix(-1, 0, 0, 1, 0, 0),
            3 => new Matrix(-1, 0, 0, -1, 0, 0),
            4 => new Matrix(1, 0, 0, -1, 0, 0),
            5 => new Matrix(0, 1, 1, 0, 0, 0),
            6 => new Matrix(0, 1, -1, 0, 0, 0),
            7 => new Matrix(0, -1, -1, 0, 0, 0),
            8 => new Matrix(0, -1, 1, 0, 0, 0),
            _ => Matrix.Identity
        };
        BitmapSource image = bitmap;
        if (!orientationMatrix.IsIdentity)
        {
            var oriented = new TransformedBitmap(bitmap, new MatrixTransform(orientationMatrix));
            oriented.Freeze();
            image = oriented;
        }
        return image;
    }

    internal static int ReadOrientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is not BitmapMetadata metadata)
                return 1;

            string? query = metadata.Format switch
            {
                "jpg" => "/app1/ifd/{ushort=274}",
                "tiff" => "/ifd/{ushort=274}",
                _ => null
            };
            return query is not null && metadata.GetQuery(query) is ushort orientation ? orientation : 1;
        }
        catch (Exception error) when (error is NotSupportedException or ArgumentException or
            System.Runtime.InteropServices.COMException)
        {
            return 1;
        }
    }
}
