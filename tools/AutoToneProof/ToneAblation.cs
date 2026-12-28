using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Proof;

internal sealed record ToneAblation(int Orientation, AutoParameters Auto, ToneScale Preview, ToneScale Full)
{
    private const int PreviewEdge = 1600;

    internal static async Task<ToneAblation> InspectAsync(string path, CancellationToken token = default)
    {
        var info = new FileInfo(path);
        var file = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
        var decoder = await RawDevelopDecoder.SelectAsync(file, token);
        var preview = await decoder.DecodeAsync(PreviewEdge, 16, token);
        var full = await decoder.DecodeAsync(0, 16, token);
        return Compare(preview, full, token);
    }

    internal static ToneAblation Compare(RawDevelopFrame preview, RawDevelopFrame full, CancellationToken token = default)
    {
        // Same upright frame contract as --raw-reset, without its additional render and area comparison.
        if (preview.Orientation != full.Orientation || full.Orientation is < 1 or > 8)
            throw new InvalidDataException(RawResetComparison.OrientationMismatch);
        int w = full.Image.PixelWidth, h = full.Image.PixelHeight;
        double scale = Math.Min(1, (double)PreviewEdge / Math.Max(w, h));
        if (preview.SourceWidth != w || preview.SourceHeight != h || full.SourceWidth != w || full.SourceHeight != h ||
            preview.Image.PixelWidth != Math.Max(1, (int)Math.Round(w * scale)) ||
            preview.Image.PixelHeight != Math.Max(1, (int)Math.Round(h * scale)))
            throw new InvalidDataException(RawResetComparison.CanvasMismatch);
        if (preview.Image.Format != PixelFormats.Rgb48 || full.Image.Format != PixelFormats.Rgb48)
            throw new InvalidDataException("Expected 16-bit RAW frames.");

        var reset = DevelopRenderer.Render(preview.Image, new(), token);
        var c = DevelopHistogram.Measure(reset, token).AutoAdjust(new());
        var small = ToneScale.Measure(reset, c, edit => DevelopRenderer.Render(preview.Image, edit, token), token);
        var large = ToneScale.Measure(DevelopRenderer.Render(full.Image, new(), token), c,
            edit => DevelopRenderer.Render(full.Image, edit, token), token);
        return new(full.Orientation, AutoParameters.From(c), small, large);
    }
}

internal sealed record ToneMetrics(int NewRed, int NewGreen, int NewBlue, int MedianY,
    int LostPairs, int RecoveredFromC, int NewlyLostFromC);

internal sealed record ToneScale(int Width, int Height, int ResetMedianY, int HighlightPairs,
    ToneMetrics C, ToneMetrics WithoutWhites, ToneMetrics WithoutContrast)
{
    // Two bytes per pixel: reset luma, reset clipping and C losses on the two incoming edges.
    private const byte Red = 1, Green = 2, Blue = 4, Left = 8, Above = 16;
    private struct Reference
    {
        public byte Y;
        public byte Flags;
    }

    internal static ToneScale Measure(BitmapSource reset, DevelopSettings c, Func<DevelopSettings, BitmapSource> render,
        CancellationToken token = default)
    {
        int w = reset.PixelWidth, h = reset.PixelHeight;
        var pixels = new Reference[checked(w * h)];
        byte[] row = new byte[w * 3], previous = new byte[w];
        int pairs = 0;
        int resetMedian = Scan(reset, baseline: true).MedianY;
        var complete = Scan(render(c), isC: true);
        var noWhites = Scan(render(c with { Whites = 0 }));
        var noContrast = Scan(render(c with { Contrast = 0 }));
        return new(w, h, resetMedian, pairs, complete, noWhites, noContrast);

        ToneMetrics Scan(BitmapSource image, bool baseline = false, bool isC = false)
        {
            if (image.PixelWidth != w || image.PixelHeight != h || image.Format != PixelFormats.Bgr24)
                throw new InvalidDataException(RawResetComparison.CanvasMismatch);
            int red = 0, green = 0, blue = 0, lost = 0, recovered = 0, added = 0;
            int[] bins = new int[256];
            for (int y = 0; y < h; y++)
            {
                token.ThrowIfCancellationRequested();
                image.CopyPixels(new Int32Rect(0, y, w, 1), row, row.Length, 0);
                for (int x = 0, i = y * w; x < w; x++, i++)
                {
                    byte b = row[3 * x], g = row[3 * x + 1], r = row[3 * x + 2];
                    byte value = (byte)Math.Round(.2126 * r + .7152 * g + .0722 * b);
                    bins[value]++;
                    ref var pixel = ref pixels[i];
                    if (baseline)
                    {
                        pixel.Y = value;
                        if (r >= 254) pixel.Flags |= Red;
                        if (g >= 254) pixel.Flags |= Green;
                        if (b >= 254) pixel.Flags |= Blue;
                        continue;
                    }
                    if (r >= 254 && (pixel.Flags & Red) == 0) red++;
                    if (g >= 254 && (pixel.Flags & Green) == 0) green++;
                    if (b >= 254 && (pixel.Flags & Blue) == 0) blue++;
                    // Visit each right/down pair once, at its second endpoint.
                    if (pixel.Y >= 200)
                    {
                        if (x > 0) Pair(ref pixel, pixels[i - 1].Y, value, previous[x - 1], Left);
                        if (y > 0) Pair(ref pixel, pixels[i - w].Y, value, previous[x], Above);
                    }
                    previous[x] = value;
                }
            }
            int rank = (pixels.Length + 1) / 2, median = 0;
            while ((rank -= bins[median]) > 0) median++;
            return new(red, green, blue, median, lost, recovered, added);

            void Pair(ref Reference pixel, byte neighbor, byte value, byte other, byte edge)
            {
                int gap = Math.Abs(pixel.Y - neighbor);
                if (neighbor < 200 || gap < 4) return;
                bool missing = 2 * Math.Abs(value - other) < gap;
                if (missing) lost++;
                if (isC)
                {
                    pairs++;
                    if (missing) pixel.Flags |= edge;
                }
                else if ((pixel.Flags & edge) != 0)
                {
                    if (!missing) recovered++;
                }
                else if (missing) added++;
            }
        }
    }
}
