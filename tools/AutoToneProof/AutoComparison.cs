using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Proof;

internal static class AutoComparison
{
    internal static Dictionary<string, DevelopSettings> Variants(DevelopHistogram histogram)
    {
        var current = histogram.AutoAdjust(new());
        return new()
        {
            ["A"] = new(),
            ["B"] = current with { Vibrance = 0, Saturation = 0 },
            ["C"] = current,
            ["D"] = histogram.AutoAdjust(new(), smoothHighlights: true)
        };
    }

    internal static async Task WriteAsync(string path, string root, int number, bool guard = false)
    {
        var info = new FileInfo(path);
        var file = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
        var timer = Stopwatch.StartNew();
        BitmapSource input, proof;
        string? digest;
        bool raw = RawFormats.Supports(info.Extension);
        if (raw)
        {
            var decoder = await RawDevelopDecoder.SelectAsync(file);
            input = (await decoder.DecodeAsync(1600, bitsPerChannel: 16)).Image;
            proof = DevelopRenderer.Render(input, new());
            digest = decoder.SourceDigest;
        }
        else
        {
            var photo = FramePhoto.Load(file, 1600);
            input = proof = photo.Image;
            digest = photo.SourceDigest;
        }
        var settingsByLabel = Variants(DevelopHistogram.Measure(proof));
        if (guard) settingsByLabel["D"] = GuardExposure(input, proof, settingsByLabel["C"]);
        var variants = settingsByLabel.ToArray();
        long prepareMs = timer.ElapsedMilliseconds;
        Random.Shared.Shuffle(variants);
        string id = number.ToString("D2");
        string privateDir = Directory.CreateDirectory(Path.Combine(root, "private")).FullName;
        string staging = Directory.CreateDirectory(Path.Combine(privateDir, id)).FullName;
        var results = new List<object>();
        foreach (var (variant, settings) in variants)
        {
            int slot = results.Count + 1;
            timer.Restart();
            var image = variant == "A" ? proof : DevelopRenderer.Render(input, settings);
            long renderMs = timer.ElapsedMilliseconds;
            var stats = SavePixels(image, Path.Combine(staging, $"{slot}.png"));
            results.Add(new { slot, variant, renderMs, stats, settings.Exposure, settings.Contrast,
                settings.Highlights, settings.Shadows, settings.Whites, settings.Blacks, settings.Vibrance, settings.Saturation });
        }
        using var source = info.OpenRead();
        if (Convert.ToHexString(SHA256.HashData(source)) != digest)
            throw new IOException("Source changed during comparison.");
        using (var key = File.Open(Path.Combine(privateDir, id + ".json"), FileMode.CreateNew))
            JsonSerializer.Serialize(key, new { raw, digest, candidate = guard ? "D2" : "D1", prepareMs, results });
        string review = Directory.CreateDirectory(Path.Combine(root, "review")).FullName;
        Directory.Move(staging, Path.Combine(review, id));
    }

    // Offline experiment on reset proofs only. Match pixels rather than subtracting
    // histogram totals: old clipped highlights cannot offset a newly clipped sky.
    internal static DevelopSettings GuardExposure(BitmapSource input, BitmapSource proof, DevelopSettings current)
    {
        if (current.Exposure <= 0) return current;
        int stride = proof.PixelWidth * 3;
        int budget = checked(proof.PixelWidth * proof.PixelHeight) / 200;
        byte[] original = new byte[checked(stride * proof.PixelHeight)], rendered = new byte[original.Length];
        Bgr(proof).CopyPixels(original, stride, 0);
        var trial = current;
        while (trial.Exposure > 0)
        {
            Bgr(DevelopRenderer.Render(input, trial)).CopyPixels(rendered, stride, 0);
            if (!OverBudget()) break;
            trial = trial with { Exposure = Math.Max(0, trial.Exposure - 10) };
        }
        return trial;

        bool OverBudget()
        {
            Span<int> clipped = stackalloc int[3];
            clipped.Clear();
            for (int i = 0; i < rendered.Length; i++)
                if (rendered[i] >= 254 && original[i] < 254 && ++clipped[i % 3] > budget) return true;
            return false;
        }
    }

    private static BitmapSource Bgr(BitmapSource image) => image.Format == PixelFormats.Bgr24
        ? image : new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);

    private static object SavePixels(BitmapSource image, string path)
    {
        // Rebuild from pixels only. Do not carry camera metadata, thumbnails or file URIs into review.
        var bgr = Bgr(image);
        int width = bgr.PixelWidth, height = bgr.PixelHeight, stride = width * 3;
        var pixels = new byte[checked(stride * height)];
        bgr.CopyPixels(pixels, stride, 0);
        var clean = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(clean));
        using (var output = File.Open(path, FileMode.CreateNew)) encoder.Save(output);

        // Per-channel counts in R, G, B, Y' order at normalized thresholds 0.005 and 0.995.
        int[] dark = new int[4], bright = new int[4];
        long sum = 0;
        for (int i = 0; i < pixels.Length; i += 3)
        {
            int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            int luma = 2126 * r + 7152 * g + 722 * b;
            sum += luma;
            Count(0, r * 10000);
            Count(1, g * 10000);
            Count(2, b * 10000);
            Count(3, luma);
        }
        return new { width, height, dark, bright, meanY = sum / (10000d * width * height) };

        void Count(int channel, int value)
        {
            if (value <= 12750) dark[channel]++;
            if (value >= 2537250) bright[channel]++;
        }
    }
}
