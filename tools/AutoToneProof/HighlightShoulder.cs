using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;
using LinearRgb = (float R, float G, float B);

namespace Vestige.Proof;

internal static class HighlightShoulder
{
    internal static (float R, float G, float B) Compress((float R, float G, float B) pixel)
    {
        const float start = .72f, range = 1 - start;
        var (r, g, b) = pixel;
        float peak = Math.Max(r, Math.Max(g, b));
        if (peak <= start) return pixel;
        float x = (peak - start) / range;
        float scale = (start + range * x / MathF.Sqrt(1 + x * x)) / peak;
        return (r * scale, g * scale, b * scale);
    }

    // D5 synthetic proof only. Render and the audit still use the frozen D4 curve.
    internal static Func<LinearRgb, LinearRgb> WhitePointCurve(DevelopSettings edit)
    {
        const float start = .72f;
        var adjust = DevelopRenderer.PrepareGlobalProof(edit);
        var (wr, wg, wb) = adjust(byte.MaxValue, byte.MaxValue, byte.MaxValue);
        double white = Math.Max(wr, Math.Max(wg, wb));
        // Unit slope at the join, mapping adjusted white to display white without a clamp.
        double k = white > 1 ? 1 / (1d - start) - 1 / (white - start) : 0;
        return pixel =>
        {
            var (r, g, b) = pixel;
            double peak = Math.Max(r, Math.Max(g, b));
            if (peak <= start || k == 0) return pixel;
            double d = peak - start;
            double scale = (start + d / (1 + k * d)) / peak;
            return ((float)(r * scale), (float)(g * scale), (float)(b * scale));
        };
    }

    internal static BitmapSource Render(BitmapSource input, DevelopSettings edit, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (input.Format != PixelFormats.Bgr24 && input.Format != PixelFormats.Bgr32)
            throw new ArgumentException("Expected an 8-bit BGR proof.", nameof(input));
        var adjust = DevelopRenderer.PrepareGlobalProof(edit);
        int width = input.PixelWidth, height = input.PixelHeight, stride = checked(width * 3);
        var pixels = new byte[checked(stride * height)];
        AutoComparison.Bgr(input).CopyPixels(pixels, stride, 0);
        Parallel.For(0, height, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 8 }, y =>
        {
            int offset = y * stride;
            for (int column = 0, i = offset; column < width; column++, i += 3)
            {
                if ((column & 63) == 0) token.ThrowIfCancellationRequested();
                var (r, g, b) = Compress(adjust(pixels[i + 2], pixels[i + 1], pixels[i]));
                pixels[i] = DevelopRenderer.Channel(b);
                pixels[i + 1] = DevelopRenderer.Channel(g);
                pixels[i + 2] = DevelopRenderer.Channel(r);
            }
        });
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, stride);
        result.Freeze();
        return result;
    }
}

internal sealed record RegionDrop(int Pixels, double? Point, double? Shoulder);

