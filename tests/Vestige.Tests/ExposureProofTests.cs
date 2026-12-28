using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Proof;
using Sample = Vestige.Proof.ExposureProof.Sample;
using Rgb = (float R, float G, float B);

namespace Vestige.Tests;

[TestClass]
public sealed class ExposureProofTests
{
    // RGB, including the original seven full lamps and two D5 counterexamples.
    private static readonly byte[] Lamps =
    [
        255,0,0, 0,255,0, 0,0,255, 255,255,0, 0,255,255, 255,0,255, 255,98,16,
        0,0,253, 253,98,16, 253,248,241, 251,219,237, 235,242,253, 240,64,160,
        64,240,160, 160,64,240, 201,148,104, 18,34,58
    ];

    private static readonly byte[] Ramp = Enumerable.Range(224, 32)
        .SelectMany(i => Enumerable.Repeat((byte)i, 3)).ToArray();

    private static readonly byte[] Dark = Enumerable.Range(0, 9951).SelectMany(i =>
    {
        byte n = (byte)(30 + i % 61);
        return new byte[] { n, n, (byte)(n + 14) };
    }).ToArray();

    private static BitmapSource Frame(ushort[] samples, int width)
    {
        var frame = BitmapSource.Create(width, samples.Length / (width * 3), 96, 96, PixelFormats.Rgb48,
            null, samples, width * 6);
        frame.Freeze();
        return frame;
    }

    private static ushort[] Expand(byte[] codes) => Array.ConvertAll(codes, c => (ushort)(257 * c));

    private static readonly Lazy<DevelopSettings> Auto = new(() =>
    {
        var source = Frame(Expand([.. Dark, .. Ramp, .. Lamps]), 100);
        var auto = DevelopHistogram.Measure(DevelopRenderer.Render(source, new())).AutoAdjust(new());
        Assert.AreEqual(new DevelopSettings(Exposure: 122, Contrast: 22, Shadows: 15, Blacks: -14, Whites: 4,
            Saturation: 2) { Vibrance = 14 }, auto);
        return auto;
    });

    [TestMethod]
    public void UnprotectedPathMatchesRenderIncludingSubByteInputsAndNonPositiveControls()
    {
        var auto = Auto.Value;
        ushort[] image = [.. Expand([.. Dark, .. Ramp, .. Lamps]), .. Enumerable.Range(0, 65536)
            .SelectMany(i => Enumerable.Repeat((ushort)i, 3))];
        var source = Frame(image, 16); // 75,536 pixels
        foreach (var edit in new DevelopSettings[] { new(), new(30), new(100), auto,
                     auto with { Exposure = 0 }, auto with { Exposure = -30 } })
        {
            var renderer = new byte[image.Length];
            DevelopRenderer.Render(source, edit).CopyPixels(renderer, source.PixelWidth * 3, 0);
            var proof = new ExposureProof(edit);
            var actual = new byte[image.Length];
            for (int i = 0; i < image.Length; i += 3)
            {
                var sample = proof.Measure(image[i], image[i + 1], image[i + 2], protect: false);
                if (edit.Exposure <= 0)
                    Assert.AreEqual(sample, proof.Measure(image[i], image[i + 1], image[i + 2], protect: true));
                (actual[i], actual[i + 1], actual[i + 2]) = (sample.B, sample.G, sample.R);
            }
            CollectionAssert.AreEqual(renderer, actual, $"EV x100={edit.Exposure}");
        }
    }

    [TestMethod]
    [DataRow(30)]
    [DataRow(100)]
    [DataRow(122)]
    [DataRow(130)]
    public void PreTableGainJoinsWithoutStepsOrReversal(int exposure)
    {
        var proof = new ExposureProof(new(exposure));
        float gain = MathF.Pow(2, exposure / 100f);
        float previous = 0, min = 1, max = 0;
        for (int i = 0; i <= 100000; i++)
        {
            float p = i / 100000f;
            var (r, g, b) = proof.Expose((p, p / 2, p / 4), protect: true);
            Assert.AreEqual((r, r, r), proof.Expose((p, p, p), protect: true));
            Assert.AreEqual((r / 2, r / 4), (g, b));
            if (p <= .12f) Assert.AreEqual(p * gain, r);
            if (p >= .90f) Assert.AreEqual(p, r);
            if (i > 0)
            {
                min = Math.Min(min, r - previous);
                max = Math.Max(max, r - previous);
            }
            previous = r;
        }
        Console.WriteLine($"EV x100={exposure}, min/max step {min:G6}/{max:G6}");
        Assert.IsTrue(min > 0 && max <= gain * .00001f + .0000005f);
    }

