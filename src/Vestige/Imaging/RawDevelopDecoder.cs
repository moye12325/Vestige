using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HurlbertVisionLab.LibRawWrapper.Native;
using Vestige.Library;

namespace Vestige.Imaging;

// Orientation describes the original EXIF transform. Image and the full dimensions are already upright.
internal sealed record RawDevelopFrame(BitmapSource Image, int SourceWidth, int SourceHeight, int Orientation)
{
    internal CaptureMetadata Capture { get; init; } = new();
}

// Explicit single-file selection. Keep this object through preview and export. No catalog lookup or cache.
internal sealed class RawDevelopDecoder
{
    private readonly KeptRawFiles.Source source;
    private readonly KeptRawFiles.FileId parent;
    private readonly byte[] digest;
    internal string SourceDigest => Convert.ToHexString(digest);

    private RawDevelopDecoder(KeptRawFiles.Source source, KeptRawFiles.FileId parent, byte[] digest) =>
        (this.source, this.parent, this.digest) = (source, parent, digest);

    public static Task<RawDevelopDecoder> SelectAsync(PhotoFile selected, CancellationToken token = default) =>
        Task.Run(async () =>
        {
            ArgumentNullException.ThrowIfNull(selected);
            string path = LocalRawPath(selected.FullPath);
            string root = Path.GetDirectoryName(path)!;
            using var pins = new KeptRawFiles();
            var parent = pins.PinDirectory(root);
            var source = KeptRawFiles.Snapshot(root, path);
            if (selected.Length != source.Photo.Length || selected.ModifiedTicks != source.Photo.ModifiedTicks)
                throw Changed();
            using var input = KeptRawFiles.OpenVerified(root, source);
            var digest = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (KeptRawFiles.Snapshot(root, path) != source) throw Changed();
            return new RawDevelopDecoder(source, parent, digest);
        }, token);

    // Keep the selected file and its parent pinned through the final move of the JPEG.
    internal async Task<TResult> WithFullFrameAsync<TResult>(Func<PhotoFile, RawDevelopFrame, TResult> use,
        CancellationToken token, Action<string>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        using var pins = new KeptRawFiles();
        string root = Path.GetDirectoryName(source.Photo.FullPath)!;
        if (pins.PinDirectory(root) != parent) throw Changed();
        using var input = KeptRawFiles.OpenVerified(root, source);
        var throttled = progress == null ? null : new RawProgressThrottle(() => progress(Ui.Text("正在显影 RAW")), TimeSpan.FromMilliseconds(100));
        progress?.Invoke(Ui.Text("正在解码 RAW"));
        var frame = await DecodeCoreAsync(0, 16, token,
            afterUnpack: () => throttled?.Report(force: true),
            onProgress: () => throttled?.Report()).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        progress?.Invoke(Ui.Text("正在渲染并保存"));
        return use(source.Photo, frame);
    }

    // maxEdge = 0 for full resolution. Both paths use rendered sRGB, 8 or 16 bits per channel.
    public Task<RawDevelopFrame> DecodeAsync(int maxEdge = 0, int bitsPerChannel = 8,
        CancellationToken token = default) => DecodeCoreAsync(maxEdge, bitsPerChannel, token);

