using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Proof;

// New clips are per position AND per channel. Original clipped pixels neither
// consume nor offset the budget. Always count against a reset 8-bit proof.
internal readonly record struct NewClipping(int Red, int Green, int Blue, int Pixels)
{
    public bool OverBudget => Math.Max(Red, Math.Max(Green, Blue)) > Pixels / 200;

    internal static NewClipping Between(BitmapSource proof, BitmapSource trial, CancellationToken token = default)
    {
        int width = proof.PixelWidth, height = proof.PixelHeight;
        if (trial.PixelWidth != width || trial.PixelHeight != height)
            throw new ArgumentException("Compare aligned images of the same size.", nameof(trial));
        int stride = checked(width * 3);
        // Keep scratch memory bounded for 33 MP files. In particular, JPEG previews
        // can be Bgr32 and must not be interpreted with a 24-bit stride.
        var before = AutoComparison.Bgr(proof);
        var after = AutoComparison.Bgr(trial);
        int rows = Math.Min(height, 128);
        byte[] a = new byte[checked(stride * rows)], b = new byte[a.Length];
        int red = 0, green = 0, blue = 0;
        for (int y = 0; y < height; y += rows)
        {
            token.ThrowIfCancellationRequested();
            var area = new Int32Rect(0, y, width, Math.Min(height - y, rows));
            before.CopyPixels(area, a, stride, 0);
            after.CopyPixels(area, b, stride, 0);
            int length = area.Height * stride;
            for (int i = 0; i < length; i += 3)
            {
                if (b[i] >= 254 && a[i] < 254) blue++;
                if (b[i + 1] >= 254 && a[i + 1] < 254) green++;
                if (b[i + 2] >= 254 && a[i + 2] < 254) red++;
            }
        }
        return new(red, green, blue, checked(width * height));
    }
}

internal sealed record ProofFrame(BitmapSource Input, BitmapSource Reset)
{
    internal static ProofFrame From(BitmapSource input, CancellationToken token) => new(input,
        input.Format == PixelFormats.Rgb48 ? DevelopRenderer.Render(input, new(), token) : input);
}

internal sealed class ProofSource
{
    private readonly PhotoFile file;
    private readonly RawDevelopDecoder? decoder;
    internal bool Raw => decoder != null;
    internal string Digest { get; private set; }

    private ProofSource(PhotoFile file, RawDevelopDecoder? decoder)
    {
        this.file = file;
        this.decoder = decoder;
        Digest = decoder?.SourceDigest ?? "";
    }

    internal static async Task<ProofSource> OpenAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info = new FileInfo(path);
        var file = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
        if (RawFormats.Supports(info.Extension)) return new(file, await RawDevelopDecoder.SelectAsync(file, token));
        if (!FramePhoto.Supports(path)) throw new InvalidDataException("Unsupported input format.");
        return new(file, null);
    }

    internal async Task<ProofFrame> LoadAsync(int edge, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        BitmapSource input;
        if (decoder != null) input = (await decoder.DecodeAsync(edge, 16, token)).Image;
        else
        {
            using var stream = File.OpenRead(file.FullPath);
            var photo = FramePhoto.Load(file, stream, edge, Digest.Length == 0 ? null : Digest);
            Digest = photo.SourceDigest ?? throw new InvalidOperationException("Load the preview first.");
            input = photo.Image;
        }
        return ProofFrame.From(input, token);
    }

    internal async Task VerifyAsync(CancellationToken token)
    {
        using var stream = File.OpenRead(file.FullPath);
        if (Convert.ToHexString(await SHA256.HashDataAsync(stream, token)) != Digest)
            throw new IOException("Source changed during comparison.");
    }
}

// Serialize only the eight parameters Auto touches, never a filename or metadata.
internal sealed record AutoParameters(int Exposure, int Contrast, int Highlights, int Shadows, int Whites,
    int Blacks, int Vibrance, int Saturation)
{
    internal static AutoParameters From(DevelopSettings edit) => new(edit.Exposure, edit.Contrast, edit.Highlights,
        edit.Shadows, edit.Whites, edit.Blacks, edit.Vibrance, edit.Saturation);
}

internal sealed record ScaleResult(int Width, int Height, string InputFormat, NewClipping Current, NewClipping Guarded,
    double LoadMs, double CompareMs);

internal sealed record AutoMeasurement(bool Raw, string Digest, AutoParameters Current, int GuardExposure,
    ScaleResult Preview, ScaleResult Full, double GuardMs, long ProcessPeakBytes)
{
    public IReadOnlyDictionary<string, ScaleResult>? Scales { get; init; }

    internal static async Task<AutoMeasurement> MeasureAsync(string path, CancellationToken token = default,
        bool includeScales = false)
    {
        var clock = Stopwatch.StartNew();
        var source = await ProofSource.OpenAsync(path, token);
        var preview = await source.LoadAsync(1600, token);
        double previewMs = clock.Elapsed.TotalMilliseconds;
        var current = DevelopHistogram.Measure(preview.Reset, token).AutoAdjust(new());
        clock.Restart();
        var guarded = AutoComparison.GuardExposure(preview.Input, preview.Reset, current, token);
        double guardMs = clock.Elapsed.TotalMilliseconds;
        var small = Measure(preview, previewMs);
        Dictionary<string, ScaleResult>? scales = includeScales ? new() : null;
        if (scales != null)
        {
            foreach (int edge in new[] { 2560, 3200 })
            {
                clock.Restart();
                var frame = await source.LoadAsync(edge, token);
                scales.Add($"edge{edge}", Measure(frame, clock.Elapsed.TotalMilliseconds));
            }
        }
        clock.Restart();
        var full = await source.LoadAsync(0, token);
        var large = Measure(full, clock.Elapsed.TotalMilliseconds);
        if (scales != null)
        {
            foreach (int step in new[] { 4, 8 })
            {
                // LoadMs for point samples is incremental; Full.LoadMs is a prerequisite.
                clock.Restart();
                var sample = ProofFrame.From(PointSampler.Take(full.Input, step, token), token);
                scales.Add($"point{step}", Measure(sample, clock.Elapsed.TotalMilliseconds));
            }
        }
        await source.VerifyAsync(token);
        using var process = Process.GetCurrentProcess();
        return new(source.Raw, source.Digest, AutoParameters.From(current), guarded.Exposure,
            small, large, guardMs, process.PeakWorkingSet64) { Scales = scales };

        ScaleResult Measure(ProofFrame frame, double loadMs)
        {
            clock.Restart();
            var original = Count(current);
            var guardedCounts = current == guarded ? original : Count(guarded);
            return new(frame.Input.PixelWidth, frame.Input.PixelHeight, frame.Input.Format.ToString(),
                original, guardedCounts, loadMs, clock.Elapsed.TotalMilliseconds);

            NewClipping Count(DevelopSettings settings) => NewClipping.Between(frame.Reset,
                DevelopRenderer.Render(frame.Input, settings, token), token);
        }
    }
}