// Evaluate all three renderings on the SAME positions selected by reset and D2.
internal sealed record ShoulderImpact(int StrongPairs, int D2Flat, int PointFlat, int ShoulderFlat,
    RegionDrop Dark, RegionDrop Middle, RegionDrop Bright)
{
    internal static ShoulderImpact Measure(BitmapSource reset, BitmapSource d2, BitmapSource point,
        BitmapSource shoulder, CancellationToken token = default, ShoulderAudit? audit = null)
    {
        token.ThrowIfCancellationRequested();
        int width = reset.PixelWidth, height = reset.PixelHeight;
        BitmapSource[] images = [reset, d2, point, shoulder];
        if (images.Any(b => b.PixelWidth != width || b.PixelHeight != height))
            throw new ArgumentException("Compare aligned images of the same size.");
        images = Array.ConvertAll(images, AutoComparison.Bgr);
        int stride = checked(width * 3), band = Math.Min(128, height);
        byte[][] buffers = Array.ConvertAll(images, _ => new byte[checked(stride * band)]);
        var a = buffers[0]; var b = buffers[1]; var c = buffers[2]; var d = buffers[3];
        int strong = 0, d2Flat = 0, pointFlat = 0, shoulderFlat = 0;
        int[] counts = new int[3];
        long[] pointDrop = new long[3], shoulderDrop = new long[3];
        for (int y = 0; y < height; y += band)
        {
            token.ThrowIfCancellationRequested();
            var area = new Int32Rect(0, y, width, Math.Min(height - y, band));
            for (int j = 0; j < images.Length; j++) images[j].CopyPixels(area, buffers[j], stride, 0);
            for (int row = 0; row < area.Height; row++)
            {
                int lastMask = 0, lastA = 0, lastB = 0, lastC = 0, lastD = 0;
                for (int i = row * stride; i < (row + 1) * stride; i += 3)
                {
                    audit?.AddPixel(a, b, d, i);
                    int mask = ClipDetail.NewMask(a, b, i);
                    int la = ClipDetail.Luma(a, i), lb = ClipDetail.Luma(b, i);
                    int lc = ClipDetail.Luma(c, i), ld = ClipDetail.Luma(d, i);
                    if ((mask & lastMask) != 0 && Math.Abs(la - lastA) >= 80000)
                    {
                        strong++;
                        audit?.AddPair(a, i, mask & lastMask, la + lastA,
                            Math.Abs(lc - lastC) <= 20000, Math.Abs(ld - lastD) <= 20000);
                        if (Math.Abs(lb - lastB) <= 20000) d2Flat++;
                        if (Math.Abs(lc - lastC) <= 20000) pointFlat++;
                        if (Math.Abs(ld - lastD) <= 20000) shoulderFlat++;
                    }
                    if (b[i] < 254 && b[i + 1] < 254 && b[i + 2] < 254)
                    {
                        int region = lb < 640000 ? 0 : lb < 1920000 ? 1 : 2;
                        counts[region]++;
                        pointDrop[region] += lb - lc;
                        shoulderDrop[region] += lb - ld;
                    }
                    (lastMask, lastA, lastB, lastC, lastD) = (mask, la, lb, lc, ld);
                }
            }
        }
        return new(strong, d2Flat, pointFlat, shoulderFlat, Region(0), Region(1), Region(2));

        RegionDrop Region(int i) => counts[i] == 0 ? new(0, null, null)
            : new(counts[i], pointDrop[i] / (10000d * counts[i]), shoulderDrop[i] / (10000d * counts[i]));
    }
}

internal sealed record ShoulderReport(string Digest, bool Triggered, RiskTrial D2, RiskTrial Point,
    ClipDetail Shoulder, ShoulderImpact Impact, double? ShoulderMs, ShoulderAudit? Audit)
{
    internal static async Task<ShoulderReport> InspectAsync(string path, CancellationToken token = default)
    {
        if (!RawFileAssociations.IsJpeg(Path.GetExtension(path))) throw new InvalidDataException("JPEG required.");
        var source = await ProofSource.OpenAsync(path, token);
        var preview = await source.LoadAsync(1600, token);
        var current = DevelopHistogram.Measure(preview.Reset, token).AutoAdjust(new());
        var d2 = AutoComparison.GuardExposure(preview.Input, preview.Reset, current, token);
        var clips = NewClipping.Between(preview.Reset, DevelopRenderer.Render(preview.Input, d2, token), token);
        bool triggered = ExposureRisk.ShouldCheck(d2.Exposure, clips);
        var full = await source.LoadAsync(0, token);
        var point = d2;
        if (triggered)
        {
            var sample = ProofFrame.From(PointSampler.Take(full.Input, 4, token), token);
            point = AutoComparison.GuardExposure(sample.Input, sample.Reset, d2, token);
        }
        var baseline = DevelopRenderer.Render(full.Input, d2, token);
        var d2Detail = ClipDetail.Measure(full.Reset, baseline, token);
        var pointDetail = d2Detail;
        var shoulder = d2Detail;
        var pointRender = baseline;
        var shoulderRender = baseline;
        double? shoulderMs = null;
        if (point.Exposure < d2.Exposure)
        {
            pointRender = DevelopRenderer.Render(full.Input, point, token);
            pointDetail = ClipDetail.Measure(full.Reset, pointRender, token);
            var clock = Stopwatch.StartNew();
            shoulderRender = HighlightShoulder.Render(AutoComparison.Bgr(full.Input), d2, token);
            shoulderMs = clock.Elapsed.TotalMilliseconds;
            shoulder = ClipDetail.Measure(full.Reset, shoulderRender, token);
        }
        var audit = shoulderMs.HasValue ? new ShoulderAudit(d2, point) : null;
        var impact = ShoulderImpact.Measure(full.Reset, baseline, pointRender, shoulderRender, token, audit);
        await source.VerifyAsync(token);
        return new(source.Digest, triggered, new(d2.Exposure, d2Detail), new(point.Exposure, pointDetail),
            shoulder, impact, shoulderMs, audit);
    }
}
