using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HurlbertVisionLab.LibRawWrapper.Native;
using Vestige.Library;

namespace Vestige.Imaging;

internal static class RawImageDecoder
{
    // RAW processing can allocate several copies of the sensor image. Share one slot across grid/preview/windows.
    internal static readonly SemaphoreSlim Worker = new(1, 1);
    private const long MaxPixels = 72_000_000;

    public static async Task<ImagePreview?> DecodeAsync(PhotoFile file, int width, int height, bool actualSize,
        CancellationToken token)
    {
        await Worker.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => TryDecode(file, width, height, actualSize, token), token).ConfigureAwait(false);
        }
        finally { Worker.Release(); }
    }

    private static ImagePreview? TryDecode(PhotoFile file, int width, int height, bool actualSize, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { return DecodeNative(file, width, height, actualSize, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException or
            TypeInitializationException or System.Runtime.InteropServices.SEHException or System.ComponentModel.Win32Exception)
        {
            Trace.WriteLine($"RAW preview unavailable: {error}");
            return null;
        }
    }

    // Keep mixed-mode assembly loading inside the guarded method; the default review path never loads it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ImagePreview? DecodeNative(PhotoFile file, int width, int height, bool actualSize, CancellationToken token)
    {
        using var raw = new LibRawProcessor();
        raw.ProgressChanged += (_, e) => e.Cancel = token.IsCancellationRequested;
        using var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        raw.RawParameters.MaxRawMemoryMB = 512;
        raw.Open(stream);
        token.ThrowIfCancellationRequested();
        int sourceWidth = raw.Sizes.Width, sourceHeight = raw.Sizes.Height;
        if (sourceWidth <= 0 || sourceHeight <= 0 || (long)raw.Sizes.RawWidth * raw.Sizes.RawHeight > MaxPixels)
            return new ImagePreview(null, sourceWidth, sourceHeight);
        raw.OutputParameters.UseCameraWhiteBalance = true;
        raw.OutputParameters.OutputColorspace = OutputColorspace.sRGB;
        raw.OutputParameters.OutputBitsPerPixel = 8;
        raw.OutputParameters.SetGammaTosRGB();
        // Half-size demosaic reduces preview work, while 100% always processes full resolution.
        raw.OutputParameters.HalfSize = !actualSize && sourceWidth >= width * 2 && sourceHeight >= height * 2;
        raw.Unpack();
        token.ThrowIfCancellationRequested();
        // Wrapper 1.0.2.3 GetProcessedBitmap ignores dcraw_process errors. Call the checked legacy entry first.
#pragma warning disable CS0612
        raw.DcrawProcess();
#pragma warning restore CS0612
        token.ThrowIfCancellationRequested();
        BitmapSource? bitmap = raw.GetProcessedBitmap();
        token.ThrowIfCancellationRequested();
        if (bitmap is null) return null;
        // LibRaw applies camera orientation while processing.
        if (actualSize) { sourceWidth = bitmap.PixelWidth; sourceHeight = bitmap.PixelHeight; }
        else if (raw.Sizes.Flip is Flip.Rotate90Clockwise or Flip.Rotate90CounterClockwise)
            (sourceWidth, sourceHeight) = (sourceHeight, sourceWidth);
        double scale = actualSize ? 1 : Math.Min(1, Math.Min((double)Math.Max(1, width) / bitmap.PixelWidth,
            (double)Math.Max(1, height) / bitmap.PixelHeight));
        if (scale < 1) bitmap = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
        // Copy pixels to detach from the native processor before disposing it.
        int stride = checked((bitmap.PixelWidth * bitmap.Format.BitsPerPixel + 7) / 8);
        byte[] pixels = new byte[checked(stride * bitmap.PixelHeight)];
        bitmap.CopyPixels(pixels, stride, 0);
        var result = BitmapSource.Create(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, bitmap.Format, bitmap.Palette, pixels, stride);
        result.Freeze();
        token.ThrowIfCancellationRequested();
        return new ImagePreview(result, sourceWidth, sourceHeight);
    }
}