    [TestMethod]
    public void FullAutoAndHighPeakBypassMatchUnclampedGlobalProof()
    {
        var edit = Auto.Value;
        var original = DevelopRenderer.PrepareGlobalProof(edit);
        var zeroExposure = DevelopRenderer.PrepareGlobalProof(edit with { Exposure = 0 });
        var proof = new ExposureProof(edit);
        byte[] rgb = [.. Dark, .. Ramp, .. Lamps];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            byte r = rgb[i], g = rgb[i + 1], b = rgb[i + 2];
            Sample Measure(bool protect) => proof.Measure((ushort)(257 * r), (ushort)(257 * g), (ushort)(257 * b), protect);
            Assert.AreEqual(original(r, g, b), Measure(false).Output);
            if (Math.Max(r, Math.Max(g, b)) >= 244) // sRGB 244 decodes above 0.90.
                Assert.AreEqual(zeroExposure(r, g, b), Measure(true).Output);
        }
    }

    [TestMethod]
    public void RejectsOutOfScopeAdjustments()
    {
        Assert.ThrowsExactly<ArgumentException>(() => DevelopRenderer.PreparePostExposureProof(new(Exposure: 1)));
        Assert.ThrowsExactly<ArgumentException>(() => new ExposureProof(new(Temperature: 1)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExposureProof(new(Exposure: 131)));
    }

    private static Sample[] Row(ExposureProof proof, byte[] rgb, bool protect)
    {
        var samples = Expand(rgb);
        var row = new Sample[samples.Length / 3];
        for (int i = 0; i < row.Length; i++)
            row[i] = proof.Measure(samples[3 * i], samples[3 * i + 1], samples[3 * i + 2], protect);
        return row;
    }

    private static byte[] Bgr(Sample[] row) => row.SelectMany(s => new[] { s.B, s.G, s.R }).ToArray();

    private static float Peak(Rgb p) => Math.Max(p.R, Math.Max(p.G, p.B));

    private static (int Levels, int New, int NonWhite, int First, int Second) Gray(Sample[] row)
    {
        Assert.IsTrue(row.All(s => s.R == s.G && s.G == s.B && s.Output.R == s.Output.G && s.Output.G == s.Output.B));
        var codes = row.Select(s => s.R).ToArray();
        CollectionAssert.AreEqual(codes.Order().ToArray(), codes);
        Assert.AreEqual(255, codes[^1]);
        double Code(int n) => 255 * DevelopRenderer.Encode(Math.Clamp(row[n - 224].Output.R, 0, 1));
        var metrics = (codes.Distinct().Count(), codes[..^2].Count(c => c >= 254), codes[..^1].Count(c => c == 255),
            codes[27] - codes[17], codes[29] - codes[21]);
        Console.WriteLine($"gray levels/new/nonwhite/gaps={metrics}, continuous={Code(251)-Code(241):F3}/{Code(253)-Code(245):F3}, " +
            $"exposed >=1: {row.Count(s => s.Exposed.R >= 1)}, output >1: {row.Count(s => s.Output.R > 1)}");
        return metrics;
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(30)]
    [DataRow(100)]
    [DataRow(122)]
    public void GrayDetailAndDenseSteps(int exposure)
    {
        var proof = new ExposureProof(exposure == 122 ? Auto.Value : new(exposure));
        var baseline = Gray(Row(proof, Ramp, false));
        Assert.AreEqual(exposure switch
        {
            0 => (32, 0, 0, 10, 8),
            30 => (10, 22, 22, 0, 0),
            _ => (1, 30, 31, 0, 0)
        }, baseline);
        var guarded = Row(proof, Ramp, true);
        var candidate = Gray(guarded);
        Console.WriteLine("gray 251..255: " + string.Join(", ", guarded[^5..].Select(s => $"{s.Output.R:F6}->{s.R}")));
        int previous = -1, maxStep = 0;
        for (int n = 0; n <= 65535; n++)
        {
            ushort v = (ushort)n;
            var s = proof.Measure(v, v, v, true);
            Assert.IsTrue(s.R == s.G && s.G == s.B && s.R >= previous, $"RGB48 code {n}");
            if (n > 0) maxStep = Math.Max(maxStep, s.R - previous);
            previous = s.R;
        }
        Assert.AreEqual(1, maxStep);
        if (exposure > 0) Assert.IsGreaterThan(baseline.Levels, candidate.Levels);
        Assert.IsTrue(candidate.First >= 5 && candidate.Second >= 4);
        // Snapshot the rejection; passing this regression does not pass the zero-clip gate.
        Assert.AreEqual(exposure switch
        {
            0 => (32, 0, 0, 10, 8),
            30 => (31, 0, 0, 10, 8),
            100 => (27, 0, 0, 10, 8),
            122 => (21, 2, 1, 9, 6),
            _ => throw new ArgumentOutOfRangeException(nameof(exposure))
        }, candidate);
    }

    private static (int Red, int Green, int Blue) LampClips(Sample[] row)
    {
        int[] clips = new int[3];
        for (int i = 0; i < row.Length; i++)
        {
            byte[] rgb = [row[i].R, row[i].G, row[i].B];
            for (int j = 0; j < 3; j++)
            {
                if (Lamps[i * 3 + j] < 254 && rgb[j] >= 254)
                {
                    clips[j]++;
                    Console.WriteLine($"lamp {i + 1} {"RGB"[j]}: {Lamps[i * 3 + j]} -> {rgb[j]}");
                }
                int k = (j + 1) % 3;
                Assert.IsGreaterThanOrEqualTo(0, (Lamps[i * 3 + j] - Lamps[i * 3 + k]) * (rgb[j] - rgb[k]));
            }
        }
        Console.WriteLine($"lamp new RGB={string.Join('/', clips)}, peak>1 before/after=" +
            $"{row.Count(s => Peak(s.Exposed) > 1)}/{row.Count(s => Peak(s.Output) > 1)}, " +
            $"D5 peaks={row[7].B}/{row[8].R}, linear={row[7].Output.B:F6}/{row[8].Output.R:F6}");
        return (clips[0], clips[1], clips[2]);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(30)]
    [DataRow(100)]
    [DataRow(122)]
    public void LampClipsAndHsvDrift(int exposure)
    {
        var proof = new ExposureProof(exposure == 122 ? Auto.Value : new(exposure));
        var baseline = Row(proof, Lamps, false);
        var candidate = Row(proof, Lamps, true);
        var reset = Bgr(Row(new ExposureProof(new()), Lamps, false));
        var before = Bgr(baseline);
        var after = Bgr(candidate);
        var colors = new ColorCounts();
        for (int i = 0; i < reset.Length; i += 3) colors.Add(reset, before, after, i);
        Console.WriteLine($"H compared/low={colors.HueCompared}/{colors.LowChroma}, H off={colors.BaselineHueOff}/{colors.ShoulderHueOff}, " +
            $"S off={colors.BaselineSaturationOff}/{colors.ShoulderSaturationOff}, between H>5/max={colors.HueOver5}/{colors.MaxHue:F3}, " +
            $"S up/down/max={colors.SaturationUpOver5}/{colors.SaturationDownOver5}/{colors.MaxSaturationDelta:F3}");
        var original = LampClips(baseline);
        Assert.AreEqual(exposure switch { 0 => (0, 0, 0), 30 => (5, 3, 5), _ => (6, 4, 5) }, original);
        var clips = LampClips(candidate);
        Assert.IsTrue(colors.ShoulderHueOff <= colors.BaselineHueOff && colors.ShoulderSaturationOff <= colors.BaselineSaturationOff);
        Assert.AreEqual(exposure == 122 ? (3, 0, 2) : (0, 0, 0), clips);
        if (exposure == 122)
        {
            // Both D5 lamps are safe before the table, but linear overflow returns after Auto.
            Assert.IsTrue(candidate.All(s => Peak(s.Exposed) <= 1));
            Assert.IsTrue(candidate[7].Output.B > 1 && candidate[8].Output.R > 1);
            Assert.AreEqual((255, 255), ((int)candidate[7].B, (int)candidate[8].R));
            Assert.AreEqual((6, 0, 7, 3), (colors.BaselineHueOff, colors.ShoulderHueOff,
                colors.BaselineSaturationOff, colors.ShoulderSaturationOff));
        }
        else Assert.AreEqual((253, 253), ((int)candidate[7].B, (int)candidate[8].R));
    }

    [TestMethod]
    public void DarkFrameRetainsLiftAndReportsMidtoneCost()
    {
        var edit = Auto.Value;
        Console.WriteLine($"EVx100/C/H/Sh/B/W/V/S={edit.Exposure}/{edit.Contrast}/{edit.Highlights}/{edit.Shadows}/" +
            $"{edit.Blacks}/{edit.Whites}/{edit.Vibrance}/{edit.Saturation}");
        var proof = new ExposureProof(edit);
        var before = Bgr(Row(proof, Dark, false));
        var after = Bgr(Row(proof, Dark, true));
        int max = before.Zip(after, (a, b) => Math.Abs(a - b)).Max();
        byte[] Probes(bool protect) => Row(proof, [60,60,60, 116,116,116, 160,160,160], protect).Select(s => s.R).ToArray();
        var a = Probes(false);
        var b = Probes(true);
        Console.WriteLine($"dark max={max}, gray 60/116/160={string.Join('/', a)} -> {string.Join('/', b)}");
        Assert.IsTrue(max <= 1 && b[0] > 60 && Math.Abs(a[1] - b[1]) <= 5);
        CollectionAssert.AreEqual(new byte[] { 94, 177, 237 }, a);
        CollectionAssert.AreEqual(new byte[] { 94, 174, 213 }, b);
    }
}
