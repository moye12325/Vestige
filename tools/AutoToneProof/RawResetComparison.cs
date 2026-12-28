using System.Windows;
using System.Windows.Media;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Proof;

internal sealed record ResetError(double Bias, double Mae, double P99Abs, double MaxAbs);

internal sealed record RawResetComparison(int Orientation, int PreviewWidth, int PreviewHeight,
    int FullWidth, int FullHeight, ResetError Luma, ResetError Red, ResetError Green, ResetError Blue)
{
    private const int PreviewEdge = 1600;
    internal const string OrientationMismatch = "RAW orientation mismatch.";
    internal const string CanvasMismatch = "RAW canvas mismatch.";

    internal static async Task<RawResetComparison> InspectAsync(string path, CancellationToken token = default)
    {
        var info = new FileInfo(path);
        var file = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
        var decoder = await RawDevelopDecoder.SelectAsync(file, token);
        var preview = await decoder.DecodeAsync(PreviewEdge, 16, token);
        var full = await decoder.DecodeAsync(0, 16, token);
        return Compare(preview, full, token: token);
    }

    internal static RawResetComparison Compare(RawDevelopFrame preview, RawDevelopFrame full,
        int maxEdge = PreviewEdge, CancellationToken token = default)
    {
        // Both frames and their source dimensions are already upright. Never rotate again.
        int w = full.SourceWidth, h = full.SourceHeight;
        int pw = preview.Image.PixelWidth, ph = preview.Image.PixelHeight;
        if (preview.Orientation != full.Orientation || full.Orientation is < 1 or > 8)
            throw new InvalidDataException(OrientationMismatch);
        if (preview.SourceWidth != w || preview.SourceHeight != h || full.Image.PixelWidth != w ||
            full.Image.PixelHeight != h)
            throw new InvalidDataException(CanvasMismatch);
        // Match RawDevelopDecoder.Detach: no enlargement, nearest integer, minimum one pixel.
        double scale = Math.Min(1, (double)maxEdge / Math.Max(w, h));
        if (pw != Math.Max(1, (int)Math.Round(w * scale)) || ph != Math.Max(1, (int)Math.Round(h * scale)))
            throw new InvalidDataException(CanvasMismatch);
        if (preview.Image.Format != PixelFormats.Rgb48 || full.Image.Format != PixelFormats.Rgb48)
            throw new InvalidDataException("Expected 16-bit RAW frames.");

        var small = DevelopRenderer.Render(preview.Image, new(), token);
        var large = DevelopRenderer.Render(full.Image, new(), token);
        var luma = new Errors();
        var red = new Errors();
        var green = new Errors();
        var blue = new Errors();
        byte[] row = new byte[w * 3], proof = new byte[pw * 3];
        long[] sums = new long[proof.Length];
        // In common integer coordinates a preview cell is w*h, a full pixel pw*ph.
        // Accumulate Bgr24 by overlap and keep fractional code values until after subtraction.
        double area = (double)w * h;
        for (int y = 0; y < ph; y++)
        {
            Array.Clear(sums);
            long top = (long)y * h, bottom = top + h;
            for (int sy = (int)(top / ph); (long)sy * ph < bottom; sy++)
            {
                token.ThrowIfCancellationRequested();
                large.CopyPixels(new Int32Rect(0, sy, w, 1), row, row.Length, 0);
                long dy = Math.Min(bottom, (sy + 1L) * ph) - Math.Max(top, (long)sy * ph);
                for (int x = 0; x < pw; x++)
                {
                    long left = (long)x * w, right = left + w;
                    for (int sx = (int)(left / pw); (long)sx * pw < right; sx++)
                    {
                        long dx = Math.Min(right, (sx + 1L) * pw) - Math.Max(left, (long)sx * pw);
                        long weight = dx * dy;
                        for (int c = 0; c < 3; c++) sums[x * 3 + c] += row[sx * 3 + c] * weight;
                    }
                }
            }
            small.CopyPixels(new Int32Rect(0, y, pw, 1), proof, proof.Length, 0);
            for (int i = 0; i < proof.Length; i += 3)
            {
                double b = proof[i] - sums[i] / area;
                double g = proof[i + 1] - sums[i + 1] / area;
                double r = proof[i + 2] - sums[i + 2] / area;
                blue.Add(b);
                green.Add(g);
                red.Add(r);
                luma.Add(.2126 * r + .7152 * g + .0722 * b);
            }
        }
        return new(full.Orientation, pw, ph, w, h, luma.Result(), red.Result(), green.Result(), blue.Result());
    }

    private sealed class Errors
    {
        // Only the percentile is binned (0.01 display codes); no per-pixel error map.
        private readonly int[] bins = new int[25501];
        private int count;
        private double sum, absolute, max;

        internal void Add(double delta)
        {
            count++;
            sum += delta;
            double error = Math.Abs(delta);
            absolute += error;
            max = Math.Max(max, error);
            bins[(int)Math.Round(error * 100)]++;
        }

        internal ResetError Result()
        {
            int rank = count - count / 100, bin = 0;
            while (rank > bins[bin]) rank -= bins[bin++];
            return new(sum / count, absolute / count, bin / 100d, max);
        }
    }
}