    // Internal hooks let tests exercise cancellation deterministically on a small synthetic DNG.
    internal async Task<RawDevelopFrame> DecodeCoreAsync(int maxEdge, int bitsPerChannel, CancellationToken token,
        Action? afterUnpack = null, Action? onProgress = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxEdge);
        if (bitsPerChannel is not (8 or 16)) throw new ArgumentOutOfRangeException(nameof(bitsPerChannel));
        await RawImageDecoder.Worker.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(async () =>
            {
                string path = source.Photo.FullPath, root = Path.GetDirectoryName(path)!;
                using var pins = new KeptRawFiles();
                if (pins.PinDirectory(root) != parent) throw Changed();
                using var input = KeptRawFiles.OpenVerified(root, source);
                var actual = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
                if (!actual.AsSpan().SequenceEqual(digest)) throw Changed();
                input.Position = 0;
                token.ThrowIfCancellationRequested();
                var frame = DecodeNative(input, maxEdge, bitsPerChannel, token, afterUnpack, onProgress);
                if (KeptRawFiles.Snapshot(root, path) != source) throw Changed();
                token.ThrowIfCancellationRequested();
                return frame;
            }, token).ConfigureAwait(false);
        }
        finally { RawImageDecoder.Worker.Release(); }
    }

    private static IOException Changed() => new(Ui.Text("RAW 源文件已变化，请重新选择。"));

    private static string LocalRawPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = path.Replace('/', '\\');
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            !RawFormats.Supports(Path.GetExtension(path))) throw new ArgumentException(Ui.Text("请选择本地 RAW 文件。"), nameof(path));
        foreach (string part in path[3..].Split('\\'))
        {
            string stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                stem is "CON" or "CONIN$" or "CONOUT$" or "PRN" or "AUX" or "NUL" ||
                (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3])))
                throw new ArgumentException(Ui.Text("拒绝不安全的 RAW 路径。"), nameof(path));
        }
        if (new DriveInfo(path).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new ArgumentException(Ui.Text("请选择本地磁盘或读卡器上的 RAW 文件。"), nameof(path));
        return Path.GetFullPath(path);
    }

    // Delay mixed-mode assembly loading until a verified RAW has actually been requested.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static RawDevelopFrame DecodeNative(Stream input, int maxEdge, int bits, CancellationToken token,
        Action? afterUnpack, Action? onProgress)
    {
        using var raw = new LibRawProcessor();
        raw.ProgressChanged += (_, e) => e.Cancel = token.IsCancellationRequested;
        try
        {
            raw.RawParameters.MaxRawMemoryMB = 512;
            raw.Open(input);
            token.ThrowIfCancellationRequested();
            CheckSize(raw.Sizes.RawWidth, raw.Sizes.RawHeight);
            int width = raw.Sizes.Width, height = raw.Sizes.Height;
            CheckSize(width, height);
            if (raw.ImageParameters.RawCount != 1) throw new InvalidDataException(Ui.Text("需要单帧 RAW 文件。"));
            // LibRaw flip codes include mirror transforms even though the enum names only rotations.
            int orientation = (int)raw.Sizes.Flip switch
            {
                0 => 1, 1 => 2, 2 => 4, 3 => 3, 4 => 5, 5 => 8, 6 => 6, 7 => 7,
                _ => throw new InvalidDataException(Ui.Text("不支持的 RAW 方向。"))
            };
            if (orientation >= 5) (width, height) = (height, width);
            var options = raw.OutputParameters;
            options.UseCameraWhiteBalance = true;
            options.NoAutoBrightness = true;
            options.OutputColorspace = OutputColorspace.sRGB;
            options.OutputBitsPerPixel = bits;
            options.SetGammaTosRGB();
            options.HalfSize = maxEdge > 0 && maxEdge <= Math.Max(width, height) / 2;
            raw.Unpack();
            afterUnpack?.Invoke();
            if (onProgress != null) raw.ProgressChanged += (_, e) =>
            {
                onProgress();
                e.Cancel = token.IsCancellationRequested;
            };
            token.ThrowIfCancellationRequested();
            if (raw.ErrorCount != 0) throw new InvalidDataException(Ui.Text("RAW 数据不完整。"));
            // Wrapper 1.0.2.3 can ignore processing errors in GetProcessedBitmap alone.
#pragma warning disable CS0612
            raw.DcrawProcess();
            token.ThrowIfCancellationRequested();
            raw.GetMemoryImageFormat(out int w, out int h, out int channels, out int depth);
#pragma warning restore CS0612
            CheckSize(w, h);
            if (channels != 3 || depth != bits || raw.ErrorCount != 0)
                throw new InvalidDataException(Ui.Text("未能生成指定精度的 RGB 图像。"));
            var bitmap = raw.GetProcessedBitmap() ?? throw new InvalidDataException(Ui.Text("RAW 未生成图像。"));
            token.ThrowIfCancellationRequested();
            if (!options.HalfSize) (width, height) = (bitmap.PixelWidth, bitmap.PixelHeight);
            var format = bits == 8 ? PixelFormats.Rgb24 : PixelFormats.Rgb48;
            if (bitmap.Format != format || bitmap.PixelWidth != w || bitmap.PixelHeight != h)
                throw new InvalidDataException(Ui.Text("RAW 图像格式或尺寸异常。"));
            var other = raw.Other;
            var stamp = other.Timestamp;
            var capture = new CaptureMetadata(CaptureMetadata.Clean(raw.ImageParameters.Make),
                CaptureMetadata.Clean(raw.ImageParameters.Model), CaptureMetadata.Clean(raw.Lens.Lens),
                CaptureMetadata.Pack(Math.Round(other.FocalLength, 4)), CaptureMetadata.Pack(Math.Round(other.Aperture, 4)),
                CaptureMetadata.Pack(other.Shutter.TotalSeconds),
                float.IsFinite(other.IsoSpeed) && other.IsoSpeed > 0 ? (uint)Math.Min(uint.MaxValue, Math.Round(other.IsoSpeed)) : 0,
                // LibRaw uses Unix epoch zero when the file has no capture timestamp.
                stamp.Year > 1900 && stamp != DateTime.UnixEpoch ? stamp.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) : "");
            return new(Detach(bitmap, maxEdge, token), width, height, orientation) { Capture = capture };
        }
        catch (Exception ex) when (token.IsCancellationRequested && ex is not OperationCanceledException)
        {
            throw new OperationCanceledException(Ui.Text("已取消 RAW 解码。"), ex, token);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException(Ui.Text("RAW 无法解码。"), ex);
        }
    }

    private static void CheckSize(int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > ImageThumbnails.MaxActualSizePixels)
            throw new InvalidDataException(Ui.Text("RAW 图像尺寸无效或超过 7200 万像素。"));
    }

    private static BitmapSource Detach(BitmapSource bitmap, int maxEdge, CancellationToken token)
    {
        var format = bitmap.Format;
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        int longest = Math.Max(w, h);
        if (maxEdge > 0 && maxEdge < longest)
        {
            double scale = (double)maxEdge / longest;
            int targetW = Math.Max(1, (int)Math.Round(w * scale));
            int targetH = Math.Max(1, (int)Math.Round(h * scale));
            if (format == PixelFormats.Rgb48) return Reduce48(bitmap, targetW, targetH, token);
            bitmap = new TransformedBitmap(bitmap, new ScaleTransform((double)targetW / w, (double)targetH / h));
            if (bitmap.Format != format || bitmap.PixelWidth != targetW || bitmap.PixelHeight != targetH)
                throw new InvalidDataException(Ui.Text("缩放未保留 RAW 输出格式或尺寸。"));
        }
        // Block copies into a WPF-owned buffer avoid a second full-size managed pixel array.
        var copy = new WriteableBitmap(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, format, null);
        copy.Lock();
        try
        {
            int stride = copy.BackBufferStride;
            for (int row = 0; row < copy.PixelHeight; row += 128)
            {
                token.ThrowIfCancellationRequested();
                int rows = Math.Min(128, copy.PixelHeight - row);
                bitmap.CopyPixels(new Int32Rect(0, row, copy.PixelWidth, rows),
                    copy.BackBuffer + checked(row * stride), checked(rows * stride), stride);
            }
            copy.AddDirtyRect(new Int32Rect(0, 0, copy.PixelWidth, copy.PixelHeight));
        }
        finally { copy.Unlock(); }
        copy.Freeze();
        return copy;
    }

    // WPF TransformedBitmap converts Rgb48 to Pbgra32 on this path. Average RGB samples
    // by their exact overlap with each destination pixel, retaining the original 16-bit channels.
    private static BitmapSource Reduce48(BitmapSource input, int width, int height, CancellationToken token)
    {
        int w = input.PixelWidth, h = input.PixelHeight;
        var output = new WriteableBitmap(width, height, 96, 96, PixelFormats.Rgb48, null);
        ushort[] row = new ushort[w * 3], result = new ushort[width * 3];
        double[] sums = new double[width * 3];
        // Pixel boundaries in common integer units. Every output pixel covers exactly w*h units.
        double area = (double)w * h;
        for (int y = 0; y < height; y++)
        {
            Array.Clear(sums);
            long top = (long)y * h, bottom = top + h;
            for (int sy = (int)(top / height); (long)sy * height < bottom; sy++)
            {
                token.ThrowIfCancellationRequested();
                input.CopyPixels(new Int32Rect(0, sy, w, 1), row, w * 6, 0);
                long overlapY = Math.Min(bottom, (sy + 1L) * height) - Math.Max(top, (long)sy * height);
                for (int x = 0; x < width; x++)
                {
                    long left = (long)x * w, right = left + w;
                    for (int sx = (int)(left / width); (long)sx * width < right; sx++)
                    {
                        long overlapX = Math.Min(right, (sx + 1L) * width) - Math.Max(left, (long)sx * width);
                        double weight = overlapX * overlapY;
                        for (int c = 0; c < 3; c++) sums[3 * x + c] += row[3 * sx + c] * weight;
                    }
                }
            }
            for (int i = 0; i < result.Length; i++) result[i] = (ushort)Math.Round(sums[i] / area);
            output.WritePixels(new Int32Rect(0, y, width, 1), result, width * 6, 0);
        }
        output.Freeze();
        return output;
    }
}
