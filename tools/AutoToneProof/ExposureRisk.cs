using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Proof;

// These are spatial diagnostics, not labels for sky, lamps, noise or lost detail.
// Adjacent samples are horizontal; a channel at the ceiling need not flatten luma.
internal sealed record ClipDetail(NewClipping Clipping, int NewPositions, int UpperHalf, int MultipleChannels,
    int StrongPairs, int FlattenedPairs, double MeanLumaChange)
{
    internal static ClipDetail Measure(BitmapSource reset, BitmapSource rendered, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        int width = reset.PixelWidth, height = reset.PixelHeight;
        if (width != rendered.PixelWidth || height != rendered.PixelHeight)
            throw new ArgumentException("Compare aligned images of the same size.", nameof(rendered));
        var before = AutoComparison.Bgr(reset);
        var after = AutoComparison.Bgr(rendered);
        int stride = checked(width * 3), band = Math.Min(128, height);
        byte[] a = new byte[checked(stride * band)], b = new byte[a.Length];
        int red = 0, green = 0, blue = 0, positions = 0, upper = 0, multiple = 0, strong = 0, flattened = 0;
        long change = 0;
        for (int y = 0; y < height; y += band)
        {
            token.ThrowIfCancellationRequested();
            var area = new Int32Rect(0, y, width, Math.Min(height - y, band));
            before.CopyPixels(area, a, stride, 0);
            after.CopyPixels(area, b, stride, 0);
            for (int row = 0; row < area.Height; row++)
            {
                int last = 0, end = (row + 1) * stride;
                for (int i = row * stride; i < end; i += 3)
                {
                    int mask = NewMask(a, b, i);
                    if ((mask & 1) != 0) blue++;
                    if ((mask & 2) != 0) green++;
                    if ((mask & 4) != 0) red++;
                    int orig = Luma(a, i), adjusted = Luma(b, i);
                    change += adjusted - orig;
                    if (mask != 0)
                    {
                        positions++;
                        if (y + row < height / 2) upper++;
                        if ((mask & (mask - 1)) != 0) multiple++;
                        if ((mask & last) != 0 && Math.Abs(orig - Luma(a, i - 3)) >= 80000)
                        {
                            strong++;
                            if (Math.Abs(adjusted - Luma(b, i - 3)) <= 20000) flattened++;
                        }
                    }
                    last = mask;
                }
            }
        }
        int pixels = checked(width * height);
        return new(new(red, green, blue, pixels), positions, upper, multiple, strong, flattened,
            change / (10000d * pixels));
    }

    internal static int Luma(byte[] data, int i) => 722 * data[i] + 7152 * data[i + 1] + 2126 * data[i + 2];

    internal static int NewMask(byte[] reset, byte[] trial, int i) =>
        (reset[i] < 254 && trial[i] >= 254 ? 1 : 0) |
        (reset[i + 1] < 254 && trial[i + 1] >= 254 ? 2 : 0) |
        (reset[i + 2] < 254 && trial[i + 2] >= 254 ? 4 : 0);
}

internal sealed record RiskTrial(int Exposure, ClipDetail Detail);

// JPEG-only D3 experiment. D2 is fixed before testing either refinement. The
// full-resolution reference is diagnostic and must never be applied on export.
internal sealed record ExposureRisk(string Digest, bool Triggered, RiskTrial D2, RiskTrial Larger,
    RiskTrial Point, RiskTrial Full, double? LargerMs, double? PointMs, double FullMs)
{
    internal static bool ShouldCheck(int exposure, NewClipping clips) => exposure > 0 &&
        400L * Math.Max(clips.Red, Math.Max(clips.Green, clips.Blue)) >= clips.Pixels;

    internal static async Task<ExposureRisk> InspectAsync(string path, CancellationToken token = default)
    {
        if (!RawFileAssociations.IsJpeg(Path.GetExtension(path))) throw new InvalidDataException("JPEG required.");
        var source = await ProofSource.OpenAsync(path, token);
        var preview = await source.LoadAsync(1600, token);
        var current = DevelopHistogram.Measure(preview.Reset, token).AutoAdjust(new());
        var d2 = AutoComparison.GuardExposure(preview.Input, preview.Reset, current, token);
        var estimate = NewClipping.Between(preview.Reset, DevelopRenderer.Render(preview.Input, d2, token), token);
        bool triggered = ShouldCheck(d2.Exposure, estimate);
        var larger = d2;
        var point = d2;
        double? largerMs = null, pointMs = null;
        var clock = new Stopwatch();
        if (triggered)
        {
            clock.Start();
            var frame = await source.LoadAsync(2560, token);
            larger = Refine(frame);
            largerMs = clock.Elapsed.TotalMilliseconds;
        }
        clock.Restart();
        var full = await source.LoadAsync(0, token);
        double loadMs = clock.Elapsed.TotalMilliseconds;
        if (triggered)
        {
            var sample = PointSampler.Take(full.Input, 4, token);
            point = Refine(ProofFrame.From(sample, token));
            pointMs = clock.Elapsed.TotalMilliseconds;
        }
        clock.Restart();
        var reference = Refine(full);
        double fullMs = loadMs + clock.Elapsed.TotalMilliseconds;
        var cache = new Dictionary<int, RiskTrial>();
        var result = new ExposureRisk(source.Digest, triggered, Trial(d2), Trial(larger), Trial(point), Trial(reference),
            largerMs, pointMs, fullMs);
        await source.VerifyAsync(token);
        return result;

        DevelopSettings Refine(ProofFrame frame) => AutoComparison.GuardExposure(frame.Input, frame.Reset, d2, token);

        RiskTrial Trial(DevelopSettings settings)
        {
            // Only exposure varies, so render each distinct exposure once.
            if (cache.TryGetValue(settings.Exposure, out var trial)) return trial;
            var rendered = DevelopRenderer.Render(full.Input, settings, token);
            return cache[settings.Exposure] = new(settings.Exposure, ClipDetail.Measure(full.Reset, rendered, token));
        }
    }
}
